"""The one call path every endpoint uses:

  guards (kill switch, daily budget, per-session rate limit, provider configured)
  → cache → provider (native structured output) → schema validation (Pydantic) → semantic checks (legal action,
  no secret leaked, known ids) → on a bad answer ONE repair retry with the error → otherwise fallback = true
  → budget + metrics + research log.

A fallback is not an HTTP error: the response is still schema-valid and flagged, and Unity's offline brain takes over.
"""
from __future__ import annotations

import asyncio
import hashlib
import time
import uuid
from dataclasses import dataclass, field
from typing import Callable, Optional, Tuple, Type

from pydantic import BaseModel, ValidationError

from ..config import Settings
from ..prompts import PROMPT_VERSION, repair_suffix
from ..providers import LLMCall, LLMResult, Provider
from ..schemas import CallMeta, Validation
from .budget import Budget, LRUCache, Metrics, RateLimiter, ResumeCache
from .logging import CallLogger

REPAIRABLE = {"invalid_output", "refusal"}


@dataclass
class Runtime:
    settings: Settings
    provider: Provider
    budget: Budget = None
    limiter: RateLimiter = None
    cache: LRUCache = None
    metrics: Metrics = None
    logger: CallLogger = None
    resume: ResumeCache = None
    global_limiter: RateLimiter = None

    def __post_init__(self):
        s = self.settings
        self.budget = self.budget or Budget(s)
        self.limiter = self.limiter or RateLimiter(s.rate_limit_per_min)
        self.cache = self.cache or LRUCache(s.cache_size)
        self.metrics = self.metrics or Metrics()
        self.logger = self.logger or CallLogger(s.log_dir, s.log_prompts)
        self.resume = self.resume or ResumeCache(s.resume_cache_file)
        self.global_limiter = self.global_limiter or RateLimiter(s.global_rate_limit_per_min)


@dataclass
class Job:
    endpoint: str
    task: str
    system: str
    user: str
    output_model: Type[BaseModel]
    request: object
    fallback: Callable[[], BaseModel]
    check: Callable[[BaseModel], Optional[str]] = lambda parsed: None
    session_id: str = ""
    run_id: str = ""
    run_kind: str = "gameplay"
    agent_id: str = ""
    condition: str = ""
    tier: str = "gameplay"
    temperature: Optional[float] = None


@dataclass
class _Attempt:
    result: LLMResult
    error: Optional[str] = None
    kind: Optional[str] = None
    latency_ms: float = 0.0


def _revalidate(model: Type[BaseModel], parsed: BaseModel) -> BaseModel:
    """Providers may hand back an object built without our validators (or a dict); re-validate server-side."""
    data = parsed.model_dump() if isinstance(parsed, BaseModel) else parsed
    return model.model_validate(data)


async def _attempt(rt: Runtime, call: LLMCall, job: Job) -> _Attempt:
    s = rt.settings
    hard_timeout = s.timeout_s * (s.max_retries + 1) + 2.0
    t0 = time.perf_counter()
    try:
        res = await asyncio.wait_for(rt.provider.complete(call), timeout=hard_timeout)
    except asyncio.TimeoutError:
        res = LLMResult(error=f"no answer within {hard_timeout:.1f}s", error_kind="timeout", model_id=call.model)
    latency = (time.perf_counter() - t0) * 1000.0
    if not res.ok:
        return _Attempt(res, res.error, res.error_kind, latency)
    try:
        res.parsed = _revalidate(job.output_model, res.parsed)
    except ValidationError as e:
        return _Attempt(res, f"schema: {e.errors()[0]['msg'] if e.errors() else e}", "invalid_output", latency)
    problem = job.check(res.parsed)
    if problem:
        return _Attempt(res, problem, "invalid_output", latency)
    return _Attempt(res, latency_ms=latency)


async def execute(rt: Runtime, job: Job) -> Tuple[BaseModel, CallMeta]:
    s = rt.settings
    request_id = uuid.uuid4().hex
    temperature = s.temperature if job.temperature is None else job.temperature
    model = s.model_for(job.tier)
    t0 = time.perf_counter()
    attempts = []
    fallback_reason = ""
    cached = False
    parsed: Optional[BaseModel] = None
    validation = Validation.fallback

    blocked = rt.budget.blocked(job.run_kind)
    if blocked is None and not rt.limiter.allow(job.session_id or "anonymous"):
        blocked = "rate_limited"
    if blocked is None and job.run_kind != "experiment" and not rt.global_limiter.allow("global"):
        blocked = "busy"
    if blocked is None and not model:
        blocked = "provider_not_configured"

    cache_key = None
    if blocked is None and job.run_kind != "experiment":   # experiment repeats must be independent samples
        cache_key = rt.cache.key(job.task, job.system, job.user, model, PROMPT_VERSION, temperature)
        hit = rt.cache.get(cache_key)
        if hit is not None:
            parsed, validation, cached = hit, Validation.ok, True

    resume_key = None
    if blocked is None and job.run_kind == "experiment" and rt.resume.path:
        resume_key = rt.cache.key("resume", job.session_id, job.task, job.system, job.user, model, PROMPT_VERSION, temperature)
        stored = rt.resume.get(resume_key)
        if stored is not None:
            parsed, validation, cached = job.output_model.model_validate_json(stored), Validation.ok, True

    if blocked:
        fallback_reason = blocked
    elif not cached:
        call = LLMCall(task=job.task, system=job.system, user=job.user, output_model=job.output_model, model=model,
                       temperature=temperature, max_tokens=s.max_tokens, context=job.request)
        try:
            first = await _attempt(rt, call, job)
        except asyncio.CancelledError:
            # The client gave up (main.until_disconnect): the model stops working on it. Logged, never billed further.
            rt.logger.write({
                "requestId": request_id, "sessionId": job.session_id, "runId": job.run_id, "runKind": job.run_kind,
                "agentId": job.agent_id, "endpoint": job.endpoint, "condition": job.condition, "provider": rt.provider.name,
                "model": model, "promptVersion": PROMPT_VERSION, "inputTokens": 0, "outputTokens": 0,
                "latencyMs": round((time.perf_counter() - t0) * 1000.0, 1), "costUsd": 0.0, "validation": "cancelled",
                "fallbackReason": "client disconnected", "cached": False, "attempts": [],
            })
            raise
        attempts.append(first)
        if first.error is None:
            parsed, validation = first.result.parsed, Validation.ok
        elif first.kind in REPAIRABLE:
            call.user = job.user + repair_suffix(first.error)
            second = await _attempt(rt, call, job)
            attempts.append(second)
            if second.error is None:
                parsed, validation = second.result.parsed, Validation.repair
            else:
                fallback_reason = f"{second.kind}: {second.error}"
        else:
            fallback_reason = f"{first.kind}: {first.error}"
        if parsed is not None and cache_key:
            rt.cache.put(cache_key, parsed)
        if parsed is not None and resume_key:
            rt.resume.put(resume_key, parsed.model_dump_json())

    if parsed is None:
        parsed, validation = job.fallback(), Validation.fallback

    in_tok = sum(a.result.input_tokens for a in attempts)
    out_tok = sum(a.result.output_tokens for a in attempts)
    model_id = next((a.result.model_id for a in reversed(attempts) if a.result.model_id), model or "none")
    cost = s.cost(model_id, in_tok, out_tok) if attempts else 0.0
    rt.budget.add(job.run_kind, cost)
    latency = (time.perf_counter() - t0) * 1000.0
    meta = CallMeta(requestId=request_id, endpoint=job.endpoint, provider=rt.provider.name, model=model_id,
                    promptVersion=PROMPT_VERSION, validation=validation, fallback=validation == Validation.fallback,
                    fallbackReason=fallback_reason[:300], cached=cached, latencyMs=round(latency, 1),
                    inputTokens=in_tok, outputTokens=out_tok, costUsd=round(cost, 8))
    rt.metrics.record(job.endpoint, validation.value, fallback_reason.split(":")[0] if fallback_reason else "", cached,
                      latency, in_tok, out_tok, cost)
    rt.logger.write({
        "requestId": request_id, "sessionId": job.session_id, "runId": job.run_id, "runKind": job.run_kind,
        "agentId": job.agent_id, "endpoint": job.endpoint, "condition": job.condition, "provider": rt.provider.name,
        "model": model_id, "promptVersion": PROMPT_VERSION,
        "promptHash": hashlib.sha256((job.system + "\n" + job.user).encode("utf-8")).hexdigest()[:16],
        "temperatureRequested": temperature,
        "temperatureSent": attempts[-1].result.temperature_sent if attempts else None,
        "inputTokens": in_tok, "outputTokens": out_tok, "latencyMs": round(latency, 1), "costUsd": round(cost, 8),
        "validation": validation.value, "fallbackReason": fallback_reason[:300], "cached": cached,
        "attempts": [{"error": a.error, "kind": a.kind, "latencyMs": round(a.latency_ms, 1),
                      "stopReason": a.result.stop_reason} for a in attempts],
    }, prompt=job.system + "\n\n" + job.user, response=attempts[-1].result.raw_text if attempts else "")
    return parsed, meta

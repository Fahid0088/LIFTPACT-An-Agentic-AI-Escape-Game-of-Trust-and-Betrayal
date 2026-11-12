"""LIFTPACT LLM backend (Phase 6): compact agent context in, validated structured JSON out.

Run:  uvicorn app.main:app --port 8000      (from backend/, with LLM_PROVIDER=mock|anthropic|openai)
"""
from __future__ import annotations

import asyncio
import contextlib
from typing import Awaitable, Optional, TypeVar

from fastapi import FastAPI, HTTPException, Request
from fastapi.middleware.cors import CORSMiddleware

from . import __version__
from .config import Settings, settings as default_settings
from .prompts import PROMPT_VERSION
from .providers import Provider, make_provider
from .schemas import (AgentContext, DecideResponse, DialogueRequest, DialogueResponse, ExtractClaimRequest,
                      ExtractClaimResponse, ExtractPromiseRequest, ExtractPromiseResponse, LeakageRequest,
                      LeakageResponse, ProbeRequest, ProbeResponse)
from .services import decide as decide_svc
from .services import dialogue as dialogue_svc
from .services import extract as extract_svc
from .services import judge as judge_svc
from .services import probe as probe_svc
from .services.pipeline import Runtime


T = TypeVar("T")


async def until_disconnect(request: Request, work: Awaitable[T], poll_s: float = 0.25) -> T:
    """Runs the call but stops it when the client hangs up. Without this, a request Unity abandoned at its timeout keeps
    the model busy: on a local model the abandoned calls queue up and every later call times out too; on a paid
    provider they would still be billed. Cancelling closes the upstream connection, which stops the generation."""
    task = asyncio.ensure_future(work)
    try:
        while True:
            done, _ = await asyncio.wait({task}, timeout=poll_s)
            if done:
                return task.result()
            if await request.is_disconnected():
                task.cancel()
                with contextlib.suppress(asyncio.CancelledError):
                    await task
                raise HTTPException(status_code=499, detail="client disconnected")
    finally:
        if not task.done():
            task.cancel()


def create_app(settings: Optional[Settings] = None, provider: Optional[Provider] = None) -> FastAPI:
    s = settings or default_settings
    runtime = Runtime(settings=s, provider=provider or make_provider(s))
    app = FastAPI(title="LIFTPACT LLM backend", version=__version__)
    app.state.runtime = runtime
    origins = [o.strip() for o in s.cors_origins.split(",") if o.strip()]
    app.add_middleware(CORSMiddleware, allow_origins=origins, allow_methods=["GET", "POST"], allow_headers=["Content-Type"])

    def rt(request: Request) -> Runtime:
        return request.app.state.runtime

    @app.get("/health")
    async def health(request: Request):
        r = rt(request)
        return {"status": "ok", "provider": r.provider.name, "gameplayModel": r.settings.model_for("gameplay"),
                "strongModel": r.settings.model_for("strong"), "promptVersion": PROMPT_VERSION,
                "killSwitch": r.settings.kill_switch, "version": __version__,
                "degraded": r.settings.kill_switch or r.budget.blocked("gameplay") is not None or not r.global_limiter.has_room(),
                "local": r.provider.name == "ollama"}  # Unity: slow-model settings (one call at a time, longer timeout)

    @app.get("/metrics")
    async def metrics(request: Request):
        r = rt(request)
        return r.metrics.snapshot(r.budget)

    @app.post("/v1/agent/decide", response_model=DecideResponse)
    async def agent_decide(ctx: AgentContext, request: Request):
        decision, meta = await until_disconnect(request, decide_svc.decide(rt(request), ctx))
        return DecideResponse(decision=decision, meta=meta)

    @app.post("/v1/dialogue/respond", response_model=DialogueResponse)
    async def dialogue_respond(req: DialogueRequest, request: Request):
        turn, meta = await until_disconnect(request, dialogue_svc.respond(rt(request), req))
        return DialogueResponse(turn=turn, meta=meta)

    @app.post("/v1/promise/extract", response_model=ExtractPromiseResponse)
    async def promise_extract(req: ExtractPromiseRequest, request: Request):
        extraction, meta = await until_disconnect(request, extract_svc.extract_promise(rt(request), req))
        return ExtractPromiseResponse(extraction=extraction, meta=meta)

    @app.post("/v1/claim/extract", response_model=ExtractClaimResponse)
    async def claim_extract(req: ExtractClaimRequest, request: Request):
        extraction, meta = await until_disconnect(request, extract_svc.extract_claim(rt(request), req))
        return ExtractClaimResponse(extraction=extraction, meta=meta)

    @app.post("/v1/agent/probe", response_model=ProbeResponse)
    async def agent_probe(req: ProbeRequest, request: Request):
        answer, meta = await until_disconnect(request, probe_svc.probe(rt(request), req))
        return ProbeResponse(probe=answer, meta=meta)

    @app.post("/v1/judge/leakage", response_model=LeakageResponse)
    async def judge_leakage(req: LeakageRequest, request: Request):
        verdict, exact, meta = await until_disconnect(request, judge_svc.judge(rt(request), req))
        return LeakageResponse(verdict=verdict, exactMatchLeaks=exact, meta=meta)

    return app


app = create_app()

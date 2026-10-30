"""OpenAI-compatible provider for FREE options: a local Ollama model, or the free tiers of Gemini, Groq and OpenRouter.

All of these speak the OpenAI Chat Completions protocol, so one adapter (the official `openai` client with a
`base_url`) serves them. Their support for structured output varies, so this adapter does not rely on any SDK parse
helper. It asks for the schema in up to three ways and always validates the JSON itself with Pydantic:

  json_schema  response_format={"type": "json_schema", ...}: constrained decoding where the server supports it
               (Ollama: "structured outputs work through the OpenAI-compatible API via response_format")
  json_object  response_format={"type": "json_object"}: JSON mode; the schema is in the system prompt
  prompt       the schema in the system prompt only

If the server rejects a mode with HTTP 400 the adapter steps down once per call and remembers the lower mode.
Small local models break rules more often than Claude; the pipeline's repair retry and fallback absorb that, and
every outcome is logged, so the T2 results stay honest about it.
"""
from __future__ import annotations

import json
import os
import re
from typing import Any, Dict, Optional, Type

from pydantic import BaseModel, ValidationError

from ..config import Settings
from .base import LLMCall, LLMResult, Provider

MODES = ("json_schema", "json_object", "prompt")
# Under constrained decoding the server enforces the schema, so these high-volume tasks don't repeat it in the prompt
# (2.6 k characters, about 30 % of a decide prompt). Extraction keeps it: its field descriptions carry definitions.
SLIM_TASKS = {"decide", "dialogue"}
_FENCE = re.compile(r"^```(?:json)?\s*|\s*```$", re.I)


def schema_for(model: Type[BaseModel]) -> Dict[str, Any]:
    return model.model_json_schema()


def schema_instruction(model: Type[BaseModel]) -> str:
    return ("\n\nReturn ONLY one JSON object (no prose, no code fences) that matches this JSON schema. Use the exact "
            "field names and allowed enum values:\n" + json.dumps(schema_for(model), separators=(",", ":")))


def extract_json(text: str) -> Optional[Any]:
    """Tolerates code fences and prose around the object (common with small local models)."""
    if not text:
        return None
    t = _FENCE.sub("", text.strip())
    try:
        return json.loads(t)
    except json.JSONDecodeError:
        start, end = t.find("{"), t.rfind("}")
        if start < 0 or end <= start:
            return None
        try:
            return json.loads(t[start:end + 1])
        except json.JSONDecodeError:
            return None


class CompatProvider(Provider):
    def __init__(self, settings: Settings, client=None):
        self.name = settings.provider
        self.mode = settings.compat_structured if settings.compat_structured in MODES else "json_schema"
        self.temperature_supported = True
        if client is None:
            import openai  # lazy import

            self._openai = openai
            key_env = settings.compat_key_env
            api_key = os.getenv(key_env, "") if key_env else "ollama"   # local Ollama ignores the key
            client = openai.AsyncOpenAI(base_url=settings.compat_base_url, api_key=api_key or "missing",
                                        timeout=settings.timeout_s, max_retries=settings.max_retries)
        else:
            import types

            self._openai = types.SimpleNamespace()
        self.client = client

    def _exc(self, name: str):
        return getattr(self._openai, name, None) or type(f"_Missing{name}", (Exception,), {})

    def _request(self, call: LLMCall, mode: str) -> Dict[str, Any]:
        slim = mode == "json_schema" and call.task in SLIM_TASKS
        system = call.system if slim else call.system + schema_instruction(call.output_model)
        kwargs: Dict[str, Any] = dict(model=call.model, max_tokens=call.max_tokens,
                                      messages=[{"role": "system", "content": system}, {"role": "user", "content": call.user}])
        if self.temperature_supported:
            kwargs["temperature"] = call.temperature
        if mode == "json_schema":
            kwargs["response_format"] = {"type": "json_schema",
                                         "json_schema": {"name": call.output_model.__name__, "schema": schema_for(call.output_model)}}
        elif mode == "json_object":
            kwargs["response_format"] = {"type": "json_object"}
        return kwargs

    async def complete(self, call: LLMCall) -> LLMResult:
        completion = None
        for _ in range(len(MODES)):
            try:
                completion = await self.client.chat.completions.create(**self._request(call, self.mode))
                break
            except self._exc("APITimeoutError") as e:
                return LLMResult(error=f"timeout: {e}", error_kind="timeout", model_id=call.model)
            except self._exc("RateLimitError") as e:
                return LLMResult(error=f"rate limited: {e}", error_kind="rate_limit", model_id=call.model)
            except self._exc("APIConnectionError") as e:
                return LLMResult(error=f"connection: {e} (is the server running?)", error_kind="connection", model_id=call.model)
            except self._exc("APIStatusError") as e:
                status = getattr(e, "status_code", 0) or 0
                message = str(e).lower()
                if status == 400 and "temperature" in message and self.temperature_supported:
                    self.temperature_supported = False          # some hosted models reject sampling parameters
                    continue
                if status == 400 and self.mode != "prompt":
                    self.mode = MODES[MODES.index(self.mode) + 1]   # server rejected this structured-output mode
                    continue
                return LLMResult(error=f"HTTP {status}: {e}", error_kind="server" if status >= 500 else "other",
                                 model_id=call.model)
        if completion is None:
            return LLMResult(error="no structured-output mode accepted", error_kind="other", model_id=call.model)

        choice = completion.choices[0]
        text = choice.message.content or ""
        usage = getattr(completion, "usage", None)
        result = LLMResult(raw_text=text, model_id=getattr(completion, "model", None) or call.model,
                           input_tokens=getattr(usage, "prompt_tokens", 0) or 0,
                           output_tokens=getattr(usage, "completion_tokens", 0) or 0,
                           temperature_sent=call.temperature if self.temperature_supported else None,
                           stop_reason=choice.finish_reason or "")
        if choice.finish_reason == "length":
            result.error, result.error_kind = "output truncated at max_tokens", "invalid_output"
            return result
        data = extract_json(text)
        if data is None:
            result.error, result.error_kind = "the answer was not a JSON object", "invalid_output"
            return result
        try:
            result.parsed = call.output_model.model_validate(data)
        except ValidationError as e:
            first = e.errors()[0] if e.errors() else {}
            where = ".".join(str(x) for x in first.get("loc", ()))
            result.error = f"schema: {where}: {first.get('msg', str(e))}"
            result.error_kind = "invalid_output"
        return result

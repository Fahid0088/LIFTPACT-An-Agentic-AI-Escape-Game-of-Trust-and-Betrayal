"""OpenAI provider (second model family for the robustness comparison).

Structured output via `client.chat.completions.parse(response_format=<Pydantic model>)` (openai-python helpers.md):
`message.parsed` holds the validated object, `message.refusal` the refusal text; `parse()` raises
LengthFinishReasonError / ContentFilterFinishReasonError on those finish reasons.
Model ids come only from OPENAI_GAMEPLAY_MODEL / OPENAI_STRONG_MODEL (no defaults are guessed here).
Temperature is sent unless OPENAI_SEND_TEMPERATURE=false (some reasoning models reject it).
UNVERIFIED in this repository: no OpenAI key was available, so this path has only been exercised by its unit test
with a stubbed client.
"""
from __future__ import annotations

from pydantic import ValidationError

from ..config import Settings
from .base import LLMCall, LLMResult, Provider


class OpenAIProvider(Provider):
    name = "openai"

    def __init__(self, settings: Settings, client=None):
        if client is None:
            import openai  # lazy import

            self._openai = openai
            client = openai.AsyncOpenAI(timeout=settings.timeout_s, max_retries=settings.max_retries)
        else:
            import types

            self._openai = types.SimpleNamespace()  # stubbed in tests
        self.client = client
        self.send_temperature = settings.openai_send_temperature

    def _exc(self, name: str):
        return getattr(self._openai, name, None) or type(f"_Missing{name}", (Exception,), {})

    async def complete(self, call: LLMCall) -> LLMResult:
        kwargs = dict(model=call.model, response_format=call.output_model,
                      messages=[{"role": "system", "content": call.system}, {"role": "user", "content": call.user}])
        if self.send_temperature:
            kwargs["temperature"] = call.temperature
        try:
            completion = await self.client.chat.completions.parse(**kwargs)
        except self._exc("APITimeoutError") as e:
            return LLMResult(error=f"timeout: {e}", error_kind="timeout", model_id=call.model)
        except self._exc("RateLimitError") as e:
            return LLMResult(error=f"rate limited: {e}", error_kind="rate_limit", model_id=call.model)
        except self._exc("APIConnectionError") as e:
            return LLMResult(error=f"connection: {e}", error_kind="connection", model_id=call.model)
        except self._exc("APIStatusError") as e:
            status = getattr(e, "status_code", 0) or 0
            return LLMResult(error=f"HTTP {status}: {e}", error_kind="server" if status >= 500 else "other", model_id=call.model)
        except self._exc("LengthFinishReasonError") as e:
            return LLMResult(error=f"truncated: {e}", error_kind="invalid_output", model_id=call.model)
        except self._exc("ContentFilterFinishReasonError") as e:
            return LLMResult(error=f"content filter: {e}", error_kind="refusal", model_id=call.model)
        except (ValidationError, ValueError) as e:
            return LLMResult(error=f"schema validation failed: {e}", error_kind="invalid_output", model_id=call.model)

        usage = getattr(completion, "usage", None)
        message = completion.choices[0].message
        result = LLMResult(raw_text=message.content or "", model_id=getattr(completion, "model", call.model),
                           input_tokens=getattr(usage, "prompt_tokens", 0) or 0,
                           output_tokens=getattr(usage, "completion_tokens", 0) or 0,
                           temperature_sent=call.temperature if self.send_temperature else None,
                           stop_reason=completion.choices[0].finish_reason or "")
        if message.parsed is None:
            if getattr(message, "refusal", None):
                result.error, result.error_kind = f"refusal: {message.refusal}", "refusal"
            else:
                result.error, result.error_kind = "no parsed output", "invalid_output"
            return result
        result.parsed = message.parsed
        return result

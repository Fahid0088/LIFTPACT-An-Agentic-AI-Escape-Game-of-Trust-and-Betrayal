"""Anthropic (Claude) provider: native structured output via `messages.parse(output_format=<Pydantic model>)`.

Notes (claude-api skill, cached 2026-10-06; Python SDK `anthropic` >= 2.0.0, API version 2026-10-21):
  * Sampling parameters (temperature/top_p/top_k) are REMOVED on API 2026-10-21 and return a 400 on every model, so
    the requested temperature is logged but never sent (temperature_sent = None). Determinism for experiments comes
    from fixed prompts, fixed model ids and repeats, not from temperature.
  * Claude Haiku 5.5 / Sonnet 5.5 run adaptive thinking by default; `output_config.effort` is the latency/cost lever
    (default here: "low"). Thinking text is never requested or stored; only the final JSON is used.
  * The SDK retries 408/409/429/5xx and connection errors with exponential backoff + jitter (max_retries=1 here).
  * Refusals come back as HTTP 200 with stop_reason "refusal" (no server-side fallback on Haiku 5.5): treated as a
    failed call, and the game falls back to the offline brain.
  * The API key is read by the SDK from ANTHROPIC_API_KEY (or another configured credential); this code never sees it.
"""
from __future__ import annotations

from pydantic import ValidationError

from ..config import Settings
from .base import LLMCall, LLMResult, Provider


class AnthropicProvider(Provider):
    name = "anthropic"

    def __init__(self, settings: Settings):
        import anthropic  # imported lazily: the mock provider and the tests don't need the SDK

        self._anthropic = anthropic
        self.client = anthropic.AsyncAnthropic(timeout=settings.timeout_s, max_retries=settings.max_retries)
        self.effort = settings.anthropic_effort

    async def complete(self, call: LLMCall) -> LLMResult:
        a = self._anthropic
        try:
            response = await self.client.messages.parse(
                model=call.model,
                max_tokens=call.max_tokens,
                system=call.system,
                messages=[{"role": "user", "content": call.user}],
                output_format=call.output_model,
                output_config={"effort": self.effort},
            )
        except a.APITimeoutError as e:
            return LLMResult(error=f"timeout: {e}", error_kind="timeout", model_id=call.model)
        except a.RateLimitError as e:
            return LLMResult(error=f"rate limited: {e.message}", error_kind="rate_limit", model_id=call.model)
        except a.APIConnectionError as e:
            return LLMResult(error=f"connection: {e}", error_kind="connection", model_id=call.model)
        except a.APIStatusError as e:
            kind = "server" if e.status_code >= 500 else "other"
            return LLMResult(error=f"HTTP {e.status_code}: {e.message}", error_kind=kind, model_id=call.model)
        except (ValidationError, ValueError) as e:
            return LLMResult(error=f"schema validation failed: {e}", error_kind="invalid_output", model_id=call.model)

        usage = response.usage
        text = "".join(b.text for b in response.content if b.type == "text")
        result = LLMResult(raw_text=text, input_tokens=usage.input_tokens, output_tokens=usage.output_tokens,
                           model_id=response.model, temperature_sent=None, stop_reason=response.stop_reason or "")
        if response.stop_reason == "refusal":
            category = getattr(response.stop_details, "category", None) if response.stop_details else None
            result.error, result.error_kind = f"refusal ({category})", "refusal"
            return result
        if response.stop_reason == "max_tokens":
            result.error, result.error_kind = "output truncated at max_tokens", "invalid_output"
            return result
        if response.parsed_output is None:
            result.error, result.error_kind = "no parsable JSON in the response", "invalid_output"
            return result
        result.parsed = response.parsed_output
        return result

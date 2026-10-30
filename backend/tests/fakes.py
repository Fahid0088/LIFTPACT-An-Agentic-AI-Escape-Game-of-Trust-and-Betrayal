"""Scriptable providers for the reliability and injection tests."""
from __future__ import annotations

import asyncio
from typing import Callable, List

from app.providers.base import LLMCall, LLMResult, Provider
from app.providers.mock_provider import MockProvider


class ScriptedProvider(Provider):
    """Returns results from a list of factories, one per call (the last one repeats)."""
    name = "scripted"

    def __init__(self, steps: List[Callable[[LLMCall], LLMResult]]):
        self.steps = steps
        self.calls: List[LLMCall] = []

    async def complete(self, call: LLMCall) -> LLMResult:
        self.calls.append(LLMCall(**{**call.__dict__}))
        step = self.steps[min(len(self.calls) - 1, len(self.steps) - 1)]
        out = step(call)
        if asyncio.iscoroutine(out):
            out = await out
        return out


def invalid(msg="malformed JSON"):
    return lambda call: LLMResult(error=msg, error_kind="invalid_output", model_id="scripted", input_tokens=100, output_tokens=20)


def parsed(model_obj):
    return lambda call: LLMResult(parsed=model_obj, raw_text=model_obj.model_dump_json(), model_id="scripted",
                                  input_tokens=100, output_tokens=40)


def mock_answer():
    mock = MockProvider()
    return lambda call: mock.complete(call)


def sleeper(seconds: float):
    async def go(call):
        await asyncio.sleep(seconds)
        return LLMResult(error="late", error_kind="other")
    return go


def error(kind: str, msg: str = "boom"):
    return lambda call: LLMResult(error=msg, error_kind=kind, model_id="scripted")

"""A call the client abandoned must stop: otherwise a slow local model works through a growing queue of dead requests
(found by the first real-model T2 run: 27 of 28 calls timed out) and a paid provider would bill them."""
import asyncio
import glob
import json

import pytest
from fastapi import HTTPException
from fastapi.testclient import TestClient

from app.main import create_app, until_disconnect
from app.providers import LLMCall
from app.providers.base import Provider
from app.providers.compat_provider import CompatProvider
from app.prompts import render_state
from app.schemas import AgentDecision, ProbeAnswer
from app.services import decide as decide_svc
from app.services.pipeline import Runtime
from conftest import make_context


class FakeRequest:
    def __init__(self):
        self.gone = False

    async def is_disconnected(self):
        return self.gone


class SlowProvider(Provider):
    name = "slow"

    def __init__(self):
        self.started = self.cancelled = False

    async def complete(self, call):
        self.started = True
        try:
            await asyncio.sleep(60)
        except asyncio.CancelledError:
            self.cancelled = True
            raise


def test_client_disconnect_stops_the_model_and_is_logged(settings):
    settings.timeout_s = 30.0
    provider = SlowProvider()
    rt = Runtime(settings=settings, provider=provider)
    request = FakeRequest()

    async def scenario():
        call = asyncio.ensure_future(until_disconnect(request, decide_svc.decide(rt, make_context()), poll_s=0.01))
        while not provider.started:
            await asyncio.sleep(0.01)
        request.gone = True
        with pytest.raises(HTTPException) as e:
            await call
        return e.value.status_code

    assert asyncio.run(scenario()) == 499
    assert provider.cancelled, "the provider call was cancelled, so the model stops working on it"
    lines = [json.loads(l) for f in glob.glob(settings.log_dir + "/*.jsonl") for l in open(f, encoding="utf-8")]
    assert [l["validation"] for l in lines] == ["cancelled"]
    assert lines[0]["costUsd"] == 0.0


def test_a_finished_call_returns_normally():
    async def work():
        return 42

    assert asyncio.run(until_disconnect(FakeRequest(), work(), poll_s=0.01)) == 42


class _Completions:
    pass


def _call(task, model):
    return LLMCall(task=task, system="SYSTEM", user="U", output_model=model, model="m", temperature=0.3, max_tokens=64, context=None)


def test_constrained_decoding_keeps_decide_prompts_small(settings):
    p = CompatProvider(settings, client=_Completions())
    slim = p._request(_call("decide", AgentDecision), "json_schema")
    assert slim["messages"][0]["content"] == "SYSTEM", "the server enforces the schema; don't repeat it"
    assert slim["response_format"]["json_schema"]["schema"]["title"] == "AgentDecision"
    # Without constrained decoding the model needs the schema in the prompt; other tasks keep it for its definitions.
    assert "JSON schema" in p._request(_call("decide", AgentDecision), "json_object")["messages"][0]["content"]
    assert "JSON schema" in p._request(_call("probe", ProbeAnswer), "json_schema")["messages"][0]["content"]


def test_state_is_compact_json():
    text = render_state({"a": 1, "b": [1, 2]})
    assert '{"a":1,"b":[1,2]}' in text


def test_health_says_whether_the_model_is_local(settings):
    assert TestClient(create_app(settings)).get("/health").json()["local"] is False

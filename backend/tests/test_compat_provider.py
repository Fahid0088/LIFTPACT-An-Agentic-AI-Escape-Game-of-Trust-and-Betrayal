"""The OpenAI-compatible adapter used for the free options (Ollama, Gemini, Groq, OpenRouter), with a stub client."""
import asyncio
import types

import pytest

from app.config import Settings
from app.providers import make_provider
from app.providers.base import LLMCall
from app.providers.compat_provider import CompatProvider, extract_json
from app.schemas import ProbeAnswer


class StatusError(Exception):
    def __init__(self, status, msg):
        super().__init__(msg)
        self.status_code = status


class StubCompletions:
    def __init__(self, replies):
        self.replies = list(replies)
        self.requests = []

    async def create(self, **kwargs):
        self.requests.append(kwargs)
        reply = self.replies.pop(0)
        if isinstance(reply, Exception):
            raise reply
        text, finish = reply if isinstance(reply, tuple) else (reply, "stop")
        msg = types.SimpleNamespace(content=text)
        return types.SimpleNamespace(choices=[types.SimpleNamespace(message=msg, finish_reason=finish)], model="qwen-stub",
                                     usage=types.SimpleNamespace(prompt_tokens=50, completion_tokens=9))


def provider(settings, replies, mode="json_schema"):
    settings.provider = "ollama"
    settings.compat_structured = mode
    comp = StubCompletions(replies)
    p = CompatProvider(settings, client=types.SimpleNamespace(chat=types.SimpleNamespace(completions=comp)))
    p._openai = types.SimpleNamespace(APIStatusError=StatusError)
    return p, comp


def call():
    return LLMCall(task="probe", system="Answer.", user="Q?", output_model=ProbeAnswer, model="qwen2.5:7b",
                   temperature=0.0, max_tokens=256)


def test_json_schema_request_and_parse(settings):
    p, comp = provider(settings, ['{"answer": "yes", "confidence": 0.8}'])
    res = asyncio.run(p.complete(call()))
    assert res.ok and res.parsed.answer == "yes" and res.input_tokens == 50 and res.model_id == "qwen-stub"
    req = comp.requests[0]
    assert req["response_format"]["type"] == "json_schema"
    assert req["response_format"]["json_schema"]["schema"]["title"] == "ProbeAnswer"
    assert "JSON schema" in req["messages"][0]["content"], "the schema is also in the prompt (helps small models)"
    assert req["temperature"] == 0.0


def test_steps_down_when_server_rejects_a_mode(settings):
    p, comp = provider(settings, [StatusError(400, "response_format json_schema not supported"),
                                  StatusError(400, "json_object not supported"),
                                  '{"answer": "no", "confidence": 1}'])
    res = asyncio.run(p.complete(call()))
    assert res.ok and p.mode == "prompt"
    assert [r.get("response_format", {}).get("type") for r in comp.requests] == ["json_schema", "json_object", None]


def test_drops_temperature_if_rejected(settings):
    p, comp = provider(settings, [StatusError(400, "temperature is not supported for this model"),
                                  '{"answer": "unknown", "confidence": 0.5}'])
    res = asyncio.run(p.complete(call()))
    assert res.ok and "temperature" not in comp.requests[1] and res.temperature_sent is None


@pytest.mark.parametrize("text", ['```json\n{"answer": "yes", "confidence": 0.9}\n```',
                                  'Sure! Here is the JSON: {"answer": "yes", "confidence": 0.9} Hope that helps.'])
def test_tolerates_fences_and_prose(settings, text):
    p, _ = provider(settings, [text], mode="prompt")
    assert asyncio.run(p.complete(call())).ok


def test_invalid_answers_are_repairable_errors(settings):
    for text in ['not json at all', '{"answer": "maybe", "confidence": 0.9}', ('{"answer": "ye', "length")]:
        p, _ = provider(settings, [text])
        res = asyncio.run(p.complete(call()))
        assert not res.ok and res.error_kind == "invalid_output", text


def test_server_error_is_not_repaired(settings):
    p, _ = provider(settings, [StatusError(503, "overloaded")])
    res = asyncio.run(p.complete(call()))
    assert res.error_kind == "server"


def test_extract_json():
    assert extract_json('{"a": 1}') == {"a": 1}
    assert extract_json("```\n{\"a\": 2}\n```") == {"a": 2}
    assert extract_json("x {\"a\": 3} y") == {"a": 3}
    assert extract_json("nothing") is None


def test_presets(monkeypatch):
    monkeypatch.delenv("LLM_TIMEOUT_S", raising=False)
    monkeypatch.delenv("COMPAT_BASE_URL", raising=False)
    monkeypatch.setenv("LLM_PROVIDER", "ollama")
    monkeypatch.setenv("COMPAT_GAMEPLAY_MODEL", "qwen2.5:7b")
    s = Settings()
    assert s.is_compat and s.compat_base_url.startswith("http://localhost:11434") and s.compat_key_env is None
    assert s.timeout_s == 60.0 and s.model_for("gameplay") == "qwen2.5:7b" and s.model_for("strong") == "qwen2.5:7b"
    assert s.cost("qwen2.5:7b", 10_000, 10_000) == 0.0
    monkeypatch.setenv("LLM_PROVIDER", "gemini")
    g = Settings()
    assert g.compat_base_url.startswith("https://generativelanguage.googleapis.com") and g.compat_key_env == "GEMINI_API_KEY"
    assert isinstance(make_provider(g), CompatProvider)

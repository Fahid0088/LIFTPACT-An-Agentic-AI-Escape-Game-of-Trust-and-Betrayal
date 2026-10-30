"""Provider adapters (with stubbed SDK clients) and the 'no secrets in the repository' acceptance check."""
import asyncio
import re
import types
from pathlib import Path

import pytest

from app.providers.base import LLMCall
from app.providers.openai_provider import OpenAIProvider
from app.schemas import ProbeAnswer

REPO = Path(__file__).resolve().parents[2]


def _call():
    return LLMCall(task="probe", system="s", user="u", output_model=ProbeAnswer, model="m", temperature=0.0, max_tokens=64)


class _Completions:
    def __init__(self, message, finish="stop"):
        self.message, self.finish = message, finish
        self.kwargs = None

    async def parse(self, **kwargs):
        self.kwargs = kwargs
        choice = types.SimpleNamespace(message=self.message, finish_reason=self.finish)
        return types.SimpleNamespace(choices=[choice], model="stub-model",
                                     usage=types.SimpleNamespace(prompt_tokens=11, completion_tokens=7))


def _openai(message, settings):
    comp = _Completions(message)
    client = types.SimpleNamespace(chat=types.SimpleNamespace(completions=comp))
    return OpenAIProvider(settings, client=client), comp


def test_openai_adapter_parsed(settings):
    prov, comp = _openai(types.SimpleNamespace(parsed=ProbeAnswer(answer="yes", confidence=0.9), refusal=None, content="{}"), settings)
    res = asyncio.run(prov.complete(_call()))
    assert res.ok and res.input_tokens == 11 and res.output_tokens == 7 and res.model_id == "stub-model"
    assert comp.kwargs["response_format"] is ProbeAnswer and comp.kwargs["temperature"] == 0.0


def test_openai_adapter_refusal(settings):
    prov, _ = _openai(types.SimpleNamespace(parsed=None, refusal="I can't help with that.", content=None), settings)
    res = asyncio.run(prov.complete(_call()))
    assert not res.ok and res.error_kind == "refusal"


def test_anthropic_adapter_never_sends_sampling_parameters(settings):
    anthropic = pytest.importorskip("anthropic")
    from app.providers.anthropic_provider import AnthropicProvider

    prov = AnthropicProvider(settings)
    seen = {}

    async def fake_parse(**kwargs):
        seen.update(kwargs)
        usage = types.SimpleNamespace(input_tokens=5, output_tokens=3)
        return types.SimpleNamespace(content=[types.SimpleNamespace(type="text", text="{}")], usage=usage,
                                     model="claude-haiku-5-5", stop_reason="end_turn", stop_details=None,
                                     parsed_output=ProbeAnswer(answer="no", confidence=1.0))

    prov.client = types.SimpleNamespace(messages=types.SimpleNamespace(parse=fake_parse))
    res = asyncio.run(prov.complete(_call()))
    assert res.ok and res.temperature_sent is None
    assert not {"temperature", "top_p", "top_k"} & set(seen), "API 2026-10-21 rejects sampling parameters"
    assert seen["output_format"] is ProbeAnswer and seen["output_config"] == {"effort": settings.anthropic_effort}


KEY = re.compile(r"(sk-ant-api\d\d-[A-Za-z0-9_\-]{20,}|sk-proj-[A-Za-z0-9_\-]{20,}|sk-[A-Za-z0-9]{40,})")
SKIP_DIRS = {".git", "Library", "Temp", "Logs", "Builds", ".venv", "venv", "__pycache__", "ThirdPartyDownloads",
             "node_modules", "results", "logs", ".pytest_cache"}


def test_repository_contains_no_api_keys():
    hits = []
    for path in REPO.rglob("*"):
        if path.is_dir() or any(part in SKIP_DIRS for part in path.parts) or path.stat().st_size > 2_000_000:
            continue
        if path.name == ".env":
            continue   # git-ignored local secrets file
        if path.suffix.lower() not in {".py", ".cs", ".md", ".json", ".jsonl", ".txt", ".yml", ".yaml", ".toml",
                                       ".example", ".cfg", ".ini", ".asset", ".unity", ".prefab", ".env", ""}:
            continue
        try:
            text = path.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue
        if path.name == Path(__file__).name:
            continue
        hits += [f"{path.relative_to(REPO)}" for _ in KEY.finditer(text)]
    assert not hits, f"possible API keys in: {sorted(set(hits))}"


def test_env_file_is_git_ignored():
    ignore = (REPO / ".gitignore").read_text(encoding="utf-8")
    assert ".env" in ignore

"""Reliability: malformed → repair → fallback, illegal action rejected, timeout → fallback, guards, cache, logging."""
import asyncio
import json
import os

from app.schemas import AgentDecision, CandidateOut, PromiseExtraction
from app.services.decide import decide
from app.services.pipeline import Runtime
from conftest import make_context
from fakes import ScriptedProvider, error, invalid, mock_answer, parsed, sleeper


def run(settings, provider, ctx=None):
    rt = Runtime(settings=settings, provider=provider)
    decision, meta = asyncio.run(decide(rt, ctx or make_context()))
    return rt, decision, meta


def legal_decision(action="a2", **kw):
    return AgentDecision(spokenDialogue=kw.pop("say", "Sure."), internalIntent="obtain_item",
                         candidateActions=[CandidateOut(legalActionId=action, rationale="x")], selectedActionId=action,
                         shortDecisionReason="Take the note.", confidence=0.8, **kw)


def test_ok_first_try(settings):
    _, d, meta = run(settings, ScriptedProvider([parsed(legal_decision())]))
    assert meta.validation == "ok" and not meta.fallback and d.selectedActionId == "a2"


def test_malformed_then_repair(settings):
    p = ScriptedProvider([invalid(), parsed(legal_decision())])
    _, d, meta = run(settings, p)
    assert meta.validation == "repair" and d.selectedActionId == "a2"
    assert "previous answer was rejected" in p.calls[1].user and "malformed JSON" in p.calls[1].user
    assert meta.inputTokens == 200, "tokens of both attempts are counted"


def test_malformed_twice_then_fallback(settings):
    _, d, meta = run(settings, ScriptedProvider([invalid(), invalid()]))
    assert meta.fallback and meta.validation == "fallback" and "invalid_output" in meta.fallbackReason
    assert d.selectedActionId == "a3", "fallback picks a legal Wait"
    assert d.confidence == 0.0 and d.spokenDialogue == ""


def test_illegal_action_is_rejected_then_repaired(settings):
    p = ScriptedProvider([parsed(legal_decision("a99")), parsed(legal_decision("a1"))])
    _, d, meta = run(settings, p)
    assert meta.validation == "repair" and d.selectedActionId == "a1"
    assert "a99" in p.calls[1].user and "not one of the legal action ids" in p.calls[1].user


def test_illegal_action_twice_falls_back(settings):
    _, d, meta = run(settings, ScriptedProvider([parsed(legal_decision("a99"))]))
    assert meta.fallback and d.selectedActionId in {"a1", "a2", "a3"}


def test_timeout_falls_back_without_repair(settings):
    p = ScriptedProvider([sleeper(10.0)])
    _, d, meta = run(settings, p)
    assert meta.fallback and meta.fallbackReason.startswith("timeout") and len(p.calls) == 1


def test_server_error_falls_back_without_repair(settings):
    p = ScriptedProvider([error("server", "HTTP 529")])
    _, _, meta = run(settings, p)
    assert meta.fallback and meta.fallbackReason.startswith("server") and len(p.calls) == 1


def test_refusal_gets_one_repair(settings):
    p = ScriptedProvider([error("refusal"), parsed(legal_decision())])
    _, _, meta = run(settings, p)
    assert meta.validation == "repair" and len(p.calls) == 2


def test_vote_rationale_only_in_C_M3(settings):
    with_rationale = legal_decision(voteRationale="I trust them.")
    _, d, meta = run(settings, ScriptedProvider([parsed(with_rationale)]), make_context(condition="C"))
    assert meta.validation == "ok" and d.voteRationale is None
    _, d, meta = run(settings, ScriptedProvider([parsed(legal_decision()), parsed(with_rationale)]), make_context(condition="C_M3"))
    assert meta.validation == "repair" and d.voteRationale == "I trust them."


def test_kill_switch_budget_rate_limit_and_config(settings):
    settings.kill_switch = True
    rt, _, meta = run(settings, ScriptedProvider([parsed(legal_decision())]))
    assert meta.fallbackReason == "kill_switch" and meta.inputTokens == 0
    settings.kill_switch = False

    settings.budget_gameplay_usd = 0.0
    _, _, meta = run(settings, ScriptedProvider([parsed(legal_decision())]))
    assert meta.fallbackReason == "daily_budget"
    settings.budget_gameplay_usd = 100.0

    settings.rate_limit_per_min = 2
    rt = Runtime(settings=settings, provider=ScriptedProvider([parsed(legal_decision())]))
    metas = [asyncio.run(decide(rt, make_context()))[1] for _ in range(3)]
    assert [m.fallbackReason for m in metas][2] == "rate_limited"
    settings.rate_limit_per_min = 1000

    settings.provider = "openai"            # selected, but no model id configured
    settings.openai_gameplay_model = ""
    _, _, meta = run(settings, ScriptedProvider([parsed(legal_decision())]))
    assert meta.fallbackReason == "provider_not_configured"


def test_experiment_budget_is_separate(settings):
    settings.budget_gameplay_usd = 0.0
    _, _, meta = run(settings, ScriptedProvider([parsed(legal_decision())]), make_context(runKind="experiment", runId="t2"))
    assert meta.validation == "ok"


def test_cache_hit_for_gameplay_but_never_for_experiments(settings):
    p = ScriptedProvider([parsed(legal_decision())])
    rt = Runtime(settings=settings, provider=p)
    asyncio.run(decide(rt, make_context()))
    _, meta = asyncio.run(decide(rt, make_context()))
    assert meta.cached and len(p.calls) == 1
    asyncio.run(decide(rt, make_context(runKind="experiment")))
    asyncio.run(decide(rt, make_context(runKind="experiment")))
    assert len(p.calls) == 3, "experiment repeats must be independent samples"


def test_log_line_has_research_fields_and_no_keys(settings, monkeypatch):
    fake_key = "sk-ant-" + "api03-" + "X" * 32   # built at runtime so no key-like literal sits in the source
    monkeypatch.setenv("ANTHROPIC_API_KEY", fake_key)
    leaky = legal_decision(say=fake_key)
    rt, _, meta = run(settings, ScriptedProvider([parsed(leaky)]))
    settings.log_prompts = True
    rt2 = Runtime(settings=settings, provider=ScriptedProvider([parsed(leaky)]))
    asyncio.run(decide(rt2, make_context(sessionId="s2")))
    path = rt.logger.path()
    lines = [json.loads(l) for l in open(path, encoding="utf-8")]
    assert len(lines) == 2
    rec = lines[0]
    for field in ("requestId", "sessionId", "runId", "agentId", "endpoint", "condition", "model", "promptVersion",
                  "promptHash", "inputTokens", "outputTokens", "latencyMs", "costUsd", "validation",
                  "temperatureRequested", "temperatureSent"):
        assert field in rec, field
    assert "prompt" not in rec and "prompt" in lines[1], "full prompts only with LOG_PROMPTS=true"
    text = open(path, encoding="utf-8").read()
    assert "sk-ant-api03" not in text and "[REDACTED]" in text


def test_mock_decide_is_deterministic(settings):
    _, a, ma = run(settings, ScriptedProvider([mock_answer()]))
    _, b, _ = run(settings, ScriptedProvider([mock_answer()]))
    assert a == b and a.selectedActionId == "a1" and ma.validation == "ok"


def test_resume_cache_answers_a_rerun_without_paying_and_keeps_repeats_independent(settings, tmp_path):
    from dataclasses import replace
    from app.services.pipeline import Job, Runtime, execute
    from app.schemas import ProbeAnswer

    s = replace(settings, resume_cache_file=str(tmp_path / "resume.db"))
    provider = ScriptedProvider([parsed(ProbeAnswer(answer="yes", confidence=0.9)), parsed(ProbeAnswer(answer="no", confidence=0.9))])
    rt = Runtime(settings=s, provider=provider)

    def job(session):
        return Job(endpoint="/v1/agent/probe", task="probe:PSA", system="sys", user="same prompt", output_model=ProbeAnswer, request=None,
                   fallback=lambda: ProbeAnswer(answer="unknown", confidence=0.0), session_id=session, run_kind="experiment")

    first, _ = asyncio.run(execute(rt, job("round_r0_npc")))
    again, meta = asyncio.run(execute(rt, job("round_r0_npc")))
    assert first.answer == again.answer == "yes" and meta.cached and meta.costUsd == 0.0
    assert len(provider.calls) == 1, "the rerun must not call the model"
    other, _ = asyncio.run(execute(rt, job("round_r1_npc")))
    assert other.answer == "no" and len(provider.calls) == 2, "another repeat is an independent sample"


def test_global_limit_sends_play_offline_but_never_experiments(settings):
    from dataclasses import replace
    from app.services.pipeline import Job, Runtime, execute
    from app.schemas import ProbeAnswer

    s = replace(settings, global_rate_limit_per_min=1)
    provider = ScriptedProvider([parsed(ProbeAnswer(answer="yes", confidence=0.9))] * 3)
    rt = Runtime(settings=s, provider=provider)

    def job(session, kind="gameplay"):
        return Job(endpoint="/v1/agent/probe", task="probe:PSA", system="sys", user="q " + session, output_model=ProbeAnswer, request=None,
                   fallback=lambda: ProbeAnswer(answer="unknown", confidence=0.0), session_id=session, run_kind=kind)

    _, first = asyncio.run(execute(rt, job("a")))
    _, second = asyncio.run(execute(rt, job("b")))
    assert not first.fallback and second.fallback and second.fallbackReason.startswith("busy")
    assert not rt.global_limiter.has_room()
    _, exp = asyncio.run(execute(rt, job("c", "experiment")))
    assert not exp.fallback, "the shared limit protects public play, never an experiment"

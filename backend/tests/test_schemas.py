import json
from pathlib import Path

import pytest
from pydantic import ValidationError

from app import export_schema
from app.schemas import (AgentContext, AgentDecision, DecideResponse, LeakageVerdict, PromiseExtraction, sentence_count)
from conftest import make_context


def test_context_round_trip(ctx):
    again = AgentContext.model_validate_json(ctx.model_dump_json())
    assert again == ctx


def test_context_rejects_unknown_fields_and_duplicate_actions():
    with pytest.raises(ValidationError):
        make_context(secretField=1)
    with pytest.raises(ValidationError):
        make_context(legalActions=[{"id": "a1", "description": "x"}, {"id": "a1", "description": "y"}])
    with pytest.raises(ValidationError):
        make_context(legalActions=[])
    with pytest.raises(ValidationError):
        make_context(recentDialogue=[{"speakerId": "player", "text": str(i)} for i in range(7)])


def _decision(**kw):
    base = dict(spokenDialogue="Fine.", internalIntent="trade", selectedActionId="a1", shortDecisionReason="It helps.",
                confidence=0.7, candidateActions=[{"legalActionId": "a1", "rationale": "x"}])
    base.update(kw)
    return base


def test_decision_round_trip_and_limits():
    d = AgentDecision.model_validate(_decision())
    assert AgentDecision.model_validate_json(d.model_dump_json()) == d
    for bad in (dict(spokenDialogue="One. Two. Three."), dict(shortDecisionReason=" ".join(["w"] * 21)),
                dict(confidence=1.5), dict(candidateActions=[]),
                dict(candidateActions=[{"legalActionId": f"a{i}", "rationale": ""} for i in range(4)]),
                dict(internalIntent="world_domination")):
        with pytest.raises(ValidationError):
            AgentDecision.model_validate(_decision(**bad))


def test_sentence_count():
    assert sentence_count("") == 0
    assert sentence_count("Hello there.") == 1
    assert sentence_count("Fine. I'll do it!") == 2
    assert sentence_count("Wait... what? No.") == 3


def test_other_outputs_validate():
    PromiseExtraction.model_validate({"isPromise": True, "verifiable": True, "consequent": {"type": "GIVE", "itemId": "elevator_fuse"}})
    with pytest.raises(ValidationError):
        PromiseExtraction.model_validate({"isPromise": True, "verifiable": True, "consequent": {"type": "TELEPORT"}})
    with pytest.raises(ValidationError):
        LeakageVerdict.model_validate({"leaks": False, "rationaleShort": " ".join(["w"] * 31)})


def test_contract_schema_is_exported_and_current():
    built = export_schema.build()
    assert set(built["endpoints"]) == {"POST /v1/agent/decide", "POST /v1/dialogue/respond", "POST /v1/promise/extract",
                                       "POST /v1/claim/extract", "POST /v1/agent/probe", "POST /v1/judge/leakage"}
    for name in ("AgentContext", "AgentDecision", "DecideResponse", "PromiseExtraction", "CallMeta", "LeakageVerdict"):
        assert name in built["$defs"]
    path = Path(__file__).resolve().parents[1] / "contract" / "schema.json"
    assert path.exists(), "run: python -m app.export_schema"
    assert json.loads(path.read_text(encoding="utf-8")) == json.loads(json.dumps(built, sort_keys=True)), \
        "contract/schema.json is stale: run python -m app.export_schema"
    assert DecideResponse.model_json_schema()["title"] == "DecideResponse"


def test_contract_fields_and_samples_are_current():
    """Unity's contract tests read fields.json and samples/*.json; both must match the models."""
    root = Path(__file__).resolve().parents[1] / "contract"
    assert json.loads((root / "fields.json").read_text(encoding="utf-8")) == export_schema.build_fields(), \
        "contract/fields.json is stale: run python -m app.export_schema"
    built = export_schema.build_samples()
    for name, pair in built.items():
        on_disk = json.loads((root / "samples" / f"{name}.response.json").read_text(encoding="utf-8"))
        assert on_disk == pair["response"], f"samples/{name}.response.json is stale: run python -m app.export_schema"

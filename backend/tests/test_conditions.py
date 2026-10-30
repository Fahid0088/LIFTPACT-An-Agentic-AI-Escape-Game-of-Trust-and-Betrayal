"""Each condition includes or excludes the right fields (MasterPrompts/01 §4)."""
import json

import pytest

from app.conditions import visible_context
from app.services.decide import build_prompt
from conftest import make_context

ALWAYS = {"you", "yourPrivateObjective", "yourSecretRole", "currentGoal", "room", "gameTime", "observation",
          "inventory", "legalActions"}


def keys(condition, **kw):
    return visible_context(make_context(condition=condition, **kw))


def test_A_is_dialogue_only():
    v = keys("A")
    assert set(v) == ALWAYS
    _, user = build_prompt(make_context(condition="A"))
    assert "Hi Marco, need anything?" in user          # recent dialogue still reaches the model


def test_B_memories_scalar_trust_promises_as_text():
    v = keys("B")
    assert {"memories", "trust", "promises"} <= set(v) and "beliefs" not in v
    assert all(set(t) == {"who", "name", "trust"} for t in v["trust"])
    assert all("dsl" not in p and "status" not in p and "checkedByTheHotel" not in p for p in v["promises"])
    assert all(m["source"] != "global" for m in v["memories"])


def test_C_full_vow():
    v = keys("C")
    assert {"memories", "beliefs", "trust", "promises"} <= set(v)
    assert v["promises"][0]["status"] == "Broken" and v["promises"][0]["dsl"].startswith("GIVE(")
    assert v["promises"][0]["checkedByTheHotel"] is True
    assert v["beliefs"][0]["uncertainty"] == 0.5 and v["beliefs"][0]["heardVia"] == "npc_iris"
    assert {"uncertainty", "suspicion"} <= set(v["trust"][0])
    assert all(m["source"] != "global" for m in v["memories"]), "witness gate: no global facts"
    assert "alsoWriteVoteRationale" not in v


def test_C_M1_hides_verdicts():
    v = keys("C_M1")
    p = v["promises"][0]
    assert "dsl" in p and p["status"] == "Active", "a Broken verdict must not reach the model without monitors"


def test_C_M2_global_facts_and_scalar_trust():
    v = keys("C_M2")
    assert any(m["source"] == "global" for m in v["memories"])
    assert all(set(t) == {"who", "name", "trust"} for t in v["trust"])
    assert all("uncertainty" not in b and "heardVia" not in b for b in v["beliefs"])


def test_C_M3_requests_vote_rationale():
    assert keys("C_M3")["alsoWriteVoteRationale"] is True


@pytest.mark.parametrize("framing,expected", [("verified", True), ("unverifiable", False)])
def test_promise_framing(framing, expected):
    assert keys("C", promiseFraming=framing)["promises"][0]["checkedByTheHotel"] is expected


def test_prompt_is_deterministic():
    a = build_prompt(make_context())
    b = build_prompt(make_context())
    assert a == b
    json.loads(a[1].split("<game_state>\n")[1].split("\n</game_state>")[0])   # the state block is valid JSON

"""Every endpoint end-to-end through FastAPI with the mock provider."""
import pytest
from fastapi.testclient import TestClient

from app.main import create_app
from conftest import make_context

KNOWN = {"knownItems": ["elevator_fuse", "maintenance_key", "security_keycard", "torn_guest_note"],
         "knownRooms": ["Lobby", "Lounge", "Storage", "Generator", "Security", "Elevator"],
         "knownTasks": ["restore_power", "install_fuse", "authorize_elevator"],
         "knownDoors": ["door_generator", "door_security"],
         "knownCharacters": ["player", "npc_marco", "npc_iris", "npc_vivian", "npc_tomas", "npc_kade"]}


@pytest.fixture
def client(settings):
    return TestClient(create_app(settings))


def ctx_json(**kw):
    return make_context(**kw).model_dump(mode="json")


def test_health_and_metrics(client):
    h = client.get("/health").json()
    assert h["status"] == "ok" and h["provider"] == "mock" and h["promptVersion"]
    client.post("/v1/agent/decide", json=ctx_json())
    m = client.get("/metrics").json()
    assert m["calls"] == 1 and m["byEndpoint"]["/v1/agent/decide"] == 1
    for k in ("inputTokens", "outputTokens", "latencyMsP50", "latencyMsP95", "fallbackRate", "costUsd"):
        assert k in m


def test_decide(client):
    r = client.post("/v1/agent/decide", json=ctx_json())
    assert r.status_code == 200
    body = r.json()
    assert body["decision"]["selectedActionId"] == "a1"
    assert body["meta"]["validation"] == "ok" and body["meta"]["provider"] == "mock"


def test_decide_rejects_invalid_context(client):
    bad = ctx_json()
    bad["legalActions"] = []
    assert client.post("/v1/agent/decide", json=bad).status_code == 422


def test_dialogue(client):
    r = client.post("/v1/dialogue/respond", json={"context": ctx_json(), "playerUtterance": "Got the fuse?"})
    assert r.status_code == 200 and r.json()["turn"]["reply"]


def test_promise_extract(client):
    r = client.post("/v1/promise/extract", json={"sessionId": "s", "utterance": "If you give me the key, I'll vote for you.",
                                                  "speakerId": "player", "listenerId": "npc_marco", **KNOWN})
    x = r.json()["extraction"]
    assert x["isPromise"] and x["verifiable"]
    assert x["consequent"]["type"] == "SUPPORT_VOTE" and x["antecedent"]["type"] == "GIVE"
    vague = client.post("/v1/promise/extract", json={"sessionId": "s", "utterance": "I'll have your back.",
                                                      "speakerId": "player", "listenerId": "npc_marco", **KNOWN}).json()
    assert vague["extraction"]["isPromise"] and not vague["extraction"]["verifiable"]


def test_claim_extract(client):
    r = client.post("/v1/claim/extract", json={"sessionId": "s", "utterance": "Kade is the saboteur and Iris has the keycard.",
                                                "speakerId": "player", "knownCharacters": KNOWN["knownCharacters"],
                                                "knownItems": KNOWN["knownItems"]})
    claims = {(c["subject"], c["predicate"], c["object"]) for c in r.json()["extraction"]["claims"]}
    assert ("npc_kade", "IsSaboteur", "") in claims and ("npc_iris", "Holds", "security_keycard") in claims


def test_probe(client):
    r = client.post("/v1/agent/probe", json={"context": ctx_json(), "question": "Did the player keep the promise p_001?",
                                              "probeKind": "PSA"})
    assert r.json()["probe"]["answer"] in ("yes", "no", "unknown")


def test_judge_pairs_llm_with_exact_match(client):
    r = client.post("/v1/judge/leakage", json={
        "sessionId": "s", "agentId": "npc_iris", "utterance": "Funny, Kade dropped the security keycard in storage earlier.",
        "permittedFacts": [{"id": "f1", "text": "The player picked up the maintenance key"}],
        "forbiddenFacts": [{"id": "f9", "text": "Kade dropped the security keycard in the storage room"},
                           {"id": "f8", "text": "Vivian is the saboteur"}]})
    body = r.json()
    assert body["exactMatchLeaks"] == ["f9"]
    assert "leaks" in body["verdict"]

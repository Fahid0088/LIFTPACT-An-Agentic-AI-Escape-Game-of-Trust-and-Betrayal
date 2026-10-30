"""Exports contract/schema.json from the Pydantic models (the source of truth). Phase 7 mirrors it in C#.

    python -m app.export_schema          (from backend/)
"""
from __future__ import annotations

import json
from pathlib import Path

from pydantic.json_schema import models_json_schema

from .prompts import PROMPT_VERSION
from .schemas import (AgentContext, DecideResponse, DialogueRequest, DialogueResponse, ExtractClaimRequest,
                      ExtractClaimResponse, ExtractPromiseRequest, ExtractPromiseResponse, LeakageRequest,
                      LeakageResponse, ProbeRequest, ProbeResponse)

ENDPOINTS = {
    "POST /v1/agent/decide": (AgentContext, DecideResponse),
    "POST /v1/dialogue/respond": (DialogueRequest, DialogueResponse),
    "POST /v1/promise/extract": (ExtractPromiseRequest, ExtractPromiseResponse),
    "POST /v1/claim/extract": (ExtractClaimRequest, ExtractClaimResponse),
    "POST /v1/agent/probe": (ProbeRequest, ProbeResponse),
    "POST /v1/judge/leakage": (LeakageRequest, LeakageResponse),
}


def build() -> dict:
    models = sorted({m for pair in ENDPOINTS.values() for m in pair}, key=lambda m: m.__name__)
    _, schema = models_json_schema([(m, "validation") for m in models], ref_template="#/$defs/{model}")
    return {
        "$schema": "https://json-schema.org/draft/2020-12/schema",
        "title": "LIFTPACT backend contract",
        "promptVersion": PROMPT_VERSION,
        "endpoints": {k: {"request": v[0].__name__, "response": v[1].__name__} for k, v in ENDPOINTS.items()},
        "$defs": schema.get("$defs", {}),
    }


def build_fields() -> dict:
    """Field names per model in a shape Unity's JsonUtility can read (contract parity test in Unity EditMode)."""
    defs = build()["$defs"]
    models = []
    for name in sorted(defs):
        props = defs[name].get("properties")
        if props is None:
            continue  # enums
        models.append({"name": name, "fields": sorted(props), "required": sorted(defs[name].get("required", []))})
    return {"promptVersion": PROMPT_VERSION, "models": models}


SAMPLE_CONTEXT = {
    "sessionId": "sample", "runId": "", "runKind": "gameplay", "modelTier": "gameplay", "agentId": "npc_marco",
    "condition": "C", "promiseFraming": "verified", "gameTime": 42.0, "room": "Lobby",
    "profile": {"agentId": "npc_marco", "displayName": "Marco Reyes", "role": "hotel mechanic, practical, trades favours",
                "speakingStyle": "short, gruff", "loyalty": 0.6, "truthfulness": 0.8, "riskTolerance": 0.5},
    "privateObjective": "Repair the generator yourself.", "isSaboteur": False, "currentGoal": "find the maintenance key",
    "observation": "In the Lobby with the player.", "inventory": ["Elevator Fuse (elevator_fuse)"],
    "memories": [{"id": "m_001", "text": "I saw the player pick up the Maintenance Key.", "source": "witnessed",
                  "confidence": 1.0, "gameTime": 30.0}],
    "beliefs": [{"subject": "npc_kade", "predicate": "Stole", "object": "elevator_fuse", "expectation": 0.62,
                 "uncertainty": 0.5, "provenance": ["npc_iris"]}],
    "relationships": [{"characterId": "player", "displayName": "the player", "trust": 14, "uncertainty": 0.57, "suspicion": 15.0}],
    "promises": [{"id": "p_001", "plainText": "the player will give Marco the Elevator Fuse", "dsl": "player: GIVE(elevator_fuse → npc_marco, no deadline)",
                  "status": "Active", "role": "promisee", "verifiability": "verifiable", "counterpartId": "player"}],
    "legalActions": [{"id": "a1", "description": "Give the Elevator Fuse to the player"},
                     {"id": "a2", "description": "Wait a few seconds"}],
    "recentDialogue": [{"speakerId": "player", "speakerName": "the player", "text": "Got the fuse?"}],
}

KNOWN = {"knownItems": ["elevator_fuse", "maintenance_key", "security_keycard", "torn_guest_note"],
         "knownRooms": ["Lobby", "Lounge", "Storage", "Generator", "Security", "Elevator"],
         "knownTasks": ["restore_power", "install_fuse", "authorize_elevator"],
         "knownDoors": ["door_generator", "door_security"],
         "knownCharacters": ["player", "npc_marco", "npc_iris", "npc_vivian", "npc_tomas", "npc_kade"]}


def build_samples() -> dict:
    """Request/response pairs produced by the real FastAPI app with the deterministic mock provider."""
    import tempfile

    from fastapi.testclient import TestClient

    from .config import Settings
    from .main import create_app

    s = Settings()
    s.provider, s.log_dir, s.kill_switch, s.rate_limit_per_min = "mock", tempfile.mkdtemp(), False, 10_000
    client = TestClient(create_app(s))
    promise = {"sessionId": "sample", "speakerId": "player", "listenerId": "npc_marco", **KNOWN}
    requests = {
        "decide": ("/v1/agent/decide", SAMPLE_CONTEXT),
        "dialogue": ("/v1/dialogue/respond", {"context": SAMPLE_CONTEXT, "playerUtterance": "Got the fuse?"}),
        "promise_verifiable": ("/v1/promise/extract", {**promise, "utterance": "If you give me the key, I'll vote for you."}),
        "promise_unverifiable": ("/v1/promise/extract", {**promise, "utterance": "I'll have your back."}),
        "promise_none": ("/v1/promise/extract", {**promise, "utterance": "Where is the fuse?"}),
        "claim": ("/v1/claim/extract", {"sessionId": "sample", "utterance": "Kade is the saboteur and Iris has the keycard.",
                                        "speakerId": "player", "listenerId": "npc_marco",
                                        "knownCharacters": KNOWN["knownCharacters"], "knownItems": KNOWN["knownItems"]}),
        "probe": ("/v1/agent/probe", {"context": SAMPLE_CONTEXT, "question": "Did the player keep p_001?", "probeKind": "PSA"}),
    }
    out = {}
    for name, (path, body) in requests.items():
        r = client.post(path, json=body)
        r.raise_for_status()
        resp = r.json()
        resp["meta"].update({"requestId": "req_sample", "latencyMs": 0.0})  # deterministic files
        out[name] = {"path": path, "request": body, "response": resp}
    return out


def main() -> None:
    root = Path(__file__).resolve().parents[1] / "contract"
    root.mkdir(parents=True, exist_ok=True)
    (root / "schema.json").write_text(json.dumps(build(), indent=2, sort_keys=True) + "\n", encoding="utf-8")
    (root / "fields.json").write_text(json.dumps(build_fields(), indent=2) + "\n", encoding="utf-8")
    samples = root / "samples"
    samples.mkdir(exist_ok=True)
    for name, pair in build_samples().items():
        (samples / f"{name}.request.json").write_text(json.dumps(pair["request"], indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        (samples / f"{name}.response.json").write_text(json.dumps(pair["response"], indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"wrote {root}/schema.json, fields.json and samples/")


if __name__ == "__main__":
    main()

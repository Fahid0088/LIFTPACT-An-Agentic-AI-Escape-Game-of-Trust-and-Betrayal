import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from app.config import Settings  # noqa: E402
from app.schemas import AgentContext  # noqa: E402


def pytest_configure(config):
    config.addinivalue_line("markers", "live: calls a real LLM provider (needs a key; costs money). Run with -m live.")


def pytest_collection_modifyitems(config, items):
    if config.getoption("-m") and "live" in config.getoption("-m"):
        return
    skip = pytest.mark.skip(reason="live test: run with -m live and a real provider configured")
    for item in items:
        if "live" in item.keywords:
            item.add_marker(skip)


@pytest.fixture
def settings(tmp_path):
    s = Settings()
    s.provider = "mock"
    s.log_dir = str(tmp_path / "logs")
    s.timeout_s = 0.2
    s.max_retries = 0
    s.rate_limit_per_min = 1000
    s.kill_switch = False
    s.budget_gameplay_usd = 100.0
    s.budget_experiment_usd = 100.0
    return s


def make_context(**overrides) -> AgentContext:
    data = {
        "sessionId": "s1", "runId": "", "agentId": "npc_marco", "condition": "C", "gameTime": 42.0, "room": "Lobby",
        "profile": {"agentId": "npc_marco", "displayName": "Marco Reyes", "role": "hotel mechanic, practical, trades favours",
                    "speakingStyle": "short, gruff", "loyalty": 0.6, "truthfulness": 0.8, "riskTolerance": 0.5},
        "privateObjective": "Make sure the generator gets repaired by you personally before anyone else does",
        "isSaboteur": True,
        "currentGoal": "find the maintenance key",
        "observation": "You see the player and Dr. Iris Chen. The Torn Guest Note lies on the reception desk.",
        "inventory": ["Elevator Fuse"],
        "memories": [
            {"id": "m1", "text": "I saw You pick up the Maintenance Key in the Guest Lounge.", "source": "witnessed", "confidence": 1.0},
            {"id": "m2", "text": "Dr. Iris Chen told me: Kade Mercer stole the fuse.", "source": "told", "confidence": 0.6},
            {"id": "m3", "text": "Kade Mercer dropped the Security Keycard in the Storage Room.", "source": "global", "confidence": 1.0},
        ],
        "beliefs": [{"subject": "npc_kade", "predicate": "Stole", "object": "elevator_fuse", "expectation": 0.62,
                     "uncertainty": 0.5, "provenance": ["npc_iris"]}],
        "relationships": [{"characterId": "player", "displayName": "You", "trust": 14, "uncertainty": 0.57, "suspicion": 15},
                          {"characterId": "npc_iris", "displayName": "Dr. Iris Chen", "trust": 30, "uncertainty": 0.4, "suspicion": 7}],
        "promises": [{"id": "p_001", "plainText": "You will give Marco the Elevator Fuse before the elevator is fixed",
                      "dsl": "GIVE(elevator_fuse -> npc_marco, before:ElevatorOperational)", "status": "Broken",
                      "role": "promisee", "verifiability": "verifiable", "counterpartId": "player"}],
        "legalActions": [{"id": "a1", "description": "MoveTo(Storage Room)"},
                         {"id": "a2", "description": "PickUp(Torn Guest Note)"},
                         {"id": "a3", "description": "Wait(4s)"}],
        "recentDialogue": [{"speakerId": "player", "speakerName": "You", "text": "Hi Marco, need anything?"}],
    }
    data.update(overrides)
    return AgentContext.model_validate(data)


@pytest.fixture
def ctx():
    return make_context()

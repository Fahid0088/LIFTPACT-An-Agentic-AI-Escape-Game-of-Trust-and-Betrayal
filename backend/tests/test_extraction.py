"""Promise extraction on the labelled set: accuracy is PRINTED (a paper number), not asserted."""
import asyncio
import json

import pytest

from app.eval_extraction import load, run, score


def test_dataset_is_big_and_varied():
    rows = load()
    assert len(rows) >= 100
    cats = {r["category"].split("_")[0] for r in rows}
    for needed in ("conditional", "vague", "sarcasm", "refusal", "question", "deadline", "vote", "reported"):
        assert needed in cats, needed
    assert sum(not r["gold"]["isPromise"] for r in rows) >= 25
    assert sum(r["gold"]["isPromise"] and not r["gold"]["verifiable"] for r in rows) >= 10


def test_scoring_function():
    rows = [{"category": "x", "gold": {"isPromise": True, "verifiable": True, "antecedent": None,
                                        "consequent": {"type": "GIVE", "itemId": "f", "deadline": {"kind": "None"}}}}]
    good = [{"isPromise": True, "verifiable": True, "antecedent": None,
             "consequent": {"type": "GIVE", "itemId": "f", "targetCharacterId": "", "deadline": {"kind": "None"}}}]
    bad = [{"isPromise": True, "verifiable": True, "antecedent": None,
            "consequent": {"type": "GIVE", "itemId": "g", "deadline": {"kind": "None"}}}]
    assert score(rows, good)["compilation"]["precision"] == 1.0
    assert score(rows, bad)["compilation"]["precision"] == 0.0


def test_rule_baseline_extraction_accuracy(settings, capsys):
    result = asyncio.run(run(settings))
    summary = {k: v for k, v in result.items() if k != "items"}
    with capsys.disabled():
        print("\n[EXTRACTION] " + json.dumps(summary))
    assert result["n"] >= 100 and result["fallbacks"] == 0

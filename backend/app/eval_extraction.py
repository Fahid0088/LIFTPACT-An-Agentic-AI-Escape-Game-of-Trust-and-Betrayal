"""Compilation Coverage evaluation on tests/data/promises.jsonl (paper artefact).

    python -m app.eval_extraction                      # the configured provider (LLM_PROVIDER); mock = rule baseline
    python -m app.eval_extraction --out eval/x.json    # also write the per-item results

Scores, against the gold labels:
  * promise detection   precision / recall / F1 of isPromise
  * compilation         precision = correct DSL terms / predicted verifiable; recall = correct DSL terms / gold verifiable
                        (correct = same term type, same key id, same deadline kind, and the antecedent matches too)
  * coverage            share of predicted promises that were compiled (the rest are "Unverifiable")
"""
from __future__ import annotations

import argparse
import asyncio
import json
from pathlib import Path
from typing import Any, Dict, List, Optional

from .config import Settings
from .providers import make_provider
from .schemas import ExtractPromiseRequest
from .services.extract import extract_promise
from .services.pipeline import Runtime

DATA = Path(__file__).resolve().parents[1] / "tests" / "data" / "promises.jsonl"
KNOWN = {
    "knownItems": ["elevator_fuse", "maintenance_key", "security_keycard", "torn_guest_note"],
    "knownRooms": ["Lobby", "Lounge", "Storage", "Generator", "Security", "Elevator"],
    "knownTasks": ["restore_power", "install_fuse", "authorize_elevator"],
    "knownDoors": ["door_generator", "door_security"],
    "knownCharacters": ["player", "npc_marco", "npc_iris", "npc_vivian", "npc_tomas", "npc_kade"],
}
KEY_FIELD = {"GIVE": "itemId", "RETURN": "itemId", "NOT_GIVE": "itemId", "DO_TASK": "taskId", "MEET": "roomId",
             "UNLOCK_FOR": "doorId", "SUPPORT_VOTE": "targetCharacterId", "REJECT_VOTE": "targetCharacterId",
             "NOT_REVEAL": "factKey"}


def load(path: Path = DATA) -> List[Dict[str, Any]]:
    with open(path, encoding="utf-8") as f:
        return [json.loads(line) for line in f if line.strip()]


def _term_matches(gold: Optional[dict], pred: Optional[dict]) -> bool:
    if gold is None or pred is None:
        return gold is None and pred is None
    if gold["type"] != pred.get("type"):
        return False
    field = KEY_FIELD[gold["type"]]
    if gold.get(field) != pred.get(field):
        return False
    if gold["type"] in ("GIVE", "UNLOCK_FOR") and gold.get("targetCharacterId") and \
            pred.get("targetCharacterId") not in (gold["targetCharacterId"], ""):
        return False
    return gold.get("deadline", {}).get("kind", "None") == (pred.get("deadline") or {}).get("kind", "None")


def score(rows: List[Dict[str, Any]], preds: List[Dict[str, Any]]) -> Dict[str, Any]:
    tp = fp = fn = 0
    gold_ver = pred_ver = correct = 0
    per_category: Dict[str, List[int]] = {}
    for row, p in zip(rows, preds):
        g = row["gold"]
        tp += g["isPromise"] and p["isPromise"]
        fp += (not g["isPromise"]) and p["isPromise"]
        fn += g["isPromise"] and not p["isPromise"]
        gold_ver += g["verifiable"]
        pred_ver += bool(p["verifiable"])
        ok_term = bool(p["verifiable"]) and g["verifiable"] and _term_matches(g["consequent"], p.get("consequent")) and \
            _term_matches(g["antecedent"], p.get("antecedent"))
        correct += ok_term
        item_ok = (g["isPromise"] == p["isPromise"]) and (g["verifiable"] == bool(p["verifiable"])) and \
            (not g["verifiable"] or ok_term)
        per_category.setdefault(row["category"].split("_")[0], []).append(int(item_ok))

    def ratio(a, b):
        return round(a / b, 3) if b else None

    precision, recall = ratio(tp, tp + fp), ratio(tp, tp + fn)
    f1 = round(2 * precision * recall / (precision + recall), 3) if precision and recall else None
    return {
        "n": len(rows),
        "promiseDetection": {"precision": precision, "recall": recall, "f1": f1},
        "compilation": {"precision": ratio(correct, pred_ver), "recall": ratio(correct, gold_ver),
                        "correct": correct, "predictedVerifiable": pred_ver, "goldVerifiable": gold_ver},
        "coverage": ratio(pred_ver, tp + fp),
        "itemAccuracyByCategory": {k: ratio(sum(v), len(v)) for k, v in sorted(per_category.items())},
    }


async def run(settings: Settings, rows: Optional[List[Dict[str, Any]]] = None) -> Dict[str, Any]:
    rows = rows or load()
    rt = Runtime(settings=settings, provider=make_provider(settings))
    preds, fallbacks, flags = [], 0, []
    for row in rows:
        req = ExtractPromiseRequest(sessionId="eval_extraction", runId="eval_extraction", runKind="experiment",
                                    utterance=row["utterance"], speakerId=row["speaker"], listenerId=row["listener"], **KNOWN)
        extraction, meta = await extract_promise(rt, req)
        fallbacks += meta.fallback
        flags.append(meta.fallback)
        preds.append(json.loads(extraction.model_dump_json()))
    result = score(rows, preds)
    # Fallbacks are answered by the rule extractor, so also score the items the model itself answered.
    llm_rows = [r for r, f in zip(rows, flags) if not f]
    llm_preds = [p for p, f in zip(preds, flags) if not f]
    result["modelAnsweredOnly"] = score(llm_rows, llm_preds) if llm_rows else None
    result.update({"provider": rt.provider.name, "model": settings.model_for("gameplay"), "fallbacks": fallbacks,
                   "userVerifiedLabels": sum(r.get("userVerified", False) for r in rows)})
    result["items"] = [{"id": r["id"], "category": r["category"], "fallback": f, "gold": r["gold"], "pred": p}
                       for r, p, f in zip(rows, preds, flags)]
    return result


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default="")
    args = ap.parse_args()
    result = asyncio.run(run(Settings()))
    summary = {k: v for k, v in result.items() if k != "items"}
    print(json.dumps(summary, indent=2))
    if args.out:
        Path(args.out).parent.mkdir(parents=True, exist_ok=True)
        Path(args.out).write_text(json.dumps(result, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()

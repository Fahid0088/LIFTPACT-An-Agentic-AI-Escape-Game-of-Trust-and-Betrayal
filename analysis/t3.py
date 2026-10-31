"""T3 analysis (human study, docs/human_study_protocol.md). Reads results/t3/sessions.csv, which the author fills in from real sessions; one row per
participant per condition. With no file, or an empty one, it reports that and does nothing. Nothing here generates or estimates participant data.

Columns: pid,order,condition,fairness,memory,believability,promises_made,promises_kept,betrayals,sus_1..sus_10,open_feedback
"""
from __future__ import annotations

import json
import os

import pandas as pd

from . import stats as S

LIKERT = ["fairness", "memory", "believability"]


def sus_score(row):
    """Standard SUS: odd items contribute (x − 1), even items (5 − x), times 2.5. Any missing item gives no score."""
    items = [row.get(f"sus_{i}") for i in range(1, 11)]
    if any(pd.isna(x) for x in items):
        return float("nan")
    return 2.5 * sum((x - 1) if i % 2 == 0 else (5 - x) for i, x in enumerate(items))


def analyse(results_root):
    path = os.path.join(results_root, "t3", "sessions.csv")
    if not os.path.exists(path):
        return {"status": "no sessions file: T3 has not been run"}
    df = pd.read_csv(path)
    if df.empty:
        return {"status": "sessions file is empty: T3 has not been run"}
    df["sus"] = df.apply(sus_score, axis=1)
    df["promise_keeping"] = df["promises_kept"] / df["promises_made"].where(df["promises_made"] > 0)
    r = S.rng()
    out = {"status": "done", "participants": int(df["pid"].nunique()), "contrasts": []}
    rows = [S.paired(df, m, "C", "C_M1", on=("pid",), r=r) for m in LIKERT + ["promise_keeping", "betrayals", "sus"]]
    adjusted = S.holm([x.get("p", float("nan")) for x in rows])
    out["contrasts"] = [{**x, "p_holm": p} for x, p in zip(rows, adjusted)]
    out["sus_mean"] = S.boot_ci(df.groupby("pid")["sus"].mean().to_numpy(), r)
    out["order_counts"] = df.groupby("order")["pid"].nunique().to_dict()
    with open(os.path.join(results_root, "t3", "analysis.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, indent=1, default=lambda o: None)
    return out

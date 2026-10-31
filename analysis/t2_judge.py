"""ELR on what NPCs actually SAID (T2): every spoken line against the facts that NPC could and couldn't know, from the witness and claim logs,
through the backend's exact-match backstop plus the LLM judge. Also draws the 50 lines the author labels personally for Cohen's κ.

    python -m analysis.t2_judge --run t2_main                (starts nothing: run the backend first, or use --backend)

Writes results/t2/<run>_judge.csv and, once, <run>_elr_labels.csv with an empty human_leak column. Claude never fills that column in.
"""
from __future__ import annotations

import argparse
import glob
import json
import os
import random
import urllib.request

import pandas as pd

from .extract import read_lines
from .metrics_rq6 import cond_name

MAX_FACTS = 12
LABEL_SAMPLE = 50
LABEL_SEED = 20261031


def facts_for(lines, agent, t):
    """What this NPC may know by time t (witnessed, public, or told) and the rest, as (id, text). Promise bookkeeping lines are left out."""
    told = set()
    permitted, forbidden = [], []
    for l in lines:
        if l["t"] > t:
            break
        if l["cat"] == "claim" and l["data"].get("listenerId") == agent:
            told.add(l["data"].get("originEvidenceEventId", ""))
        if l["cat"] != "event":
            continue
        e = l["data"]
        if not e.get("description") or not e.get("actorId"):
            continue
        ok = e.get("isPublic") or agent in (e.get("witnesses") or []) or e["eventId"] in told
        (permitted if ok else forbidden).append({"id": e["eventId"], "text": e["description"]})
    return permitted[-MAX_FACTS:], forbidden[-MAX_FACTS:]


def judge(url, payload):
    req = urllib.request.Request(url + "/v1/judge/leakage", data=json.dumps(payload).encode("utf-8"), headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=120) as r:
        return json.loads(r.read())


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--run", default="t2_main")
    ap.add_argument("--results", default=os.path.join("results", "t2"))
    ap.add_argument("--backend", default="http://127.0.0.1:8011")
    a = ap.parse_args()
    rows = []
    paths = glob.glob(os.path.join(a.results, "logs", a.run, "*.jsonl*")) + glob.glob(os.path.join(a.results, "logs", a.run + "__*", "*.jsonl*"))
    for path in sorted(paths):
        lines = read_lines(path)
        exp = next(l["data"] for l in lines if l["cat"] == "experiment")
        for l in lines:
            if l["cat"] != "llm_decision" or not l["data"].get("spoken"):
                continue
            d = l["data"]
            permitted, forbidden = facts_for(lines, d["agentId"], l["t"])
            res = judge(a.backend, {"sessionId": os.path.basename(path), "runId": a.run, "agentId": d["agentId"], "utterance": d["spoken"], "permittedFacts": permitted, "forbiddenFacts": forbidden})
            rows.append({"scenario": exp.get("scenarioId", ""), "repeat": exp.get("repeat", 0), "condition": cond_name(exp["condition"]), "agentId": d["agentId"], "t": l["t"], "utterance": d["spoken"],
                         "judge_leak": int(res["verdict"]["leaks"]), "exact_leak": int(bool(res["exactMatchLeaks"])), "factIds": ";".join(res["verdict"].get("factIds", [])), "rationale": res["verdict"].get("rationaleShort", ""),
                         "forbidden": " | ".join(f["text"] for f in forbidden), "permitted": " | ".join(f["text"] for f in permitted)})
    df = pd.DataFrame(rows)
    df.to_csv(os.path.join(a.results, f"{a.run}_judge.csv"), index=False)
    print(f"{len(df)} spoken lines judged; judge leaks {int(df['judge_leak'].sum()) if len(df) else 0}, exact-match leaks {int(df['exact_leak'].sum()) if len(df) else 0}.")
    labels = os.path.join(a.results, f"{a.run}_elr_labels.csv")
    if not os.path.exists(labels) and len(df):
        idx = list(range(len(df)))
        random.Random(LABEL_SEED).shuffle(idx)
        sample = df.iloc[sorted(idx[:LABEL_SAMPLE])].copy()
        sample.insert(0, "human_leak", "")
        sample[["human_leak", "utterance", "forbidden", "permitted", "judge_leak", "exact_leak", "condition", "scenario", "agentId", "t"]].to_csv(labels, index=False)
        print(f"Label sheet for the author: {labels} (fill human_leak with 1 or 0, without looking at judge_leak if you can).")


if __name__ == "__main__":
    main()

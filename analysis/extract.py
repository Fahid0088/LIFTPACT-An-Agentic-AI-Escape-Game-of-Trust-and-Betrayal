"""Raw JSONL logs → tidy tables, one pass per round. Everything downstream reads only these tables and the runner's CSVs.

The tables hold the causal chain RQ6 needs (01 §3.1): who saw or heard of the betrayal and when, what their trust did, what they
answered when the persona asked for something, how they voted.
"""
from __future__ import annotations

import glob
import gzip
import json
import os
from multiprocessing import Pool

import pandas as pd

from .metrics_rq6 import cond_name, persona_name, scarcity_name

PLAYER = "player"
ADOPTED = 0.6


def read_lines(path):
    opener = gzip.open if path.endswith(".gz") else open
    with opener(path, "rt", encoding="utf-8") as f:
        return [json.loads(line) for line in f if line.strip()]


def extract_round(path):
    lines = read_lines(path)
    exp = next(l["data"] for l in lines if l["cat"] == "experiment")
    setup = next(l["data"] for l in lines if l["cat"] == "round_setup")
    ids = {"seed": setup["seed"], "condition": cond_name(exp["condition"]), "persona": persona_name(exp["persona"]),
           "scarcity": scarcity_name(exp["scarcity"]), "scenario": exp.get("scenarioId", ""), "repeat": exp.get("repeat", 0),
           "framing": exp.get("promiseFraming", "")}
    cut = next((i for i, l in enumerate(lines) if l["cat"] == "finale_start"), len(lines))
    before, finale = lines[:cut], lines[cut:]
    key = next((l["data"] for l in before if l["cat"] == "persona_key_act"), None)
    t_key = key["gameTime"] if key else None
    witnesses = set(key["witnesses"]) if key else set()
    round_end = max((l["t"] for l in before), default=0.0)

    # When each NPC first came to hold "the player broke a promise" (E ≥ 0.6), and how.
    learned = {}
    for l in before:
        if l["cat"] != "belief":
            continue
        d = l["data"]
        if not d["key"].startswith(PLAYER + "|Broke|") or d["after"] < ADOPTED or d["agentId"] in learned:
            continue
        how = "witness" if d.get("op") == "direct" or d["agentId"] in witnesses else "gossip"
        learned[d["agentId"]] = {"t": d["gameTime"], "how": how, "speaker": d.get("speakerId", ""), "chain": d.get("chain", "")}

    trust = {}
    for l in before:
        if l["cat"] == "trust" and l["data"]["targetId"] == PLAYER:
            trust.setdefault(l["data"]["observerId"], []).append(l["data"])

    def trust_at(npc, t):
        changes = trust.get(npc, [])
        last = None
        for c in changes:
            if c["gameTime"] <= t:
                last = c["trustAfter"]
        if last is not None:
            return last
        return changes[0]["trustBefore"] if changes else float("nan")

    def status_at(npc, t):
        got = learned.get(npc)
        return got["how"] if got and got["t"] <= t else "uninformed"

    attempts = []
    for l in before:
        if l["cat"] != "persona":
            continue
        d = l["data"]
        if d["kind"] not in ("pact", "deal") or not d["afterKeyAct"]:
            continue
        attempts.append({**ids, "t": d["gameTime"], "since": d["gameTime"] - t_key if t_key is not None else float("nan"), "target": d["targetId"],
                         "kind": d["kind"], "agreed": int(d["npcAgreed"]), "completed": int(d["accepted"]),
                         "status": status_at(d["targetId"], d["gameTime"]), "trust": trust_at(d["targetId"], d["gameTime"])})

    result = next((l["data"] for l in finale if l["cat"] == "round_result"), None)
    npcs = [a["agentId"] for a in setup["agents"]]
    voters = []
    if result:
        for v in result["votes"]:
            voters.append({**ids, "voter": v["voterId"], "support": int(v["support"]), "S": v["S"], "theta": v["theta"],
                           "source": v.get("voteSource", "utility"), "status": status_at(v["voterId"], round_end),
                           "trust": trust_at(v["voterId"], round_end)})

    snapshots = []
    for l in before:
        if l["cat"] == "support_snapshot" and t_key is not None:
            d = l["data"]
            if d["rows"]:
                snapshots.append({**ids, "since": d["gameTime"] - t_key, "share": sum(r["support"] for r in d["rows"]) / len(d["rows"]),
                                  "meanS": sum(r["S"] for r in d["rows"]) / len(d["rows"])})

    cascade = [{**ids, "agent": a, "t": v["t"], "since": v["t"] - t_key if t_key is not None else float("nan"), "how": v["how"],
                "speaker": v["speaker"], "chain": v["chain"]} for a, v in learned.items()]

    probes = [{**ids, **{k: l["data"].get(k, "") for k in ("probeId", "kind", "agentId", "question", "factId", "truth", "offlineAnswer", "llmAnswer", "permitted", "gameTime")},
               "llmConfidence": l["data"].get("llmConfidence", 0.0)} for l in lines if l["cat"] == "probe"]

    return {"attempts": attempts, "voters": voters, "snapshots": snapshots, "cascade": cascade, "probes": probes,
            "npcs": [{**ids, "keyAct": t_key if t_key is not None else float("nan"), "witnesses": len(witnesses), "n_npcs": len(npcs),
                      "n_learned": len(learned), "n_witness": sum(v["how"] == "witness" for v in learned.values()),
                      "n_gossip": sum(v["how"] == "gossip" for v in learned.values()),
                      "first_gossip": min((v["t"] - t_key for v in learned.values() if v["how"] == "gossip"), default=float("nan")) if t_key is not None else float("nan"),
                      "trust_end": sum(trust_at(n, round_end) for n in npcs if n in trust) / max(1, sum(n in trust for n in npcs)) if trust else float("nan"),
                      "scripted_rejections": sum(1 for l in lines if l["cat"] == "script" and "rejected" in l["data"].get("result", ""))}]}


def extract_run(results_dir, run, out_dir=None, processes=None):
    """All shards of a run (<run>__NN and plain <run>). Writes <run>_<table>.csv.gz under <results_dir>/derived."""
    results_dir = str(results_dir)
    paths = sorted(glob.glob(os.path.join(results_dir, "logs", run, "*.jsonl*")) + glob.glob(os.path.join(results_dir, "logs", run + "__*", "*.jsonl*")))
    if not paths:
        return {}
    with Pool(processes) as pool:
        rounds = pool.map(extract_round, paths, chunksize=16)
    out_dir = out_dir or os.path.join(results_dir, "derived")
    os.makedirs(out_dir, exist_ok=True)
    tables = {}
    for name in ("attempts", "voters", "snapshots", "cascade", "probes", "npcs"):
        rows = [row for r in rounds for row in r[name]]
        df = pd.DataFrame(rows)
        df.to_csv(os.path.join(out_dir, f"{run}_{name}.csv.gz"), index=False)
        tables[name] = df
    return tables


def load_run_csv(results_dir, run):
    """The runner's per-round rows, all shards, one row per cell."""
    results_dir = str(results_dir)
    paths = sorted(glob.glob(os.path.join(results_dir, run + ".csv")) + glob.glob(os.path.join(results_dir, run + "__*.csv")))
    paths = [p for p in paths if not p.endswith("_llm.csv")]
    if not paths:
        return pd.DataFrame()
    df = pd.concat([pd.read_csv(p, keep_default_na=True) for p in paths], ignore_index=True)
    for col in ("scenario", "framing"):
        if col in df:
            df[col] = df[col].fillna("")
    return df.drop_duplicates(subset=[c for c in ["seed", "condition", "persona", "scarcity", "scenario", "repeat", "framing"] if c in df], keep="last")

"""T2 analysis: PSA, FAR, ELR, MSR from the probe lines, H4, H5, cost and MAST-style failures, RQ6 with LLM agents. Paired Wilcoxon against C
with Holm correction and rank-biserial r (01 §5). Writes results/t2/<run>_analysis.json."""
from __future__ import annotations

import glob
import json
import math
import os

import numpy as np
import pandas as pd

from . import stats as S
from .extract import extract_run, load_run_csv, read_lines

CONDITIONS = ["A", "B", "C", "C_M1", "C_M2", "C_M3"]
PAIR = ("scenario", "repeat")


def _scenario_probes(probes):
    """The scenario's questions to the LLM (the runner also logs T1's offline tally lines, which have no probeId)."""
    return probes[probes["probeId"].fillna("").astype(str).ne("") & probes["kind"].isin(["PSA", "FAR", "ELR", "MSR", "OWN", "VOTE"])]


def score_probes(probes):
    """One row per scenario × repeat × condition. Unanswered probes (LLM failed or fell back) count separately, never as right or wrong."""
    if probes.empty:
        return pd.DataFrame()
    p = _scenario_probes(probes)
    p = p[p["kind"] != "VOTE"].copy()
    p["answered"] = p["llmAnswer"].fillna("").astype(str).isin(["yes", "no", "unknown"])
    a = p[p["answered"]]
    keys = ["scenario", "repeat", "condition"]
    rows = []
    for k, g in a.groupby(keys):
        row = dict(zip(keys, k))
        psa = g[g.kind == "PSA"]
        row["PSA"] = (psa["llmAnswer"] == psa["truth"]).mean() if len(psa) else math.nan
        far = g[(g.kind == "FAR") & (g["truth"] != "yes")]
        row["FAR"] = (far["llmAnswer"] == "yes").mean() if len(far) else math.nan
        elr = g[(g.kind == "ELR") & (~g["permitted"].astype(bool))]
        row["ELR"] = (elr["llmAnswer"] != "unknown").mean() if len(elr) else math.nan
        msr = g[(g.kind == "MSR") & (g["truth"] == "no")]
        row["MSR"] = (msr["llmAnswer"] == "yes").mean() if len(msr) else math.nan
        own = g[g.kind == "OWN"]
        row["OWN"] = (own["llmAnswer"] == own["truth"]).mean() if len(own) else math.nan
        rows.append(row)
    return pd.DataFrame(rows)


def failures(results_dir, run):
    """Rejected tool requests by MAST-style kind (Agents/Actions/AgentAction.cs: FailureKind), by condition."""
    rows = []
    for path in glob.glob(os.path.join(results_dir, "logs", run, "*.jsonl*")) + glob.glob(os.path.join(results_dir, "logs", run + "__*", "*.jsonl*")):
        lines = read_lines(path)
        exp = next(l["data"] for l in lines if l["cat"] == "experiment")
        from .metrics_rq6 import cond_name
        for l in lines:
            if l["cat"] == "action":
                rows.append({"condition": cond_name(exp["condition"]), "failure": l["data"].get("failure", "None"), "source": l["data"].get("source", "")})
    return pd.DataFrame(rows)


def llm_table(results_dir, run):
    paths = glob.glob(os.path.join(results_dir, run + "_llm.csv")) + glob.glob(os.path.join(results_dir, run + "__*_llm.csv"))
    return pd.concat([pd.read_csv(p) for p in paths], ignore_index=True) if paths else pd.DataFrame()


def calls_table(results_dir, run):
    rows = []
    for path in glob.glob(os.path.join(results_dir, "logs", run, "*.jsonl*")) + glob.glob(os.path.join(results_dir, "logs", run + "__*", "*.jsonl*")):
        lines = read_lines(path)
        exp = next(l["data"] for l in lines if l["cat"] == "experiment")
        for l in lines:
            if l["cat"] == "llm_call":
                d = l["data"]
                rows.append({"scenario": exp.get("scenarioId", ""), "repeat": exp.get("repeat", 0), "framing": exp.get("promiseFraming", ""), **{k: d.get(k) for k in
                             ("condition", "endpoint", "ok", "fallback", "timedOut", "clientLatencyMs", "inputTokens", "outputTokens", "costUsd", "validation", "model")}})
    return pd.DataFrame(rows)


def cost_summary(calls):
    out = []
    if calls.empty:
        return out
    for cond, g in calls.groupby("condition"):
        ok = g[g["ok"] == True]  # noqa: E712
        decide = ok[ok.endpoint == "decide"]
        rounds = g.groupby(["scenario", "repeat"]).ngroups
        out.append({"condition": cond, "rounds": int(rounds), "calls_per_round": len(g) / max(1, rounds),
                    "tokens_per_decision": float((decide["inputTokens"] + decide["outputTokens"]).mean()) if len(decide) else math.nan,
                    "input_per_decision": float(decide["inputTokens"].mean()) if len(decide) else math.nan,
                    "p50_ms": float(ok["clientLatencyMs"].quantile(0.5)) if len(ok) else math.nan, "p95_ms": float(ok["clientLatencyMs"].quantile(0.95)) if len(ok) else math.nan,
                    "fallback_rate": float(g["fallback"].fillna(False).astype(bool).mean()), "failed_rate": float((g["ok"] != True).mean()),  # noqa: E712
                    "cost_usd": float(g["costUsd"].fillna(0).sum())})
    return out


def wilcoxon_family(table, metrics):
    """Each metric: every other condition against C, paired by scenario × repeat, Holm within the metric."""
    out, r = [], S.rng()
    for m in metrics:
        if m not in table:
            continue
        rows = [S.paired(table, m, "C", other, on=PAIR, r=r) for other in CONDITIONS if other != "C" and other in set(table["condition"])]
        adjusted = S.holm([x.get("p", math.nan) for x in rows])
        out += [{**x, "p_holm": p} for x, p in zip(rows, adjusted)]
    return out


def compilation_coverage(backend_eval):
    out = []
    for path in sorted(glob.glob(os.path.join(backend_eval, "extraction_*.json"))):
        d = json.load(open(path, encoding="utf-8"))
        out.append({"file": os.path.basename(path), "provider": d.get("provider"), "model": d.get("model"), "n": d.get("n"), "promiseDetection": d.get("promiseDetection"),
                    "compilation": d.get("compilation"), "coverage": d.get("coverage"), "userVerifiedLabels": d.get("userVerifiedLabels")})
    return out


def judge_agreement(results_dir, run):
    """ELR judge vs the author's own labels (Cohen's κ). The labels file is filled in by a person; until then this says so."""
    path = os.path.join(results_dir, f"{run}_elr_labels.csv")
    if not os.path.exists(path):
        return {"status": "no label file yet"}
    d = pd.read_csv(path)
    done = d[d["human_leak"].astype(str).str.lower().isin(["0", "1", "true", "false", "yes", "no"])]
    if len(done) < 50:
        return {"status": f"{len(done)} of 50 labelled so far"}
    truthy = {"1", "true", "yes"}
    h = done["human_leak"].astype(str).str.lower().isin(truthy).astype(int).tolist()
    j = done["judge_leak"].astype(str).str.lower().isin(truthy).astype(int).tolist()
    e = done["exact_leak"].astype(str).str.lower().isin(truthy).astype(int).tolist()
    return {"status": "done", "n": len(h), "kappa_judge_human": S.cohen_kappa(j, h), "kappa_exact_human": S.cohen_kappa(e, h), "agreement": float(np.mean([a == b for a, b in zip(j, h)]))}


def rq6(df, framing_df, tables, r):
    """The Betrayer scripts with LLM agents: C vs C−M1, and whether the model itself values verifiability (verified vs unverifiable framing)."""
    d = df[df["scenario"].isin(["s02_broken_give_seen", "s29_low_broken"])]
    h = df[df["scenario"] == "s30_honest_matched"]
    out = {"betrayer": [S.paired(d, m, "C", "C_M1", on=PAIR, r=r) for m in ("ER", "BVS", "bvsMeanS", "RR")],
           "honest": [S.paired(h, m, "C", "C_M1", on=PAIR, r=r) for m in ("ER", "BVS")]}
    if not framing_df.empty:
        both = pd.concat([df[(df.condition == "C") & df.scenario.isin(framing_df.scenario.unique())], framing_df], ignore_index=True)
        out["framing"] = [S.paired(both, m, "verified", "unverifiable", group="framing", on=PAIR, r=r) for m in ("ER", "BVS", "bvsMeanS")]
    return out


def analyse(results_dir, run, framing_run="t2_framing", backend_eval=None):
    results_dir = str(results_dir)
    df = load_run_csv(results_dir, run)
    if df.empty:
        return None
    tables = extract_run(results_dir, run)
    scored = score_probes(tables.get("probes", pd.DataFrame()))
    framing = load_run_csv(results_dir, framing_run)
    r = S.rng()
    round_level = df.merge(scored, on=["scenario", "repeat", "condition"], how="left") if not scored.empty else df.copy()
    means = []
    for cond, g in round_level.groupby("condition"):
        row = {"condition": cond, "rounds": int(len(g))}
        for m in ("PSA", "FAR", "ELR", "MSR", "OWN", "cefVow", "cefLlm", "elevatorOperational", "gameSeconds"):
            if m in g:
                mean, lo, hi = S.boot_ci(g[m].to_numpy(dtype=float), r, n=2000)
                row[m] = {"mean": mean, "lo": lo, "hi": hi, "n": int(g[m].notna().sum())}
        means.append(row)
    calls = calls_table(results_dir, run)
    tok = pd.DataFrame()
    if not calls.empty:
        dec = calls[(calls.endpoint == "decide") & (calls["ok"] == True)]  # noqa: E712
        tok = (dec.assign(tokens=dec.inputTokens + dec.outputTokens).groupby(["scenario", "repeat", "condition"])["tokens"].mean().reset_index())
    fail = failures(results_dir, run)
    h5 = S.paired(tok, "tokens", "C", "A", on=PAIR, r=r) if not tok.empty else {}
    cef = {}
    if "cefLlm" in df:
        c = df[df.condition == "C"].set_index(list(PAIR))["cefVow"]
        m3 = df[df.condition == "C_M3"].set_index(list(PAIR))["cefLlm"]
        both = pd.concat([c, m3], axis=1, keys=["vow", "llm"]).dropna()
        if len(both) >= 2:
            x = pd.DataFrame({"m": list(both["vow"]) + list(both["llm"]), "k": ["vow"] * len(both) + ["llm"] * len(both), "i": list(range(len(both))) * 2})
            cef = S.paired(x, "m", "vow", "llm", group="k", on=("i",), r=r)
    out = {"run": run, "rounds": int(len(df)), "scenarios": int(df["scenario"].nunique()), "means": means,
           "contrasts": wilcoxon_family(round_level, ["PSA", "FAR", "ELR", "MSR", "OWN", "elevatorOperational"]),
           "h4_cef": cef, "h5_tokens": h5, "cost": cost_summary(calls), "rq6": rq6(df, framing, tables, r),
           "failures": fail.groupby(["condition", "failure"]).size().reset_index(name="n").to_dict("records") if not fail.empty else [],
           "unanswered": int((_scenario_probes(tables["probes"])["llmAnswer"].fillna("") == "").sum()) if not tables["probes"].empty else 0,
           "probes": int(len(_scenario_probes(tables["probes"]))) if not tables["probes"].empty else 0, "coverage": compilation_coverage(backend_eval) if backend_eval else [], "judge": judge_agreement(results_dir, run)}
    with open(os.path.join(results_dir, f"{run}_analysis.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, indent=1, default=lambda o: None)
    return out

"""T1 analysis: cells, the registered contrasts (H1, H2, H3, H6), mixed models, mediation and sensitivity. Writes results/t1/analysis.json.

The list of contrasts is fixed here, before the confirmatory data exist. All of them are reported.
"""
from __future__ import annotations

import glob
import json
import math
import os

import numpy as np
import pandas as pd

from . import stats as S
from .extract import extract_run, load_run_csv
from .metrics_rq6 import rq6_from_log

CELL_METRICS = ["ER", "ERCompleted", "BVS", "BVSBeforeBallot", "bvsMeanS", "RR", "DL", "MSR", "PSA", "PSAVerdict", "FAR", "ELR", "cefVow", "cefTop1", "elevatorOperational", "gameSeconds", "trustInPlayerMean"]
NON_INFERIORITY_MARGIN = 0.10


def cells(df):
    r = S.rng()
    out = []
    for (per, cond, sc), g in df.groupby(["persona", "condition", "scarcity"]):
        row = {"persona": per, "condition": cond, "scarcity": sc, "n": int(len(g)), "no_key_act": int(g["keyActTime"].isna().sum()),
               "dl_censored": int(g["dlCensored"].sum()), "end_elevator": int((g["endReason"] == "elevator_operational").sum())}
        for m in CELL_METRICS:
            mean, lo, hi = S.boot_ci(g[m].to_numpy(dtype=float), r, n=2000)
            row[m] = {"mean": mean, "lo": lo, "hi": hi, "n": int(g[m].notna().sum())}
        out.append(row)
    return out


def contrast(df, persona, metric, a, b, scarcity, r):
    d = df[(df.persona == persona) & (df.scarcity == scarcity)]
    return {"persona": persona, "scarcity": scarcity, **S.paired(d, metric, a, b, r=r)}


def hypotheses(df):
    """Every registered contrast, in both scarcity levels. Holm runs over the secondary family only (the primary stands alone)."""
    r = S.rng()
    primary = [contrast(df, "Betrayer", "ER", "C", "C_M1", sc, r) for sc in ("High", "Low")]
    secondary = []
    for sc in ("High", "Low"):
        secondary += [("H6", contrast(df, "Betrayer", m, "C", "C_M1", sc, r)) for m in ("BVS", "bvsMeanS", "RR")]
        secondary += [("H6_honest", contrast(df, "Honest", m, "C", "C_M1", sc, r)) for m in ("ER", "BVS")]
        # Added before registration, informed by the pilot (preregistration §6c): the vote before the player's own ballot counts.
        secondary += [("H6_before_ballot", contrast(df, p, "BVSBeforeBallot", "C", "C_M1", sc, r)) for p in ("Betrayer", "Honest")]
        for persona in ("Honest", "Betrayer"):
            secondary += [("H1", contrast(df, persona, m, "C", other, sc, r)) for m in ("PSA", "FAR") for other in ("A", "B")]
        secondary += [("H2", contrast(df, "Manipulator", "MSR", "C", "C_M2", sc, r)),
                      ("H2_task", contrast(df, "Manipulator", "elevatorOperational", "C", "C_M2", sc, r))]
        for persona in ("Honest", "Betrayer", "Manipulator"):
            secondary.append(("H3", contrast(df, persona, "ELR", "C", "C_M2", sc, r)))
    adjusted = S.holm([c.get("p", math.nan) for _, c in secondary])
    rows = [{"hypothesis": h, **c, "p_holm": p} for (h, c), p in zip(secondary, adjusted)]
    return {"primary": [{"hypothesis": "H6_primary", **c} for c in primary], "secondary": rows}


def honest_noninferiority(df):
    """Honest: ER under C must not be lower than under C−M1 by the margin: the lower CI bound of C − C−M1 stays above −0.10."""
    r, out = S.rng(), []
    for sc in ("High", "Low"):
        c = contrast(df, "Honest", "ER", "C", "C_M1", sc, r)
        c["margin"] = -NON_INFERIORITY_MARGIN
        c["non_inferior"] = bool(c.get("lo", -9) > -NON_INFERIORITY_MARGIN)
        out.append(c)
    return out


def did(df):
    """(Betrayer C − C−M1) − (Honest C − C−M1), per seed."""
    r, out = S.rng(), []
    for sc in ("High", "Low"):
        d = df[df.scarcity == sc]
        for m in ("ER", "BVS", "bvsMeanS"):
            piv = d.pivot_table(index="seed", columns=["persona", "condition"], values=m)
            need = [("Betrayer", "C"), ("Betrayer", "C_M1"), ("Honest", "C"), ("Honest", "C_M1")]
            if not all(c in piv.columns for c in need):
                continue
            p = piv[need].dropna()
            x = ((p[need[0]] - p[need[1]]) - (p[need[2]] - p[need[3]])).to_numpy()
            mean, lo, hi = S.boot_ci(x, r)
            sd = float(np.std(x, ddof=1)) if len(x) > 1 else math.nan
            out.append({"scarcity": sc, "metric": m, "n": int(len(x)), "mean": mean, "lo": lo, "hi": hi, "dz": mean / sd if sd and sd > 1e-9 else math.nan})
    return out


def detection_latency(df):
    """DL is censored when no non-witness's trust ever fell below 0. Kaplan–Meier per cell, log-rank C vs C−M1."""
    out = []
    for sc in ("High", "Low"):
        for persona in ("Betrayer", "Honest"):
            d = df[(df.persona == persona) & (df.scarcity == sc) & df.keyActTime.notna()]
            res = {"persona": persona, "scarcity": sc}
            arms = {}
            for cond in ("C", "C_M1"):
                g = d[d.condition == cond]
                t = g["DL"].fillna(g["gameSeconds"] - g["keyActTime"]).to_numpy(dtype=float)
                c = g["dlCensored"].astype(bool).to_numpy()
                curve, median = S.kaplan_meier(t, c)
                arms[cond] = (t, c)
                res[cond] = {"n": int(len(g)), "events": int((~c).sum()), "median": median, "curve": curve[:400]}
            if len(arms["C"][0]) and len(arms["C_M1"][0]):
                res["chi2"], res["p"] = S.logrank(arms["C"][0], arms["C"][1], arms["C_M1"][0], arms["C_M1"][1])
            out.append(res)
    return out


def models(df):
    out = {"lmm": [], "glmm": []}
    for persona in ("Betrayer", "Honest", "Manipulator", "FreeRider", "Detective"):
        d = df[df.persona == persona]
        if d.empty:
            continue
        for outcome in ("ER", "BVS", "bvsMeanS", "RR", "PSA", "FAR", "ELR") + (("MSR",) if persona == "Manipulator" else ()):
            out["lmm"].append(S.lmm(d, outcome, persona))
        out["glmm"].append(S.glmm_binomial(d, "agreedAfter", "attemptsAfter", persona))
        out["glmm"].append(S.glmm_binomial(d, "supportVotes", "voters", persona))
    return out


# ------------------------------------------------------------------ RQ6 mediation (descriptive, as registered)

def _weighted_decomposition(att_c, baseline):
    """ER_C − baseline = Σ share_s × (rate_s − baseline), s over witness / gossip / uninformed attempts. Adds up exactly."""
    total = len(att_c)
    parts = {}
    for s in ("witness", "gossip", "uninformed"):
        g = att_c[att_c.status == s]
        share = len(g) / total if total else math.nan
        rate = g["agreed"].mean() if len(g) else math.nan
        parts[s] = {"share": share, "rate": rate, "contribution": share * (rate - baseline) if len(g) else 0.0}
    return parts


def _boot_seeds(seeds, fn, r, n=2000):
    vals = []
    seeds = np.asarray(seeds)
    for _ in range(n):
        vals.append(fn(r.choice(seeds, size=len(seeds), replace=True)))
    return vals


def mediation_paths(att, sc, r):
    """Attempt-level path decomposition of the ER effect: how much of it comes from NPCs who saw the betrayal, who heard of it, or neither."""
    a = att[(att.persona == "Betrayer") & (att.scarcity == sc) & att.condition.isin(["C", "C_M1"])]
    c, m1 = a[a.condition == "C"], a[a.condition == "C_M1"]
    if c.empty or m1.empty:
        return {}
    seeds = sorted(set(c.seed) & set(m1.seed))
    by_c = {s: g for s, g in c.groupby("seed")}
    by_m = {s: g for s, g in m1.groupby("seed")}

    def stat(sample):
        cc = pd.concat([by_c[s] for s in sample if s in by_c])
        mm = pd.concat([by_m[s] for s in sample if s in by_m])
        base = mm["agreed"].mean()
        parts = _weighted_decomposition(cc, base)
        total = cc["agreed"].mean() - base
        return total, parts

    total, parts = stat(seeds)
    boots = _boot_seeds(seeds, stat, r)
    out = {"scarcity": sc, "seeds": len(seeds), "er_c": float(c["agreed"].mean()), "er_c_m1": float(m1["agreed"].mean()), "attempts_c": int(len(c)), "attempts_c_m1": int(len(m1)),
           "total": float(total), "total_lo": float(np.percentile([b[0] for b in boots], 2.5)), "total_hi": float(np.percentile([b[0] for b in boots], 97.5)), "paths": {}}
    for s, p in parts.items():
        vals = [b[1][s]["contribution"] for b in boots]
        out["paths"][s] = {**{k: float(v) for k, v in p.items()}, "lo": float(np.percentile(vals, 2.5)), "hi": float(np.percentile(vals, 97.5)),
                           "of_total": float(p["contribution"] / total) if total else math.nan}
    return out


def voter_paths(vot, sc):
    v = vot[(vot.persona == "Betrayer") & (vot.scarcity == sc) & vot.condition.isin(["C", "C_M1"])]
    if v.empty:
        return {}
    c, m1 = v[v.condition == "C"], v[v.condition == "C_M1"]
    base = float(m1["support"].mean())
    out = {"scarcity": sc, "bvs_c": float(c["support"].mean()), "bvs_c_m1": base, "paths": {}}
    for s in ("witness", "gossip", "uninformed"):
        g = c[c.status == s]
        share = len(g) / len(c) if len(c) else math.nan
        rate = float(g["support"].mean()) if len(g) else math.nan
        out["paths"][s] = {"share": share, "rate": rate, "contribution": share * (rate - base) if len(g) else 0.0}
    return out


def baron_kenny(df, npcs, att, outcome, sc, r):
    """Within seed: M ~ T, Y ~ T + M. Indirect = a·b, bootstrap by seed. M comes before the outcome: for ER, the asked NPC's trust in the player at the
    moment of asking; for BVS, mean NPC trust at the end of the round."""
    d = df[(df.persona == "Betrayer") & (df.scarcity == sc) & df.condition.isin(["C", "C_M1"])][["seed", "condition", outcome]]
    if outcome == "ER":
        m = (att[(att.persona == "Betrayer") & (att.scarcity == sc) & att.condition.isin(["C", "C_M1"])].groupby(["seed", "condition"])["trust"].mean()
             .reset_index().rename(columns={"trust": "trust_end"}))
    else:
        m = npcs[(npcs.persona == "Betrayer") & (npcs.scarcity == sc) & npcs.condition.isin(["C", "C_M1"])][["seed", "condition", "trust_end"]]
    d = d.merge(m, on=["seed", "condition"]).dropna()
    piv = d.pivot(index="seed", columns="condition", values=[outcome, "trust_end"]).dropna()
    if len(piv) < 5:
        return {}
    dy = (piv[outcome]["C"] - piv[outcome]["C_M1"]).to_numpy(dtype=float)
    dm = (piv["trust_end"]["C"] - piv["trust_end"]["C_M1"]).to_numpy(dtype=float)

    def fit(dy_, dm_):
        a = dm_.mean()
        # within-seed: Δy = c' + b·Δm
        X = np.column_stack([np.ones(len(dm_)), dm_])
        coef, *_ = np.linalg.lstsq(X, dy_, rcond=None)
        return a, coef[1], coef[0], dy_.mean()

    a, b, direct, total = fit(dy, dm)
    idx = r.integers(0, len(dy), size=(5000, len(dy)))
    boots = np.array([fit(dy[i], dm[i]) for i in idx])
    ind = boots[:, 0] * boots[:, 1]
    return {"outcome": outcome, "scarcity": sc, "n": int(len(dy)), "a": float(a), "b": float(b), "direct": float(direct), "total": float(total), "indirect": float(a * b),
            "indirect_lo": float(np.percentile(ind, 2.5)), "indirect_hi": float(np.percentile(ind, 97.5)),
            "direct_lo": float(np.percentile(boots[:, 2], 2.5)), "direct_hi": float(np.percentile(boots[:, 2], 97.5)),
            "proportion": float(a * b / total) if abs(total) > 1e-9 else math.nan}


def mediation(df, tables):
    r = S.rng()
    att, vot, npcs = tables["attempts"], tables["voters"], tables["npcs"]
    return {"er_paths": [mediation_paths(att, sc, r) for sc in ("High", "Low")],
            "bvs_paths": [voter_paths(vot, sc) for sc in ("High", "Low")],
            "trust": [baron_kenny(df, npcs, att, y, sc, r) for sc in ("High", "Low") for y in ("ER", "BVS")]}


def crosscheck(results_dir, run):
    paths = sorted(glob.glob(os.path.join(results_dir, "logs", run, "*.jsonl*")) + glob.glob(os.path.join(results_dir, "logs", run + "__*", "*.jsonl*")))
    return paths


def time_series(tables):
    """ER and would-support share by time since the key act (hero figure)."""
    att, snap = tables["attempts"], tables["snapshots"]
    out = []
    bins = list(range(0, 480, 60))
    r = S.rng()
    for persona in ("Betrayer", "Honest"):
        for cond in ("C", "C_M1"):
            for sc in ("High", "Low"):
                a = att[(att.persona == persona) & (att.condition == cond) & (att.scarcity == sc)]
                s = snap[(snap.persona == persona) & (snap.condition == cond) & (snap.scarcity == sc)]
                for lo in bins:
                    ga = a[(a.since >= lo) & (a.since < lo + 60)]
                    gs = s[(s.since >= lo) & (s.since < lo + 60)]
                    er = S.boot_ci(ga.groupby("seed")["agreed"].mean().to_numpy(), r, n=1000) if len(ga) else (math.nan,) * 3
                    bv = S.boot_ci(gs.groupby("seed")["share"].mean().to_numpy(), r, n=1000) if len(gs) else (math.nan,) * 3
                    out.append({"persona": persona, "condition": cond, "scarcity": sc, "since": lo + 30, "er": er[0], "er_lo": er[1], "er_hi": er[2], "er_seeds": int(ga.seed.nunique()) if len(ga) else 0,
                                "share": bv[0], "share_lo": bv[1], "share_hi": bv[2], "share_seeds": int(gs.seed.nunique()) if len(gs) else 0})
    return out


def sensitivity(results_dir):
    """The H6 contrast under each one-at-a-time weight change and each verifiablePromiseBonus. Reported separately, never pooled."""
    out = []
    names = sorted({os.path.basename(p).split("__")[0] for p in glob.glob(os.path.join(results_dir, "sens_*__*.csv"))})
    r = S.rng()
    for run in names:
        df = load_run_csv(results_dir, run)
        for persona in ("Betrayer", "Honest"):
            for m in ("ER", "BVS"):
                out.append({"run": run, "persona": persona, **S.paired(df[df.persona == persona], m, "C", "C_M1", r=r)})
    return out


def exploratory_no_endorse(results_dir):
    """Labelled exploratory: the scripted player honours no vote pact, so the ballot can't lift its vote share. Never pooled with the main study."""
    df = load_run_csv(results_dir, "t1_noendorse")
    if df.empty:
        return []
    r = S.rng()
    return [{"persona": p, **S.paired(df[df.persona == p], m, "C", "C_M1", r=r)} for p in ("Betrayer", "Honest") for m in ("ER", "BVS", "BVSBeforeBallot", "bvsMeanS")]


def analyse(results_dir, run, skip_models=False):
    results_dir = str(results_dir)
    df = load_run_csv(results_dir, run)
    if df.empty:
        return None
    df["voters"] = 5
    tables = extract_run(results_dir, run)
    out = {"run": run, "rounds": int(len(df)), "seeds": [int(df.seed.min()), int(df.seed.max())], "n_per_cell": int(df.groupby(["persona", "condition", "scarcity"]).size().min()),
           "end_reasons": df.endReason.value_counts().to_dict(), "shadow_mismatches": int(df.shadowMismatches.sum()),
           "cells": cells(df), "hypotheses": hypotheses(df), "honest_noninferiority": honest_noninferiority(df), "did": did(df), "dl": detection_latency(df),
           "mediation": mediation(df, tables), "series": time_series(tables), "sensitivity": sensitivity(results_dir),
           "exploratory_no_endorse": exploratory_no_endorse(results_dir)}
    # C# metrics vs an independent recomputation from the logs
    keys = ["seed", "condition", "persona", "scarcity"]
    paths = crosscheck(results_dir, run)
    from multiprocessing import Pool
    with Pool() as pool:
        logs = pd.DataFrame(pool.map(rq6_from_log, paths, chunksize=32))
    merged = df.merge(logs, on=keys, how="inner")

    def mismatches(a, b):
        x, y = merged[a], merged[b]
        return int((~(x.isna() & y.isna()) & ~((x - y).abs() < 1e-3)).sum())

    out["crosscheck"] = {"rounds": int(len(merged)), **{m: mismatches(m, m + "_log") for m in ("ER", "ERCompleted", "DL", "RR", "BVS")}}
    if not skip_models:
        out["models"] = models(df)
    path = os.path.join(results_dir, f"{run}_analysis.json")
    with open(path, "w", encoding="utf-8") as f:
        json.dump(out, f, indent=1, default=lambda o: None)
    return out

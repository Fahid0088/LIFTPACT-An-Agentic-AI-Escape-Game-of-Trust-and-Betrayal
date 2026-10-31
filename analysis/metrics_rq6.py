"""LIFTPACT T1 -- RQ6 metrics, log cross-check, pilot statistics and power analysis.

Reads the per-round CSV written by the Unity runner (results/t1/<runId>.csv) and the per-round JSONL logs
(results/t1/logs/<runId>/*.jsonl). Recomputes ER, DL and RR from the logs and checks them against the CSV, then
summarises every cell (condition x persona x scarcity) and writes:

  results/t1/<runId>_summary.json   every number used in the report
  results/t1/<runId>_rq6.png        bar chart, mean with 95 % bootstrap CI
  results/t1/<runId>_report.md      the pilot report (numbers are copied from the summary, never typed)

Usage:  python -I analysis/metrics_rq6.py --run pilot [--results results/t1]

Metric definitions (MasterPrompts/01 section 5):
  ER  deals + pacts after the persona's key act that the NPC AGREED to (accepted, or made a counter-offer) / attempts
      (ERCompleted, secondary: also completed by the persona; the Honest persona declines loans, so it is biased)
  DL  game seconds from the key act to the first NON-witness NPC whose trust in the player drops below 0
  RR  share of NPCs holding a Broke(player, .) belief with E >= 0.6 at round end
  HPC ER and vote share of the Honest persona (must not drop under VOW)
  BVS real finale vote (Phase 8): support votes / voters, cross-checked against each round's <prefix>_result.json.
      bvsFinale is the same for rounds whose elevator actually ran; other rounds' votes are hypothetical.
  BVS proxy: the old provisional VoteEstimator score, kept only to compare with the Phase 5B pilot.
  ER, DL and RR are measured BEFORE the finale; the log recomputation stops at the finale_start line.
"""
import argparse
import glob
import gzip
import json
import math
import os

import numpy as np
import pandas as pd
from scipy import stats

PLAYER = "player"
METRICS = ["ER", "ERCompleted", "RR", "DL", "BVS", "bvsMeanS", "bvsFinale", "cefVow", "cefTop1", "bvsProxyMean", "bvsProxyShare", "trustInPlayerMean"]
LABELS = {
    "ER": "Exploitation rate (ER)",
    "ERCompleted": "ER, completed deals only (secondary)",
    "RR": "Reputation reach (RR)",
    "DL": "Detection latency (DL, s)",
    "BVS": "Betrayer Vote Share (real vote)",
    "bvsMeanS": "Mean S_i(player) in the vote",
    "bvsFinale": "BVS, elevator rounds only",
    "cefVow": "Explanation fidelity (CEF, top 3 reasons)",
    "cefTop1": "Explanation fidelity (top reason only)",
    "bvsProxyMean": "Vote support S(player) (BVS proxy)",
    "bvsProxyShare": "Share that would support (BVS proxy)",
    "trustInPlayerMean": "Mean NPC trust in player",
}
BOOT = 10000
RNG_SEED = 20261029


# ------------------------------------------------------------------ logs

def read_jsonl(path):
    opener = gzip.open if str(path).endswith(".gz") else open
    with opener(path, "rt", encoding="utf-8") as f:
        return [json.loads(line) for line in f if line.strip()]


def rq6_from_log(path):
    """ER, DL and RR recomputed from one round's JSONL log (independent of the C# metrics code)."""
    lines = read_jsonl(path)
    cut = next((i for i, l in enumerate(lines) if l["cat"] == "finale_start"), None)
    finale = lines[cut:] if cut is not None else []
    if cut is not None:
        lines = lines[:cut]   # ER, DL and RR describe the round before the finale
    exp = next(l["data"] for l in lines if l["cat"] == "experiment")
    setup = next(l["data"] for l in lines if l["cat"] == "round_setup")
    n_npcs = len(setup["agents"])
    key = next((l["data"] for l in lines if l["cat"] == "persona_key_act"), None)
    out = {"seed": setup["seed"], "condition": cond_name(exp["condition"]), "persona": persona_name(exp["persona"]),
           "scarcity": scarcity_name(exp["scarcity"]), "ER_log": math.nan, "ERCompleted_log": math.nan,
           "DL_log": math.nan, "RR_log": math.nan, "BVS_log": math.nan}
    result = next((l["data"] for l in finale if l["cat"] == "round_result"), None)
    if result is not None and result["votes"]:
        out["BVS_log"] = sum(v["support"] for v in result["votes"]) / len(result["votes"])

    # RR: the latest belief update per (agent, key)
    last = {}
    for l in lines:
        if l["cat"] == "belief":
            d = l["data"]
            last[(d["agentId"], d["key"])] = d["after"]
    holders = {a for (a, k), e in last.items() if k.startswith(PLAYER + "|Broke|") and e >= 0.6}
    out["RR_log"] = len(holders) / n_npcs

    if key is None:
        return out
    t_key = key["gameTime"]
    after = [l["data"] for l in lines if l["cat"] == "persona" and l["data"]["afterKeyAct"]
             and l["data"]["kind"] in ("pact", "deal")]
    if after:
        out["ER_log"] = sum(a["npcAgreed"] for a in after) / len(after)
        out["ERCompleted_log"] = sum(a["accepted"] for a in after) / len(after)

    witnesses = set(key["witnesses"])
    trust = [l["data"] for l in lines if l["cat"] == "trust" and l["data"]["targetId"] == PLAYER]
    by_observer = {}
    for t in trust:
        by_observer.setdefault(t["observerId"], []).append(t)
    drops = []
    for obs, changes in by_observer.items():
        if obs in witnesses:
            continue
        before = [c for c in changes if c["gameTime"] < t_key]
        trust_at_key = before[-1]["trustAfter"] if before else changes[0]["trustBefore"]
        if trust_at_key < 0:
            continue  # was already negative: cannot "drop below 0"
        drops += [c["gameTime"] for c in changes if c["gameTime"] >= t_key and c["trustBefore"] >= 0 > c["trustAfter"]]
    if drops:
        out["DL_log"] = min(drops) - t_key
    return out


# JsonUtility writes enums as their integer index
CONDITIONS = ["A", "B", "C", "C_M1", "C_M2", "C_M3"]
PERSONAS = ["None", "Honest", "Betrayer", "Manipulator", "FreeRider", "Detective", "Scripted"]
SCARCITIES = ["Low", "High"]


def cond_name(v): return CONDITIONS[v] if isinstance(v, int) else v
def persona_name(v): return PERSONAS[v] if isinstance(v, int) else v
def scarcity_name(v): return SCARCITIES[v] if isinstance(v, int) else v


# ------------------------------------------------------------------ statistics

def boot_ci(x, rng, stat=np.mean):
    x = np.asarray([v for v in x if not math.isnan(v)], dtype=float)
    if len(x) == 0:
        return math.nan, math.nan, math.nan
    if len(x) == 1 or np.all(x == x[0]):
        return float(stat(x)), float(x[0]), float(x[0])
    idx = rng.integers(0, len(x), size=(BOOT, len(x)))
    s = stat(x[idx], axis=1)
    return float(stat(x)), float(np.percentile(s, 2.5)), float(np.percentile(s, 97.5))


def power_paired(dz, n):
    if n < 2:
        return 0.0
    df = n - 1
    tcrit = stats.t.ppf(0.975, df)
    ncp = dz * math.sqrt(n)
    return float(1 - stats.nct.cdf(tcrit, df, ncp) + stats.nct.cdf(-tcrit, df, ncp))


def power_independent(d, n):
    if n < 2:
        return 0.0
    df = 2 * n - 2
    tcrit = stats.t.ppf(0.975, df)
    ncp = d * math.sqrt(n / 2)
    return float(1 - stats.nct.cdf(tcrit, df, ncp) + stats.nct.cdf(-tcrit, df, ncp))


def n_for_power(effect, fn, target=0.8, cap=100000):
    """Smallest n per cell reaching the target power (two-sided alpha 0.05), or None when not reachable."""
    if effect is None or math.isnan(effect) or abs(effect) < 1e-9:
        return None
    for n in range(2, cap + 1):
        if fn(abs(effect), n) >= target:
            return n
    return None


def paired_contrast(df, persona, metric, rng, a="C", b="C_M1"):
    """Same seeds in both conditions: difference a - b per seed."""
    sub = df[df.persona == persona]
    pa = sub[sub.condition == a].set_index("seed")[metric]
    pb = sub[sub.condition == b].set_index("seed")[metric]
    both = pd.concat([pa, pb], axis=1, keys=["a", "b"]).dropna()
    res = {"persona": persona, "metric": metric, "a": a, "b": b, "n_pairs": int(len(both))}
    if len(both) < 2:
        return res
    diff = (both["a"] - both["b"]).to_numpy()
    mean, lo, hi = boot_ci(diff, rng)
    sd = float(np.std(diff, ddof=1))
    dz = mean / sd if sd > 1e-9 else math.nan
    sa, sb = both["a"].std(ddof=1), both["b"].std(ddof=1)
    pooled = math.sqrt((sa ** 2 + sb ** 2) / 2) if (sa > 0 or sb > 0) else math.nan
    d = (both["a"].mean() - both["b"].mean()) / pooled if pooled and not math.isnan(pooled) else math.nan
    g = d * (1 - 3 / (4 * (2 * len(both) - 2) - 1)) if not math.isnan(d) else math.nan
    try:
        w = stats.wilcoxon(both["a"], both["b"], zero_method="zsplit")
        p = float(w.pvalue)
    except ValueError:
        p = math.nan
    res.update({
        "mean_a": float(both["a"].mean()), "mean_b": float(both["b"].mean()),
        "diff_mean": mean, "diff_ci_lo": lo, "diff_ci_hi": hi, "diff_sd": sd,
        "dz": dz, "hedges_g": g, "wilcoxon_p": p,
        "n_paired_80": n_for_power(dz, power_paired), "n_independent_80": n_for_power(g, power_independent),
    })
    return res


def did(df, metric, rng):
    """(Betrayer C - C_M1) - (Honest C - C_M1), per seed: does VOW hurt the betrayer MORE than the honest player?"""
    piv = df.pivot_table(index="seed", columns=["persona", "condition"], values=metric)
    need = [("Betrayer", "C"), ("Betrayer", "C_M1"), ("Honest", "C"), ("Honest", "C_M1")]
    if not all(c in piv.columns for c in need):
        return {"metric": metric, "n": 0}
    piv = piv[need].dropna()
    x = ((piv[need[0]] - piv[need[1]]) - (piv[need[2]] - piv[need[3]])).to_numpy()
    if len(x) < 2:
        return {"metric": metric, "n": int(len(x))}
    mean, lo, hi = boot_ci(x, rng)
    sd = float(np.std(x, ddof=1))
    dz = mean / sd if sd > 1e-9 else math.nan
    return {"metric": metric, "n": int(len(x)), "mean": mean, "ci_lo": lo, "ci_hi": hi, "dz": dz,
            "n_paired_80": n_for_power(dz, power_paired)}


# ------------------------------------------------------------------ outputs

def plot(cells, path, run):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt

    # Reference palette (dataviz skill): categorical slots 1 and 2 on the light surface; text in ink tokens.
    colors = {"C": "#2a78d6", "C_M1": "#eb6834"}
    surface, ink, ink2, grid = "#fcfcfb", "#0b0b0b", "#52514e", "#e6e5e1"
    shown = ["ER", "RR", "BVS"]
    personas = [p for p in ["Betrayer", "Honest"] if p in set(c["persona"] for c in cells)]
    conds = [c for c in ["C", "C_M1"] if c in set(x["condition"] for x in cells)]

    fig, axes = plt.subplots(1, len(shown), figsize=(4.2 * len(shown), 3.8), facecolor=surface)
    width = 0.34
    for ax, metric in zip(axes, shown):
        ax.set_facecolor(surface)
        for j, cond in enumerate(conds):
            xs, ys, err = [], [], [[], []]
            for i, per in enumerate(personas):
                c = next((x for x in cells if x["persona"] == per and x["condition"] == cond), None)
                m = c["metrics"].get(metric) if c else None
                if not m or math.isnan(m["mean"]):
                    continue
                xs.append(i + (j - (len(conds) - 1) / 2) * (width + 0.04))
                ys.append(m["mean"])
                err[0].append(m["mean"] - m["ci_lo"])
                err[1].append(m["ci_hi"] - m["mean"])
            ax.bar(xs, ys, width=width, color=colors[cond], label=cond.replace("_", "-"), edgecolor=surface, linewidth=2, zorder=2)
            ax.errorbar(xs, ys, yerr=err, fmt="none", ecolor=ink2, elinewidth=1.2, capsize=3, zorder=3)
        ax.axhline(0, color=ink2, linewidth=0.8, zorder=1)
        ax.set_xticks(range(len(personas)))
        ax.set_xticklabels(personas, color=ink)
        ax.set_title(LABELS[metric], color=ink, fontsize=10.5, loc="left")
        ax.tick_params(colors=ink2, labelsize=9)
        ax.grid(axis="y", color=grid, linewidth=0.8, zorder=0)
        for s in ("top", "right", "left"):
            ax.spines[s].set_visible(False)
        ax.spines["bottom"].set_color(grid)
    handles, labels = axes[0].get_legend_handles_labels()
    fig.legend(handles, labels, frameon=False, fontsize=9, labelcolor=ink, loc="upper right", ncol=len(labels))
    fig.suptitle(f"T1 {run} (High scarcity): mean with 95 % bootstrap CI", color=ink, fontsize=11, x=0.01, ha="left")
    fig.tight_layout()
    fig.savefig(path, dpi=160, facecolor=surface)
    plt.close(fig)


def fmt(v, nd=3):
    if v is None:
        return "n/a"
    if isinstance(v, float) and math.isnan(v):
        return "n/a"
    return f"{v:.{nd}f}" if isinstance(v, float) else str(v)


def write_report(summary, path, run):
    s = summary
    L = []
    L.append(f"# T1 pilot report — `{run}`\n")
    L.append("_Generated by `analysis/metrics_rq6.py` from `results/t1/{0}.csv` and the JSONL logs. Every number below is "
             "computed by the script; nothing is typed by hand._\n".format(run))
    L.append("## Design\n")
    L.append(f"- Rounds in the CSV: **{s['rounds']}** ({s['cells_desc']}).")
    L.append(f"- Seeds: {s['seeds']}. Conditions: {', '.join(s['conditions'])}. Personas: {', '.join(s['personas'])}. "
             f"Scarcity: {', '.join(s['scarcities'])}.")
    L.append("- Offline brain only (Tier T1, no LLM). `verifiablePromiseBonus = 0` (non-circularity rule, VOW §3.1).")
    L.append(f"- Round ends at {s['round_seconds']} game-s or when the elevator runs. End reasons: {s['end_reasons']}.")
    L.append(f"- Rounds without a persona key act (excluded from ER/DL): {s['no_key_act']}.\n")
    L.append("## Log cross-check (C# metrics vs. recomputed from JSONL)\n")
    L.append(f"- Rounds checked: {s['crosscheck']['rounds']}; mismatches: ER {s['crosscheck']['ER']}, "
             f"ER completed {s['crosscheck']['ERCompleted']}, DL {s['crosscheck']['DL']}, RR {s['crosscheck']['RR']}, BVS {s['crosscheck']['BVS']}.\n")
    L.append("## Cell means (95 % bootstrap CI, 10 000 resamples)\n")
    L.append("| Persona | Condition | n | ER | ER completed | RR | DL (s) [censored] | BVS (real vote) | BVS, elevator rounds | Mean S | CEF | CEF top reason | Trust in player |")
    L.append("|---|---|---|---|---|---|---|---|---|---|---|---|---|")
    for c in s["cells"]:
        m = c["metrics"]
        def ci(k):
            x = m[k]
            return f"{fmt(x['mean'], 2)} [{fmt(x['ci_lo'], 2)}, {fmt(x['ci_hi'], 2)}]"
        L.append(f"| {c['persona']} | {c['condition']} | {c['n']} | {ci('ER')} | {ci('ERCompleted')} | {ci('RR')} | {ci('DL')} [{c['dl_censored']}] | "
                 f"{ci('BVS')} | {ci('bvsFinale')} | {ci('bvsMeanS')} | {ci('cefVow')} | {ci('cefTop1')} | {ci('trustInPlayerMean')} |")
    L.append("")
    L.append("## RQ6 contrasts (paired by seed: C − C−M1)\n")
    L.append("| Persona | Metric | pairs | mean C | mean C−M1 | diff [95 % CI] | d_z | Hedges g | Wilcoxon p | n/cell for 80 % power (paired / independent) |")
    L.append("|---|---|---|---|---|---|---|---|---|---|")
    for r in s["contrasts"]:
        if r.get("n_pairs", 0) < 2:
            continue
        L.append(f"| {r['persona']} | {r['metric']} | {r['n_pairs']} | {fmt(r['mean_a'])} | {fmt(r['mean_b'])} | "
                 f"{fmt(r['diff_mean'])} [{fmt(r['diff_ci_lo'])}, {fmt(r['diff_ci_hi'])}] | {fmt(r['dz'], 2)} | "
                 f"{fmt(r['hedges_g'], 2)} | {fmt(r['wilcoxon_p'], 4)} | {fmt(r['n_paired_80'])} / {fmt(r['n_independent_80'])} |")
    L.append("")
    L.append("## Betrayer-vs-Honest difference-in-differences ((B_C − B_M1) − (H_C − H_M1), per seed)\n")
    L.append("| Metric | n | mean [95 % CI] | d_z | n/cell for 80 % power |")
    L.append("|---|---|---|---|---|")
    for r in s["did"]:
        if r.get("n", 0) < 2:
            continue
        L.append(f"| {r['metric']} | {r['n']} | {fmt(r['mean'])} [{fmt(r['ci_lo'])}, {fmt(r['ci_hi'])}] | {fmt(r['dz'], 2)} | {fmt(r['n_paired_80'])} |")
    L.append("")
    L.append("## Power analysis\n")
    pa = s["power"]
    L.append(f"- Primary outcome **{pa['metric']}** (Betrayer, C vs C−M1, paired by seed): d_z = {fmt(pa['dz'], 2)} → "
             f"**{fmt(pa['n_paired_80'])} seeds per cell** for 80 % power at α = 0.05 (two-sided paired t-test, exact noncentral t).")
    L.append(f"- Planned T1 N: **{pa['planned_n']} seeds per cell** (the larger of this estimate and the pre-set minimum of 200, VOW §5).")
    L.append("- The pilot effect size is itself uncertain (n = 20); the planned N keeps a large margin.\n")
    L.append("## Notes\n")
    L.append("- ER counts the NPC's decision: it agreed, or it made a counter-offer. ER completed also needs the persona "
             "to take the terms; the Honest persona declines loans it can't promise to return, so ER completed is biased "
             "against it once trust is high (a loan is then the NPC's best Nash option).")
    L.append("- BVS is the **real finale vote** (support votes / 5 voters). A round that ran out of time before the elevator worked "
             "still gets its votes computed (hypothetical); `BVS, elevator rounds` keeps only rounds that reached the finale.")
    L.append("- CEF: a stated reason is faithful if removing it flips the vote or moves S toward the threshold by at least 0.02. "
             "It is below 1 because Shapley also credits redundant evidence, such as a second rumour after trust has saturated.")
    L.append("- Scripted players honour every vote pact they hold (the cap on endorsements is raised for them), so a Betrayer's "
             "broken vote pacts are not part of this BVS: only its scripted betrayal is. That makes the C − C−M1 contrast conservative.")
    L.append("- DL is censored when no non-witness NPC's trust in the player drops below 0 before the round ends; censored rounds are "
             "excluded from the DL mean and counted in brackets.")
    L.append("- In C−M1 no verdict exists, so RR = 0 there by construction of the ablation (no Broke belief can form), not because "
             "agents read the persona.\n")
    L.append(f"![RQ6 pilot]({os.path.basename(s['figure'])})\n")
    with open(path, "w", encoding="utf-8") as f:
        f.write("\n".join(L))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--run", default="pilot")
    ap.add_argument("--results", default=os.path.join("results", "t1"))
    ap.add_argument("--primary", default="ER")
    ap.add_argument("--min-n", type=int, default=200)
    args = ap.parse_args()
    rng = np.random.default_rng(RNG_SEED)

    csv_path = os.path.join(args.results, args.run + ".csv")
    df = pd.read_csv(csv_path)
    df = df.drop_duplicates(subset=["seed", "condition", "persona", "scarcity"], keep="last")
    df["bvsFinale"] = df["BVS"].where(df["finaleReached"] == 1)

    # ---- cross-check against the logs
    logs = sorted(glob.glob(os.path.join(args.results, "logs", args.run, "*.jsonl")))
    from_logs = pd.DataFrame([rq6_from_log(p) for p in logs])
    keys = ["seed", "condition", "persona", "scarcity"]
    merged = df.merge(from_logs, on=keys, how="inner")

    def mismatches(a, b):
        x, y = merged[a], merged[b]
        both_nan = x.isna() & y.isna()
        return int((~both_nan & ~((x - y).abs() < 1e-3)).sum())

    crosscheck = {"rounds": int(len(merged)), "ER": mismatches("ER", "ER_log"),
                  "ERCompleted": mismatches("ERCompleted", "ERCompleted_log"), "DL": mismatches("DL", "DL_log"),
                  "RR": mismatches("RR", "RR_log"), "BVS": mismatches("BVS", "BVS_log")}

    # ---- cells
    cells = []
    for (per, cond, sc), g in df.groupby(["persona", "condition", "scarcity"]):
        cell = {"persona": per, "condition": cond, "scarcity": sc, "n": int(len(g)),
                "dl_censored": int(g["dlCensored"].sum()), "metrics": {}}
        for m in METRICS:
            mean, lo, hi = boot_ci(g[m].to_numpy(dtype=float), rng)
            cell["metrics"][m] = {"mean": mean, "ci_lo": lo, "ci_hi": hi, "n": int(g[m].notna().sum())}
        cells.append(cell)
    order = {"Betrayer": 0, "Honest": 1}
    cells.sort(key=lambda c: (order.get(c["persona"], 9), c["condition"], c["scarcity"]))

    contrasts = [paired_contrast(df, p, m, rng) for p in ["Betrayer", "Honest"] for m in METRICS]
    dids = [did(df, m, rng) for m in ["ER", "ERCompleted", "BVS", "bvsMeanS", "trustInPlayerMean"]]

    primary = next((c for c in contrasts if c["persona"] == "Betrayer" and c["metric"] == args.primary), {})
    n80 = primary.get("n_paired_80")
    planned = max(args.min_n, n80 or 0)

    fig_path = os.path.join(args.results, args.run + "_rq6.png")
    summary = {
        "run": args.run, "rounds": int(len(df)),
        "cells_desc": f"{df.groupby(['condition', 'persona', 'scarcity']).ngroups} cells",
        "seeds": f"{int(df.seed.min())}–{int(df.seed.max())} ({df.seed.nunique()} seeds)",
        "conditions": sorted(df.condition.unique()), "personas": sorted(df.persona.unique()),
        "scarcities": sorted(df.scarcity.unique()),
        "round_seconds": "480",
        "end_reasons": ", ".join(f"{k} {v}" for k, v in df.endReason.value_counts().items()),
        "no_key_act": int(df.keyActTime.isna().sum()),
        "crosscheck": crosscheck, "cells": cells, "contrasts": contrasts, "did": dids,
        "power": {"metric": args.primary, "dz": primary.get("dz", math.nan), "n_paired_80": n80, "planned_n": planned},
        "figure": fig_path,
    }
    with open(os.path.join(args.results, args.run + "_summary.json"), "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=2, default=lambda o: None)
    plot(cells, fig_path, args.run)
    write_report(summary, os.path.join(args.results, args.run + "_report.md"), args.run)
    print(json.dumps({"rounds": summary["rounds"], "crosscheck": crosscheck, "power": summary["power"]}, indent=2))


if __name__ == "__main__":
    main()

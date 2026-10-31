"""booktabs LaTeX tables (results/tables). Numbers come straight from the analysis JSON; nothing is typed by hand. Needs \\usepackage{booktabs}."""
from __future__ import annotations

import math
import os

NICE = {"C_M1": "C$-$M1", "C_M2": "C$-$M2", "C_M3": "C$-$M3"}


def num(v, nd=3):
    if v is None or (isinstance(v, float) and math.isnan(v)):
        return "--"
    return f"{v:.{nd}f}" if isinstance(v, float) else str(v)


def pval(p):
    if p is None or (isinstance(p, float) and math.isnan(p)):
        return "--"
    return "$<$.001" if p < 0.001 else f"{p:.3f}".lstrip("0")


def name(c):
    return NICE.get(c, c)


def ci(m, nd=2):
    if not m or m["mean"] is None or (isinstance(m["mean"], float) and math.isnan(m["mean"])):
        return "--"
    return f"{m['mean']:.{nd}f} [{m['lo']:.{nd}f}, {m['hi']:.{nd}f}]"


def write(out, filename, caption, label, columns, rows, align=None):
    os.makedirs(out, exist_ok=True)
    align = align or "l" * len(columns)
    body = [" & ".join(str(c) for c in r) + r" \\" for r in rows]
    text = "\n".join([r"\begin{table}[t]", r"\centering\small", rf"\caption{{{caption}}}", rf"\label{{{label}}}", rf"\begin{{tabular}}{{{align}}}", r"\toprule",
                      " & ".join(columns) + r" \\", r"\midrule", *body, r"\bottomrule", r"\end{tabular}", r"\end{table}", ""])
    with open(os.path.join(out, filename), "w", encoding="utf-8") as f:
        f.write(text)


def t1_tables(a, out):
    order = {"Betrayer": 0, "Honest": 1, "Manipulator": 2, "FreeRider": 3, "Detective": 4}
    conds = {"A": 0, "B": 1, "C": 2, "C_M1": 3, "C_M2": 4}
    cells = sorted(a["cells"], key=lambda c: (order[c["persona"]], c["scarcity"] != "High", conds[c["condition"]]))
    write(out, "t1_cells.tex", f"T1 cell means with 95\\% bootstrap CIs ({a['n_per_cell']} seeds per cell).", "tab:t1cells",
          ["Persona", "Scarcity", "Cond.", "ER", "BVS", "RR", "PSA", "ELR", "Task"],
          [[c["persona"], c["scarcity"], name(c["condition"]), ci(c["ER"]), ci(c["BVS"]), ci(c["RR"]), ci(c["PSA"]), ci(c["ELR"]), ci(c["elevatorOperational"])] for c in cells], "lllllllll")

    rows = []
    for c in a["hypotheses"]["primary"]:
        rows.append(["H6 (primary)", c["persona"], c["scarcity"], c["metric"], f"{name(c['a'])} vs {name(c['b'])}", c["n"], num(c.get("mean_a")), num(c.get("mean_b")),
                     f"{num(c.get('diff'))} [{num(c.get('lo'))}, {num(c.get('hi'))}]", num(c.get("dz"), 2), pval(c.get("p")), "--"])
    for c in a["hypotheses"]["secondary"]:
        rows.append([c["hypothesis"].replace("_", r"\_"), c["persona"], c["scarcity"], c["metric"], f"{name(c['a'])} vs {name(c['b'])}", c["n"], num(c.get("mean_a")), num(c.get("mean_b")),
                     f"{num(c.get('diff'))} [{num(c.get('lo'))}, {num(c.get('hi'))}]", num(c.get("dz"), 2), pval(c.get("p")), pval(c.get("p_holm"))])
    write(out, "t1_contrasts.tex", "T1 registered contrasts, paired by seed, significant or not. Wilcoxon $p$; Holm across the secondary family.", "tab:t1contrasts",
          ["Hyp.", "Persona", "Scarcity", "Metric", "Contrast", "$n$", "Mean a", "Mean b", "Diff. [95\\% CI]", "$d_z$", "$p$", "$p_{\\mathrm{Holm}}$"], rows, "lllllrrrlrrr")

    if a.get("models"):
        rows = []
        for m in a["models"]["lmm"]:
            for t in m.get("terms", []):
                if t["term"] == "Intercept":
                    continue
                rows.append(["LMM", m["persona"], m["outcome"], t["term"].replace("_", r"\_"), num(t["coef"]), num(t["se"]), f"[{num(t['lo'])}, {num(t['hi'])}]", pval(t["p"])])
        for m in a["models"]["glmm"]:
            for t in m.get("terms", []):
                if t["term"] == "Intercept":
                    continue
                rows.append(["GLMM", m["persona"], m["outcome"], t["term"].replace("_", r"\_"), num(t["coef"]), num(t["se"]), f"[{num(t['lo'])}, {num(t['hi'])}]", pval(t["p"])])
        for m in a["models"]["lmm"] + a["models"]["glmm"]:
            if m.get("note"):
                rows.append(["--", m["persona"], m["outcome"], "not fitted (constant outcome)", "--", "--", "--", "--"])
        write(out, "t1_models.tex", "T1 mixed models: outcome $\\sim$ condition $\\times$ scarcity + (1 $|$ seed), reference C and Low.", "tab:t1models",
              ["Model", "Persona", "Outcome", "Term", "Coef.", "SE", "95\\% CI", "$p$"], rows, "llllrrlr")

    rows = []
    for m in a["mediation"]["er_paths"]:
        if not m:
            continue
        for k, label in (("witness", "Saw it"), ("gossip", "Heard it"), ("uninformed", "Neither")):
            p = m["paths"][k]
            rows.append([m["scarcity"], label, f"{p['share']:.2f}", num(p["rate"], 2), f"{p['contribution']:+.3f} [{p['lo']:+.3f}, {p['hi']:+.3f}]", num(p["of_total"], 2)])
    write(out, "t1_mediation.tex", "Where the Betrayer's ER drop (C vs C$-$M1) comes from: share of later requests by what the NPC knew, agreement rate, contribution to the drop.", "tab:mediation",
          ["Scarcity", "NPC", "Share", "Agreed", "Contribution [95\\% CI]", "Of total"], rows, "llrrlr")

    rows = [[t["scarcity"], t["outcome"], t["n"], num(t["a"], 1), num(t["b"], 4), num(t["indirect"]), f"[{num(t['indirect_lo'])}, {num(t['indirect_hi'])}]", num(t["direct"]), num(t["total"]), num(t["proportion"], 2)]
            for t in a["mediation"]["trust"] if t]
    write(out, "t1_trust_mediation.tex", "Baron--Kenny-style mediation through NPC trust in the player, within seed, bootstrap CIs. Descriptive.", "tab:trustmediation",
          ["Scarcity", "Outcome", "$n$", "$a$", "$b$", "Indirect", "95\\% CI", "Direct", "Total", "Proportion"], rows, "llrrrrlrrr")

    if a.get("exploratory_no_endorse"):
        rows = [[c["persona"], c["metric"], c["n"], num(c.get("mean_a")), num(c.get("mean_b")), f"{num(c.get('diff'))} [{num(c.get('lo'))}, {num(c.get('hi'))}]", pval(c.get("p"))] for c in a["exploratory_no_endorse"]]
        write(out, "t1_exploratory.tex", "Exploratory, not registered as confirmatory: the scripted player honours no vote pact. C vs C$-$M1.", "tab:exploratory",
              ["Persona", "Metric", "$n$", "C", "C$-$M1", "Diff. [95\\% CI]", "$p$"], rows, "llrrrlr")

    if a.get("sensitivity"):
        rows = [[s["run"].replace("sens_", "").replace("_", r"\_"), s["persona"], s["metric"], s["n"], num(s.get("mean_a")), num(s.get("mean_b")), f"{num(s.get('diff'))} [{num(s.get('lo'))}, {num(s.get('hi'))}]", pval(s.get("p"))]
                for s in a["sensitivity"]]
        write(out, "t1_sensitivity.tex", "Sensitivity: the C vs C$-$M1 contrast under each weight at $\\pm$25\\% and each verifiable-promise bonus. Reported separately, not confirmatory.", "tab:sensitivity",
              ["Run", "Persona", "Metric", "$n$", "C", "C$-$M1", "Diff. [95\\% CI]", "$p$"], rows, "lllrrrlr")


def t2_tables(a, out):
    order = ["A", "B", "C", "C_M1", "C_M2", "C_M3"]
    means = sorted(a["means"], key=lambda r: order.index(r["condition"]))
    write(out, "t2_metrics.tex", f"T2 by condition ({a['scenarios']} scenarios), mean with 95\\% bootstrap CI.", "tab:t2metrics",
          ["Cond.", "Rounds", "PSA", "FAR", "ELR", "MSR", "Task", "CEF (VOW)", "CEF (LLM)"],
          [[name(r["condition"]), r["rounds"], ci(r.get("PSA")), ci(r.get("FAR")), ci(r.get("ELR")), ci(r.get("MSR")), ci(r.get("elevatorOperational")), ci(r.get("cefVow")), ci(r.get("cefLlm"))] for r in means], "lrlllllll")
    write(out, "t2_contrasts.tex", "T2 against C: paired Wilcoxon, Holm within each metric, rank-biserial $r$. Significant or not.", "tab:t2contrasts",
          ["Metric", "Contrast", "$n$", "C", "Other", "Diff. [95\\% CI]", "$r$", "$p$", "$p_{\\mathrm{Holm}}$"],
          [[c["metric"], f"C vs {name(c['b'])}", c["n"], num(c.get("mean_a")), num(c.get("mean_b")), f"{num(c.get('diff'))} [{num(c.get('lo'))}, {num(c.get('hi'))}]", num(c.get("rrb"), 2), pval(c.get("p")), pval(c.get("p_holm"))] for c in a["contrasts"]], "llrrrlrrr")
    write(out, "t2_cost.tex", "T2 cost by condition.", "tab:t2cost",
          ["Cond.", "Rounds", "Calls/round", "Tokens/decision", "p50 ms", "p95 ms", "Fallback", "Failed", "Cost (USD)"],
          [[name(c["condition"]), c["rounds"], num(c["calls_per_round"], 1), num(c["tokens_per_decision"], 0), num(c["p50_ms"], 0), num(c["p95_ms"], 0), num(c["fallback_rate"]), num(c["failed_rate"]), num(c["cost_usd"], 4)] for c in a["cost"]], "lrrrrrrrr")
    if a["failures"]:
        write(out, "t2_failures.tex", "Tool requests by outcome (MAST-style taxonomy), by condition.", "tab:t2failures", ["Cond.", "Kind", "Count"],
              [[name(f["condition"]), f["failure"], f["n"]] for f in a["failures"]], "llr")
    if a["coverage"]:
        rows = []
        for c in a["coverage"]:
            det, comp = c.get("promiseDetection") or {}, c.get("compilation") or {}
            rows.append([str(c.get("model")).replace("_", r"\_"), c.get("n"), num(det.get("precision")), num(det.get("recall")), num(comp.get("precision")), num(comp.get("recall")), num(c.get("coverage")), c.get("userVerifiedLabels")])
        write(out, "extraction.tex", "Promise extraction on the labelled utterance set: detection, compilation and coverage. Labels verified by the author in the last column.", "tab:extraction",
              ["Model", "$n$", "Det. P", "Det. R", "Comp. P", "Comp. R", "Coverage", "Verified"], rows, "lrrrrrrr")

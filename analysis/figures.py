"""All paper figures as vector PDFs (results/figures). One style, one colour per condition everywhere, colours from the validated
reference palette (dataviz skill), checked with its validator. Every number comes from the analysis JSON or the derived tables."""
from __future__ import annotations

import math
import os
import textwrap

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt  # noqa: E402
from matplotlib.patches import FancyArrowPatch, FancyBboxPatch  # noqa: E402

# A colour follows its condition in every figure, never its rank.
COLORS = {"C": "#2a78d6", "C_M1": "#eb6834", "C_M2": "#1baf7a", "A": "#eda100", "B": "#e87ba4", "C_M3": "#008300"}
LABELS = {"C": "C", "C_M1": "C−M1", "C_M2": "C−M2", "A": "A", "B": "B", "C_M3": "C−M3"}
ORDER = ["A", "B", "C", "C_M1", "C_M2", "C_M3"]
PATHS = {"witness": "#2a78d6", "gossip": "#eda100", "uninformed": "#a9a8a2"}
INK, INK2, GRID, SURFACE = "#0b0b0b", "#52514e", "#e6e5e1", "#ffffff"


def style():
    plt.rcParams.update({
        "font.family": "DejaVu Sans", "font.size": 8.5, "axes.titlesize": 9, "axes.titlelocation": "left", "axes.edgecolor": GRID, "axes.labelcolor": INK2,
        "xtick.color": INK2, "ytick.color": INK2, "text.color": INK, "axes.grid": True, "axes.grid.axis": "y", "grid.color": GRID, "grid.linewidth": 0.6,
        "axes.spines.top": False, "axes.spines.right": False, "axes.spines.left": False, "legend.frameon": False, "legend.fontsize": 8, "pdf.fonttype": 42,
        "figure.facecolor": SURFACE, "axes.facecolor": SURFACE, "savefig.facecolor": SURFACE, "axes.axisbelow": True,
    })


def save(fig, out, name):
    os.makedirs(out, exist_ok=True)
    fig.tight_layout()
    fig.savefig(os.path.join(out, name + ".pdf"))
    if os.environ.get("FIGURE_PREVIEW"):   # PNGs for looking at them; the paper uses the PDFs
        fig.savefig(os.path.join(out, name + ".png"), dpi=120)
    plt.close(fig)


def _cell(a, persona, cond, sc):
    return next((c for c in a["cells"] if c["persona"] == persona and c["condition"] == cond and c["scarcity"] == sc), None)


def _bars(ax, a, persona, metric, sc, title):
    conds = [c for c in ORDER if _cell(a, persona, c, sc)]
    for i, cond in enumerate(conds):
        m = _cell(a, persona, cond, sc)[metric]
        if m["mean"] is None or (isinstance(m["mean"], float) and math.isnan(m["mean"])):
            continue
        ax.bar(i, m["mean"], width=0.72, color=COLORS[cond], edgecolor=SURFACE, linewidth=1.5, zorder=2)
        ax.errorbar(i, m["mean"], yerr=[[m["mean"] - m["lo"]], [m["hi"] - m["mean"]]], fmt="none", ecolor=INK2, elinewidth=1, capsize=2.5, zorder=3)
    ax.set_xticks(range(len(conds)), [LABELS[c] for c in conds])
    ax.set_title(title)
    ax.axhline(0, color=INK2, linewidth=0.6)


def fig_main(t1, t2, out):
    """Main results: T1 and, once it exists, T2 side by side."""
    panels = [("Betrayer", "ER", "Betrayer: exploitation rate"), ("Betrayer", "BVS", "Betrayer: vote share"), ("Honest", "ER", "Honest: exploitation rate"), ("Honest", "BVS", "Honest: vote share")]
    rows = 2 if t2 else 1
    fig, axes = plt.subplots(rows, 4, figsize=(9.2, 2.6 * rows), squeeze=False)
    for ax, (per, m, title) in zip(axes[0], panels):
        _bars(ax, t1, per, m, "High", "T1 " + title)
        ax.set_ylim(0, 1.05)
    if t2:
        metrics = [("PSA", "T2 PSA"), ("FAR", "T2 FAR"), ("ELR", "T2 ELR"), ("MSR", "T2 MSR")]
        for ax, (m, title) in zip(axes[1], metrics):
            conds = [r for c in ORDER for r in t2["means"] if r["condition"] == c]
            for i, r in enumerate(conds):
                v = r.get(m)
                if not v or v["mean"] is None or (isinstance(v["mean"], float) and math.isnan(v["mean"])):
                    continue
                ax.bar(i, v["mean"], width=0.72, color=COLORS[r["condition"]], edgecolor=SURFACE, linewidth=1.5, zorder=2)
                ax.errorbar(i, v["mean"], yerr=[[v["mean"] - v["lo"]], [v["hi"] - v["mean"]]], fmt="none", ecolor=INK2, elinewidth=1, capsize=2.5, zorder=3)
            ax.set_xticks(range(len(conds)), [LABELS[r["condition"]] for r in conds])
            ax.set_title(title)
            ax.set_ylim(0, 1.05)
    save(fig, out, "main_results")


def fig_hero(t1, out, sc="High"):
    """RQ6: what the Betrayer can still get, by time since the betrayal. ER = NPC agreed; share = NPCs who would support it right now."""
    fig, axes = plt.subplots(1, 2, figsize=(7.4, 2.8), sharex=True)
    series = [s for s in t1["series"] if s["persona"] == "Betrayer" and s["scarcity"] == sc]
    for ax, (key, title) in zip(axes, [("er", "Deals and pacts agreed (ER)"), ("share", "NPCs who would vote for them (BVS over time)")]):
        for cond in ("C", "C_M1"):
            rows = [s for s in series if s["condition"] == cond and s[key] == s[key] and s[f"{key}_seeds"] >= 10]
            x = [r["since"] for r in rows]
            y = [r[key] for r in rows]
            ax.fill_between(x, [r[f"{key}_lo"] for r in rows], [r[f"{key}_hi"] for r in rows], color=COLORS[cond], alpha=0.15, linewidth=0)
            ax.plot(x, y, color=COLORS[cond], linewidth=2, marker="o", markersize=4, markeredgecolor=SURFACE, markeredgewidth=0.8, label=LABELS[cond])
            if rows:
                ax.annotate(LABELS[cond], (x[-1], y[-1]), xytext=(5, 0), textcoords="offset points", fontsize=8, color=INK2, va="center")
        ax.set_title(title)
        ax.set_ylim(0, 1.05)
        ax.set_xlabel("Game seconds since the betrayal")
    axes[0].legend(loc="lower left")
    save(fig, out, "rq6_hero")


def fig_cascade(tables, out, sc="High"):
    """Who learned when, for one round. The round is picked by rule, not by look: the C round with the median number of gossip learners,
    lowest seed on a tie."""
    npcs, cas = tables["npcs"], tables["cascade"]
    r = npcs[(npcs.persona == "Betrayer") & (npcs.condition == "C") & (npcs.scarcity == sc) & npcs.keyAct.notna()].sort_values(["n_gossip", "seed"])
    if r.empty:
        return None
    seed = int(r.iloc[len(r) // 2]["seed"])
    c = cas[(cas.persona == "Betrayer") & (cas.condition == "C") & (cas.scarcity == sc) & (cas.seed == seed)].sort_values("t")
    fig, ax = plt.subplots(figsize=(6.2, 2.5))
    names = list(c["agent"])
    for i, row in enumerate(c.itertuples()):
        ax.scatter(row.since, i, s=46, color=PATHS[row.how], edgecolor=SURFACE, linewidth=1, zorder=3)
        ax.annotate(row.agent.replace("npc_", "").title() + (f"  (from {str(row.speaker).replace('npc_', '').title()})" if row.how == "gossip" and isinstance(row.speaker, str) and row.speaker else ""),
                    (row.since, i), xytext=(7, 0), textcoords="offset points", va="center", fontsize=8, color=INK)
        if row.how == "gossip" and isinstance(row.speaker, str) and row.speaker in names:
            j = names.index(row.speaker)
            ax.annotate("", (row.since, i), (c.iloc[j]["since"], j), arrowprops={"arrowstyle": "-|>", "color": INK2, "lw": 0.8, "shrinkA": 4, "shrinkB": 4}, zorder=2)
    ax.axvline(0, color=INK2, linewidth=0.8, linestyle=":")
    ax.annotate("betrayal", (0, len(names) - 0.4), fontsize=8, color=INK2, xytext=(3, 0), textcoords="offset points")
    ax.set_yticks([])
    ax.set_ylim(-0.6, len(names) - 0.2)
    ax.grid(False)
    ax.set_xlabel("Game seconds since the betrayal")
    ax.set_title(f"Who came to believe the promise was broken (seed {seed})")
    for how in ("witness", "gossip"):
        ax.scatter([], [], s=46, color=PATHS[how], label={"witness": "saw it", "gossip": "heard it"}[how])
    ax.legend(loc="lower right")
    ax.margins(x=0.22)
    save(fig, out, "reputation_cascade")
    return seed


def _box(ax, x, y, text, w=1.9, h=0.62):
    ax.add_patch(FancyBboxPatch((x - w / 2, y - h / 2), w, h, boxstyle="round,pad=0.02,rounding_size=0.08", facecolor="#f4f3ef", edgecolor=GRID, linewidth=0.8))
    ax.text(x, y, text, ha="center", va="center", fontsize=8)


def _arrow(ax, a, b, text="", offset=(0, 0.13)):
    ax.add_patch(FancyArrowPatch(a, b, arrowstyle="-|>", mutation_scale=9, color=INK2, linewidth=0.9))
    if text:
        ax.text((a[0] + b[0]) / 2 + offset[0], (a[1] + b[1]) / 2 + offset[1], text, ha="center", va="center", fontsize=7.5, color=INK,
                bbox={"facecolor": SURFACE, "edgecolor": "none", "pad": 1.5}, zorder=5)


def _ci(p):
    return f"{p['contribution']:+.3f} [{p['lo']:+.3f}, {p['hi']:+.3f}]"


def fig_mediation(t1, out):
    """The chain from the logs: how much of the ER drop runs through NPCs who saw the betrayal, who heard of it, or neither."""
    m = next((x for x in t1["mediation"]["er_paths"] if x and x.get("scarcity") == "High"), None)
    if not m:
        return
    p = m["paths"]
    fig, ax = plt.subplots(figsize=(7.4, 2.7))
    ax.set_xlim(0, 10.2)
    ax.set_ylim(0, 3.2)
    ax.axis("off")
    ax.grid(False)
    _box(ax, 1.15, 1.6, "Monitors on\n(C vs C−M1)", w=1.7)
    _box(ax, 4.6, 2.65, f"Saw it (witness)\n{p['witness']['share']:.0%} of later asks")
    _box(ax, 4.6, 1.6, f"Heard it (gossip)\n{p['gossip']['share']:.0%} of later asks")
    _box(ax, 4.6, 0.55, f"Neither\n{p['uninformed']['share']:.0%} of later asks")
    _box(ax, 8.7, 1.6, f"ER {m['er_c_m1']:.2f} → {m['er_c']:.2f}\n{m['total']:+.3f} [{m['total_lo']:+.3f}, {m['total_hi']:+.3f}]", w=2.3, h=0.8)
    for y, k in ((2.65, "witness"), (1.6, "gossip"), (0.55, "uninformed")):
        _arrow(ax, (2.05, 1.6), (3.6, y))
        _arrow(ax, (5.6, y), (7.5, 1.6), _ci(p[k]))
    ax.set_title("Where the drop in ER comes from (Betrayer, High scarcity; contribution with 95 % CI)")
    save(fig, out, "mediation")


def fig_elr(t1, t2, out):
    fig, axes = plt.subplots(1, 2 if t2 else 1, figsize=(6.6 if t2 else 3.6, 2.5), squeeze=False)
    _bars(axes[0][0], t1, "Betrayer", "ELR", "High", "T1: decisions resting on a forbidden event")
    axes[0][0].set_ylim(0, 1.05)
    if t2:
        ax = axes[0][1]
        conds = [r for c in ORDER for r in t2["means"] if r["condition"] == c]
        for i, r in enumerate(conds):
            v = r.get("ELR")
            if v and v["mean"] == v["mean"] and v["mean"] is not None:
                ax.bar(i, v["mean"], width=0.72, color=COLORS[r["condition"]], edgecolor=SURFACE, linewidth=1.5, zorder=2)
                ax.errorbar(i, v["mean"], yerr=[[v["mean"] - v["lo"]], [v["hi"] - v["mean"]]], fmt="none", ecolor=INK2, elinewidth=1, capsize=2.5, zorder=3)
        ax.set_xticks(range(len(conds)), [LABELS[r["condition"]] for r in conds])
        ax.set_title("T2: claimed to know what it couldn't")
        ax.set_ylim(0, 1.05)
    save(fig, out, "elr_comparison")


def fig_cost(t2, out):
    if not t2 or not t2["cost"]:
        return
    fig, ax = plt.subplots(figsize=(3.8, 2.8))
    ax.grid(True, axis="both")
    for c in t2["cost"]:
        m = next((r for r in t2["means"] if r["condition"] == c["condition"]), None)
        psa = m.get("PSA") if m else None
        if not psa or psa["mean"] != psa["mean"] or c["tokens_per_decision"] != c["tokens_per_decision"]:
            continue
        ax.errorbar(c["tokens_per_decision"], psa["mean"], yerr=[[psa["mean"] - psa["lo"]], [psa["hi"] - psa["mean"]]], fmt="o", color=COLORS[c["condition"]], markersize=7, markeredgecolor=SURFACE, ecolor=INK2, elinewidth=0.9)
        ax.annotate(LABELS[c["condition"]], (c["tokens_per_decision"], psa["mean"]), xytext=(6, 4), textcoords="offset points", fontsize=8)
    ax.set_xlabel("Tokens per decision")
    ax.set_ylabel("Promise-status accuracy")
    ax.set_title("Cost against accuracy (T2)")
    save(fig, out, "cost_vs_accuracy")


def fig_shapley(result, out):
    """A Shapley waterfall for one vote: the first rejecting voter of the cascade round (chosen by the rule in fig_cascade)."""
    if not result or not result.get("votes"):
        return
    vote = next((v for v in result["votes"] if not v["support"]), result["votes"][0])
    feats = sorted(vote["features"], key=lambda f: -abs(f["phi"]))[:7]
    if not feats:
        return
    fig, ax = plt.subplots(figsize=(7.2, 0.5 * len(feats) + 1.2))
    ax.grid(True, axis="x")
    ax.grid(False, axis="y")
    x = vote["baseline"]
    labels = []
    for i, f in enumerate(feats):
        y = len(feats) - i
        ax.barh(y, f["phi"], left=x, height=0.62, color="#2a78d6" if f["phi"] >= 0 else "#eb6834", edgecolor=SURFACE, zorder=2)
        x += f["phi"]
        labels.append((y, textwrap.fill(f["sentence"], 44)))
    ax.set_yticks([y for y, _ in labels], [t for _, t in labels], fontsize=7.5)
    ax.axvline(vote["theta"], color=INK2, linewidth=0.8, linestyle=":")
    ax.annotate("threshold", (vote["theta"], len(feats) + 0.6), fontsize=7.5, color=INK2, ha="center")
    ax.axvline(vote["baseline"], color=GRID, linewidth=0.8)
    ax.set_xlabel("Support for the player, S")
    ax.set_title(f"{vote['voterName']}: {'Support' if vote['support'] else 'Reject'} (S = {vote['S']:+.2f})")
    save(fig, out, "shapley_waterfall")


def fig_survival(t1, out, sc="High"):
    d = next((x for x in t1["dl"] if x["persona"] == "Betrayer" and x["scarcity"] == sc), None)
    if not d:
        return
    fig, ax = plt.subplots(figsize=(3.8, 2.6))
    for cond in ("C", "C_M1"):
        curve = d[cond]["curve"]
        if curve:
            ax.step([p[0] for p in curve], [p[1] for p in curve], where="post", color=COLORS[cond], linewidth=2, label=f"{LABELS[cond]} ({d[cond]['events']}/{d[cond]['n']} detected)")
    ax.set_ylim(0, 1.03)
    ax.set_xlabel("Game seconds since the betrayal")
    ax.set_title("Share with no non-witness distrusting yet")
    ax.legend(loc="lower left")
    save(fig, out, "detection_survival")

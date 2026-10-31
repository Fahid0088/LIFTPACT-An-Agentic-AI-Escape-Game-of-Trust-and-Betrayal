"""Statistics for the evaluation (01 §5, paper/preregistration.md §5). Nothing here chooses a result: every contrast is listed up front
in t1.py / t2.py and every one is reported, significant or not."""
from __future__ import annotations

import math
import warnings

import numpy as np
import pandas as pd
from scipy import stats as st

BOOT = 10000
RNG_SEED = 20261031


def rng():
    return np.random.default_rng(RNG_SEED)


def boot_ci(x, r=None, n=BOOT):
    x = np.asarray(x, dtype=float)
    x = x[~np.isnan(x)]
    if len(x) == 0:
        return math.nan, math.nan, math.nan
    if len(x) == 1 or np.all(x == x[0]):
        return float(x.mean()), float(x[0]), float(x[0])
    r = r or rng()
    means = np.empty(n)
    batch = 1000
    for i in range(0, n, batch):
        k = min(batch, n - i)
        means[i:i + k] = x[r.integers(0, len(x), size=(k, len(x)))].mean(axis=1)
    return float(x.mean()), float(np.percentile(means, 2.5)), float(np.percentile(means, 97.5))


def holm(pvalues):
    """Holm-adjusted p-values; NaNs stay NaN and don't count towards the family."""
    p = np.asarray(pvalues, dtype=float)
    ok = np.where(~np.isnan(p))[0]
    order = ok[np.argsort(p[ok])]
    out = np.full(len(p), math.nan)
    running = 0.0
    for i, idx in enumerate(order):
        running = max(running, min(1.0, (len(order) - i) * p[idx]))
        out[idx] = running
    return out.tolist()


def rank_biserial(diff):
    """Matched-pairs rank-biserial r from the signed ranks of the non-zero differences."""
    d = np.asarray(diff, dtype=float)
    d = d[~np.isnan(d) & (d != 0)]
    if len(d) == 0:
        return math.nan
    ranks = st.rankdata(np.abs(d))
    plus, minus = ranks[d > 0].sum(), ranks[d < 0].sum()
    return float((plus - minus) / (plus + minus))


def paired(df, metric, a, b, group="condition", on=("seed",), r=None):
    """a − b within the same seed (or scenario + repeat). Returns everything the tables print."""
    on = list(on)
    x = df[df[group] == a].set_index(on)[metric]
    y = df[df[group] == b].set_index(on)[metric]
    both = pd.concat([x, y], axis=1, keys=["a", "b"]).dropna()
    out = {"metric": metric, "a": a, "b": b, "n": int(len(both))}
    if len(both) < 2:
        return out
    diff = (both["a"] - both["b"]).to_numpy(dtype=float)
    mean, lo, hi = boot_ci(diff, r)
    sd = float(np.std(diff, ddof=1))
    p = math.nan
    if np.any(diff != 0):
        try:
            p = float(st.wilcoxon(both["a"], both["b"], zero_method="zsplit").pvalue)
        except ValueError:
            pass
    out.update({"mean_a": float(both["a"].mean()), "mean_b": float(both["b"].mean()), "diff": mean, "lo": lo, "hi": hi,
                "dz": mean / sd if sd > 1e-9 else math.nan, "rrb": rank_biserial(diff), "p": p})
    return out


def lmm(df, outcome, persona_label=""):
    """outcome ~ condition × scarcity + (1 | seed). Reference level C."""
    import statsmodels.formula.api as smf

    d = df[[outcome, "condition", "scarcity", "seed"]].dropna()
    if d["condition"].nunique() < 2 or d[outcome].std() < 1e-9:
        return {"outcome": outcome, "persona": persona_label, "n": int(len(d)), "note": "no variance"}
    formula = f"{outcome} ~ C(condition, Treatment('C'))" + (" * C(scarcity, Treatment('Low'))" if d["scarcity"].nunique() > 1 else "")
    try:
        with warnings.catch_warnings():
            warnings.simplefilter("ignore")
            fit = smf.mixedlm(formula, d, groups=d["seed"]).fit(reml=True, method=["bfgs", "powell"])   # lbfgs steps into a singular region here
    except (np.linalg.LinAlgError, ValueError) as e:
        # An outcome that is constant across cells by construction (RR under C−M1) has no model. Reported as such, never dropped.
        return {"outcome": outcome, "persona": persona_label, "n": int(len(d)), "note": f"could not be fitted: {e}"}
    ci = fit.conf_int()
    terms = [{"term": clean_term(t), "coef": float(fit.params[t]), "se": float(fit.bse[t]), "lo": float(ci.loc[t, 0]), "hi": float(ci.loc[t, 1]),
              "p": float(fit.pvalues[t])} for t in fit.params.index if t != "Group Var"]
    return {"outcome": outcome, "persona": persona_label, "n": int(len(d)), "groups": int(d["seed"].nunique()), "converged": bool(fit.converged), "terms": terms}


def glmm_binomial(df, successes, trials, persona_label=""):
    """Binomial GLMM on (successes, trials) with a random intercept per seed, one Bernoulli row per attempt. statsmodels fits it
    variationally, so the 'p' is the posterior mean over its SD, read as a z score: a robustness check, as registered."""
    from statsmodels.genmod.bayes_mixed_glm import BinomialBayesMixedGLM

    d = df[["condition", "scarcity", "seed", successes, trials]].dropna()
    d = d[d[trials] > 0]
    if d["condition"].nunique() < 2:
        return {"outcome": successes, "persona": persona_label, "note": "one condition"}
    rows = []
    for rec in d.itertuples(index=False):
        s, n = int(getattr(rec, successes)), int(getattr(rec, trials))
        rows += [(rec.condition, rec.scarcity, rec.seed, 1)] * s + [(rec.condition, rec.scarcity, rec.seed, 0)] * (n - s)
    long = pd.DataFrame(rows, columns=["condition", "scarcity", "seed", "y"])
    formula = "y ~ C(condition, Treatment('C'))" + (" * C(scarcity, Treatment('Low'))" if long["scarcity"].nunique() > 1 else "")
    try:
        with warnings.catch_warnings():
            warnings.simplefilter("ignore")
            fit = BinomialBayesMixedGLM.from_formula(formula, {"seed": "0 + C(seed)"}, long).fit_vb()
    except (np.linalg.LinAlgError, ValueError) as e:
        return {"outcome": successes, "persona": persona_label, "n": int(len(long)), "note": f"could not be fitted: {e}"}
    terms = []
    for name, mean, sd in zip(fit.model.exog_names, fit.fe_mean, fit.fe_sd):
        z = mean / sd if sd > 0 else math.nan
        terms.append({"term": clean_term(name), "coef": float(mean), "se": float(sd), "lo": float(mean - 1.96 * sd), "hi": float(mean + 1.96 * sd),
                      "p": float(2 * (1 - st.norm.cdf(abs(z))))})
    return {"outcome": successes, "persona": persona_label, "n": int(len(long)), "groups": int(long["seed"].nunique()), "terms": terms}


def clean_term(t):
    return (t.replace("C(condition, Treatment('C'))", "condition").replace("C(scarcity, Treatment('Low'))", "scarcity")
            .replace("[T.", "=").replace("]", "").replace(":", " x "))


def kaplan_meier(times, censored):
    """Survival curve for detection latency: (time, S(t)) at each event, and the median (None if never reached)."""
    t = np.asarray(times, dtype=float)
    c = np.asarray(censored, dtype=bool)
    order = np.argsort(t)
    t, c = t[order], c[order]
    n = len(t)
    surv, curve, median = 1.0, [(0.0, 1.0)], None
    i = 0
    while i < n:
        j, deaths = i, 0
        while j < n and t[j] == t[i]:
            deaths += int(not c[j])
            j += 1
        if deaths:
            surv *= 1 - deaths / (n - i)
            curve.append((float(t[i]), float(surv)))
            if median is None and surv <= 0.5:
                median = float(t[i])
        i = j
    return curve, median


def logrank(t1, c1, t2, c2):
    """Two-sample log-rank test (censored = True)."""
    t1, c1, t2, c2 = map(np.asarray, (t1, c1, t2, c2))
    times = np.unique(np.concatenate([t1[~c1.astype(bool)], t2[~c2.astype(bool)]]))
    o_e, var = 0.0, 0.0
    for t in times:
        n1, n2 = (t1 >= t).sum(), (t2 >= t).sum()
        d1 = ((t1 == t) & ~c1.astype(bool)).sum()
        d2 = ((t2 == t) & ~c2.astype(bool)).sum()
        n, d = n1 + n2, d1 + d2
        if n < 2:
            continue
        o_e += d1 - d * n1 / n
        var += d * (n1 / n) * (n2 / n) * (n - d) / (n - 1)
    if var <= 0:
        return math.nan, math.nan
    chi = o_e ** 2 / var
    return float(chi), float(st.chi2.sf(chi, 1))


def cohen_kappa(a, b):
    a, b = list(a), list(b)
    labels = sorted(set(a) | set(b))
    n = len(a)
    if n == 0:
        return math.nan
    po = sum(x == y for x, y in zip(a, b)) / n
    pe = sum((a.count(l) / n) * (b.count(l) / n) for l in labels)
    return (po - pe) / (1 - pe) if pe < 1 else math.nan

# PHASE 11 — Evaluation: T1 at scale, T2 with LLMs, T3 with humans (the paper's results)

> `Read MasterPrompts/PHASE_11_Evaluation_Experiments.md and execute it.`

## 0. Session start
Read **`01_RESEARCH_CONTRIBUTION_VOW.md` §3–§5 (the spec)** and `paper/preregistration.md` (registered by the
user?). Read the Phase 5B pilot report and Phase 8's real-BVS numbers. Inspect `Core/ExperimentConfig.cs`,
`Editor/ExperimentRunner.cs`, the personas, `analysis/*`, the backend `/agent/probe` + `/judge/leakage`, and the
`RoundResult` JSON.

**Research integrity:**
- Every number comes from logs produced here.
- Nothing is "estimated", tuned after seeing test data, or cherry-picked.
- Deviations from the pre-registration are listed explicitly in `results/DEVIATIONS.md`.

## 1. Goal
Produce the complete, reproducible evidence for H1–H6:
- **T1** (offline brain, large N) for the mechanism ablations and RQ6
- **T2** (LLM agents, budgeted) for ecological validity and LLM-specific metrics
- **T3** (humans, optional but recommended)
Plus all tables and figures for the paper, regenerable with one command.

## 2. MUST HAVE
1. **Freeze the code and configs.** Tag `eval-v1`. Record the commit hash, Unity version, backend model ids +
   prompt version, and config asset hashes in `results/MANIFEST.json`.
2. **Scenario suite** (`Experiments/Scenarios/*.json`): 30 scenarios covering:
   - promise changes (kept / broken / conditional / impossible)
   - ownership transfers, rumours and corrections
   - absent evidence, manipulation attempts, saboteur on/off
   - scarcity Low/High
   Each has fixed seeds, a persona and **probe questions with engine ground truth**:
   - PSA: "Did the player keep their promise to you?"
   - ELR: questions about events the NPC never saw or heard of; the correct answer is *unknown*
   - MSR: beliefs after manipulation
   - FAR: accusation checks
3. **T1 — mechanism study (no LLM):**
   - Conditions {A, B, C, C−M1, C−M2} × personas {Honest, Betrayer, Manipulator, FreeRider, Detective} ×
     scarcity {Low, High} × **N seeds from the Phase 5B power analysis (≥ 200 per cell)**.
   - Outputs `results/t1/*.csv`.
   - **Sensitivity:** ±25 % on the utility weights and `verifiablePromiseBonus ∈ {0, 0.2}`, reported separately.
   - **RQ6 mediation:** from logs, trace detection → gossip reach → trust drop → deal and vote outcomes. Report how much of
     the ER/BVS effect is explained by witnessed detection vs gossip (e.g. a Baron–Kenny-style or causal-mediation
     analysis with bootstrap CIs).
4. **T2 — LLM agents:**
   - Conditions {A, B, C, C−M1, C−M2, C−M3} × 30 scenarios × 3 repeats with the gameplay model; a replication
     subset (C vs A vs C−M1) with a second model family if the budget allows.
   - **Dry run with the mock provider first**, then a 3-scenario pilot with the real model. Print the projected
     cost and **ask the user before the full run**.
   - Cache identical requests; resume after a crash.
   - **RQ6-T2:** the same Betrayer scripts, plus the `promiseFraming` manipulation (verified vs unverifiable) to see
     whether the LLM itself values verifiability.
5. **Metrics** (`analysis/`; one `make results` / `python -m analysis.all` command):
   - PSA, FAR, Compilation Coverage (precision/recall on the 100-utterance set), MSR
   - **ELR:** exact-match against witness/claim logs **plus** the LLM judge. Report judge-vs-human agreement
     (Cohen's κ) on **50 samples the user labels personally**.
   - CEF (Phase 8), task success, round time, cost (calls, tokens, latency p50/p95, fallback rate), invalid-action
     rate by MAST category
   - **ER, BVS, DL, RR, HPC** (RQ6)
6. **Statistics:**
   - T1: mixed-effects models (`outcome ~ condition × scarcity + (1|seed)`; GLMM for rates and counts), bootstrap
     95 % CIs, effect sizes.
   - T2: paired Wilcoxon against C, Holm correction, rank-biserial r.
   - Always report non-significant results too.
7. **Figures** (`results/figures/*.pdf`, vector, colour-blind-safe palette, consistent style):
   - main results bars with CIs (T1 and T2 side by side)
   - **RQ6 hero figure:** Betrayer ER and BVS under C vs C−M1 over time since the betrayal
   - the reputation cascade (who learned when: witness → gossip chain)
   - the mediation diagram, an ELR comparison, cost vs accuracy, and a Shapley waterfall example
   - **Tables:** booktabs LaTeX in `results/tables/`.
8. **T3 — human study (recommended; needs university ethics approval first):**
   - `docs/human_study_protocol.md`: within-subjects C vs C−M1 (counterbalanced), n ≈ 12–24 adults, informed
     consent, anonymous IDs only.
   - Measures: promise keeping, betrayal frequency, perceived fairness / memory / believability (7-point Likert),
     SUS, open feedback.
   - The user runs the sessions; Claude prepares materials and analysis scripts only. **Claude never fabricates
     participant data.**
9. **Demo scenarios** (PROJECT_CONTEXT §33), one key each in Research mode:
   - old promise remembered; belief updated by evidence; unreliable source distrusted
   - replanning after losing an item; invalid action rejected; vote changed by a prior action
   - **betrayal cascade** (RQ6)

## 3. Acceptance
- [ ] One command regenerates every table and figure from raw logs; `results/README.md` explains it.
- [ ] `MANIFEST.json` + `DEVIATIONS.md` exist; numbers in `DEVELOPMENT_STATUS.md` are copied from the CSVs.
- [ ] The T2 full run happened only after the user approved the projected cost.

## 4. Finish
Files, commands, headline numbers (copied from the CSVs) with CIs, and the list of hypotheses supported or not.
Update `DEVELOPMENT_STATUS.md`.

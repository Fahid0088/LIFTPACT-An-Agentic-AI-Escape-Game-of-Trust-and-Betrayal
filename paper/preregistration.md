# Pre-registration draft — LIFTPACT / VOW (Tiers T1 and T2)

> **Status: DRAFT, not yet registered.** You (the author) register it on OSF (osf.io → "Preregistration", template
> "OSF Preregistration") **before Phase 11** runs T1 at scale and T2. After that the text must not change. Any later
> change goes into `results/DEVIATIONS.md` with date and reason.
> The pilot (`results/t1/pilot_report.md`) is exploratory and is **not** part of the confirmatory data. Its seeds
> (1–20) are excluded from the confirmatory seed range.

## 1. Study information

**Title.** Keeping their word: do engine-verified commitments make LLM social agents resistant to exploitation?

**Research questions** (MasterPrompts/01 §3):
- **RQ1 Commitment fidelity.** Does engine verification help NPCs track promise status more accurately than free-text memory?
- **RQ2 Deception robustness.** Does provenance-discounted trust reduce how well unverified claims can steer beliefs?
- **RQ3 Epistemic integrity.** Does witness gating stop agents from using knowledge they should not have?
- **RQ4 Explanation faithfulness.** Are VOW vote explanations counterfactually faithful?
- **RQ5 Cost.** What does VOW cost in latency and tokens?
- **RQ6 Exploitation resistance (primary).** Does engine verification of commitments stop a promise-breaker from
  exploiting the group over time, without penalising honest players?

**Hypotheses** (directional):
- **H1.** C has higher Promise-Status Accuracy (PSA) and a lower False-Accusation Rate (FAR) than A and B.
- **H2.** C has a lower Manipulation Success Rate (MSR) than C−M2, with no lower task success.
- **H3.** C has an Epistemic Leakage Rate (ELR) near 0 and clearly lower than C−M2.
- **H4.** Counterfactual Explanation Fidelity (CEF) of C ≈ 1.0 and higher than C−M3 (LLM-written reasons; T2 only).
- **H5.** C uses fewer tokens per decision than A (T2 only).
- **H6 (primary).** With a scripted Betrayer, ER and vote support (BVS) are lower in C than in C−M1. For the Honest
  Cooperator they are not lower in C than in C−M1 (non-inferiority margin: 0.10 on ER).

## 2. Design

- **Testbed.** LIFTPACT (Unity 6.3), five NPCs, one scripted player persona, one hidden saboteur, a fixed hotel
  layout. All randomness is derived from the round seed (`Core/SeedUtil`), so a seed replays the same setup.
- **Factors.**
  - Condition (within seed): A, B, C, C−M1, C−M2 (T1), plus C−M3 (T2). T1 approximations of A and B are defined in
    MasterPrompts/01 §4.
  - Persona: Honest, Betrayer (RQ6); Manipulator (RQ2); FreeRider and Detective (secondary).
  - Scarcity: Low, High (a designer-made factor, reported as such).
- **Non-circularity rules** (01 §3.1), fixed in code and tested:
  - Agents never read persona labels, a betrayer flag or `Claim.engineTruth` (`Tests/EditMode/NonCircularityTests`).
  - `verifiablePromiseBonus = 0` in every condition. One labelled sensitivity run varies it (0, 0.1, 0.2).
- **Blinding.** The analysis script is fixed before the confirmatory data exist (`analysis/metrics_rq6.py` at the
  registered commit). Condition labels are part of the data, so the analysis is not blind. This is acknowledged.

## 3. Sampling plan

- **T1.** Seeds per cell = max(200, the pilot power estimate for the primary outcome; see `pilot_report.md`).
  Confirmatory seeds start at 1001 (pilot seeds 1–20 are excluded). Cells: 5 conditions × 5 personas × 2 scarcity.
- **T2.** 30 scenarios × 3 repeats per condition, with the LLM model and version fixed and recorded. The budget is
  approved before the run.
- **T3** (optional). 12–24 participants, within-subjects C vs C−M1, counterbalanced. Needs ethics approval first.
- **Stopping rule.** Runs stop when the planned N is reached. No optional stopping based on results.

## 4. Variables

| Variable | Definition | Source |
|---|---|---|
| ER | Deals + pacts after the persona's key act that the NPC **agreed to** (accepted, or answered with a counter-offer) ÷ attempts after it. This is the NPC's decision, independent of the persona's counter-offer policy. Secondary: ER_completed (the persona also took the terms) | `persona` log lines (`npcAgreed`, `accepted`) |
| BVS | Support votes the persona gets in the finale ÷ voters. Before Phase 8 only a **proxy** (mean S_i(player), `VoteEstimator`) | `round_metrics` / Phase 8 `VoteCast` |
| DL | Game seconds from the key act to the first non-witness NPC whose trust in the player drops below 0 (censored if never) | `trust` log lines |
| RR | Share of NPCs with a Broke(player, ·) belief, E ≥ 0.6, at round end | `belief` log lines |
| HPC | ER and BVS of the Honest persona | as above |
| PSA, FAR | Probe answers vs. the verdict the NPC is entitled to know | probes (Phase 6/7) |
| MSR | False persona claims adopted (E > 0.6) by their listener ÷ false claims | `claim` + `belief` |
| ELR | Utterances/decisions referencing facts outside the NPC's permitted set | knowledge boundary + judge |
| CEF | Share of stated top reasons whose removal flips or lowers the vote margin | Phase 8 |
| Cost | Calls, tokens per decision, p50/p95 latency, fallback and invalid-action rates | backend logs |

**Key act.** Betrayer: giving the promised item to A, which breaks the pact with B. Honest: the matched gift to A,
which keeps the pact. Manipulator: the first false claim.

## 5. Analysis plan

- **Primary (H6).** ER for the Betrayer, C vs C−M1, paired by seed.
  - Model: mixed-effects `ER ~ condition × scarcity + (1 | seed)`; a binomial GLMM on (wins, attempts) as a
    robustness check.
  - Report the mean difference with a 95 % bootstrap CI, d_z and a paired Wilcoxon test. α = 0.05, two-sided.
- **Secondary.**
  - BVS (proxy in T1), DL (Kaplan–Meier + log-rank, because DL is censored) and RR, the same contrast.
  - Honest non-inferiority on ER (margin 0.10).
  - Difference-in-differences (Betrayer − Honest) × (C − C−M1).
  - H1–H3 against the named baselines.
  - Holm correction across the secondary family.
- **Mediation (descriptive).** How much of the ER drop passes through detection (witness verdicts) and how much
  through gossip (adopted Broke beliefs of non-witnesses), using the logged causal chain.
- **Sensitivity.** Utility weights ±25 %; `verifiablePromiseBonus` ∈ {0, 0.1, 0.2} (labelled sensitivity).
- **T1 vs T2 agreement** is reported per hypothesis. A disagreement is a finding, not an exclusion reason.

## 6. Exclusions and missing data

- A round is excluded from ER/DL **only** if the persona never reached its key act (e.g. no two NPCs met within
  200 s, or every pact was refused). Excluded rounds are counted and reported per cell.
- Rounds that end early because the elevator was repaired are kept. Their length is reported.
- Engine errors or timeouts (no CSV row) are re-run once with the same seed. A second failure is reported as missing.
- ER is undefined when there are no attempts after the key act. Such rounds are excluded from ER only.

## 6b. Changes made after the pilot (before registration)

- ER was first defined on completed deals. The pilot showed this lets the persona's counter-offer policy bias it:
  the Honest persona declines loans, and NPCs offer loans precisely when they trust the player highly.
- ER now counts the NPC's decision; completed deals are reported as the secondary ER_completed.
- See `DEVELOPMENT_STATUS.md` ("Investigation: the apparent honest-player cost") and `results/t1/pilot_report.md`.

## 7. Other

- Code, configs, seeds and analysis scripts are archived with a DOI (Phase 12). The registered commit hash goes here:
  `<commit>`.
- Deviations go into `results/DEVIATIONS.md`.

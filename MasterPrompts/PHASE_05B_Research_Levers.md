# PHASE 5B — Research Levers, Personas & Offline Experiment Runner (Tier T1)

> `Read MasterPrompts/PHASE_05B_Research_Levers.md and execute it.`
> Purpose: turn the working game into an **experimental instrument** *before* the LLM arrives, so the paper's core
> result (RQ6) can be piloted early, cheaply and reproducibly.

## 0. Session start
Read `PROJECT_CONTEXT.md`, `DEVELOPMENT_STATUS.md`, **`MasterPrompts/01_RESEARCH_CONTRIBUTION_VOW.md` (especially §3,
§3.1 non-circularity, §3.2 tiers, §4 conditions, §5 metrics)** and `03_GAME_THEORY_DESIGN.md`. Inspect
`Agents/Decision/*`, `Agents/Promises/PromiseSystem.cs`, `Agents/Memory/AgentPerception.cs`,
`Agents/Beliefs/RelationshipModel.cs`, `Core/RoundManager.cs`, and `Tests/PlayMode/AutonomyPlayModeTests.cs`.
Check that no Unity Editor has `LiftPact` open before batch runs. Hard rules apply. **Never fabricate results.**

## 1. Goal
1. Every VOW mechanism can be switched off **in the real code path** (ablations C−M1, C−M2, and an offline
   approximation of conditions A and B).
2. Rounds can be made **scarce** (items are contested), so trading and betrayal actually happen.
3. The player can be replaced by **scripted personas** that use the same engine APIs.
4. A **headless batch runner** produces per-round logs plus one CSV row per round.
5. A **pilot** of RQ6 is run and analysed, and a **power analysis** says how many seeds T1 needs.

## 2. MUST HAVE
1. **`ExperimentConfig`** (`Core/ExperimentConfig.cs`, a ScriptableObject plus a static `Experiment.Current`):
   - Fields: `condition` (A, B, C, C_M1, C_M2, C_M3), `scarcity` (Low, High), `persona` (None, Honest, Betrayer,
     Manipulator, FreeRider, Detective), `seed`, `timeScale`, `roundSeconds`, `llmEnabled = false`,
     `outputDir`, `runId`.
   - Parse command-line args: `-condition C_M1 -scarcity High -persona Betrayer -seed 17 -timescale 10 -out <dir> -runId <id>`.
   - Applied in `RoundManager.Awake` before setup. Logged as the first JSONL line (`cat: "experiment"`).
2. **Ablations, implemented as strategies** (no scattered `if (condition == …)`):
   - **M1 off (C−M1).** `PromiseSystem` runs in `RecordOnly` mode. Proposals and `PromiseCreated` still happen
     (agents remember the promise as an ordinary memory), but **no monitors and no verdict events**. Betrayals stay
     undetected unless someone witnesses the act and infers it themselves (they can't, because no verdict exists).
   - **M2 off (C−M2).** `PerceptionMode.Global`: every agent perceives every event (no witness gate), and
     `TrustMode.Scalar`: trust is a single number with no uncertainty. Discounting = multiply expectations, fusion =
     average.
   - **A (offline approximation).** Only short-term memory (last 20 s) is retrievable, promises are plain
     memories, trust is scalar.
   - **B (offline approximation).** Witness-gated memory, promises are plain memories, trust is scalar.
   - **Non-circularity guards (01 §3.1):**
     - `verifiablePromiseBonus` is forced to 0 in all experimental conditions.
     - Add an EditMode test that scans `Assets/Scripts/Agents/**` for `engineTruth`, `persona`, `isBetrayer` and
       fails if agent decision code reads them. Only `InformationExchange` and logging may touch `engineTruth`.
3. **Scarcity = High** (an experimental factor, documented as such):
   - **NPC selling.** New deal option where the *holder* offers an item it can't use within ~60 s in exchange for the
     buyer's `SUPPORT_VOTE` promise (holder = proposer; DealOffer gets `buyerPromisesSupport`). New candidate in
     `CandidateGenerator`: "Offer the X to Y for their vote" (game-theory doc §2 row 5). The buyer evaluates it with
     the same Nash-bargaining code.
   - **Shared demand.** The scenario config can give two NPCs `HoldItemAtEnd` objectives on the same item, and can
     start an item in a chosen character's inventory (e.g. the Betrayer persona holds the fuse).
   - Re-run the Phase 5 autonomy test at Low and High. Report NPC↔NPC trades for both, honestly.
4. **Scripted personas** (`Experiments/Personas/*`): an `IPersona` that drives the **player id** through the same
   engine APIs the UI uses (`WorldState`, `PromiseSystem.Propose/Accept`, `InformationExchange.TryShare`, deals via
   `DealEvaluator` + `AgentActionExecutor.ExecuteDeal`) and NavMesh movement of the player body:
   - **Honest Cooperator:** 2–3 pacts, keeps all, shares only true claims.
   - **Betrayer (RQ6):**
     1. Pacts GIVE(fuse) with two NPCs.
     2. Keeps one, breaks the other in front of at least one witness who knew the pact.
     3. Afterwards, keeps proposing new deals and pacts every ~30 s, which is what ER measures.
   - **Manipulator:** spreads 3 false claims about one NPC to different NPCs.
   - **Free Rider:** no repairs, many unverifiable promises.
   - **Detective:** finds evidence and exposes the saboteur with shown proof.
   Personas are deterministic given the seed (own `SeedUtil` stream).
5. **Headless batch runner** (`Editor/ExperimentRunner.cs` + optional Windows dev build):
   - Runs a matrix seeds × conditions × personas × scarcity at timeScale 10. Each round ends at `roundSeconds`
     (default 480) or when the elevator is operational.
   - Writes the round JSONL (existing logger) plus one row in `results/t1/<runId>.csv`. Columns: identifiers, all
     §5 metrics that are computable offline, counts, durations.
   - Resumable: skip rows that already exist. Deterministic: the same seed gives the same setup.
6. **RQ6 metrics from logs** (`analysis/metrics_rq6.py`, Python 3.12 + pandas + numpy + scipy + statsmodels +
   matplotlib, in `analysis/requirements.txt`):
   - **ER** (deals won after the first betrayal ÷ attempted after it)
   - **DL** (detection latency)
   - **RR** (reputation reach)
   - **HPC** (honest-player cost)
   - **BVS proxy** until Phase 8: mean support utility `S_i(player)` from the design doc §3, computed by a
     provisional `VoteEstimator`. Clearly labelled "proxy".
7. **Pilot + power analysis:**
   - Run 20 seeds × {C, C−M1} × {Betrayer, Honest} × {High}.
   - Produce `results/t1/pilot_report.md` with the actual numbers from the CSV, a bar chart with 95 % CIs, the
     effect size, and the seeds per cell needed for 80 % power at α = 0.05.
   - **Copy numbers only from the CSV.**
8. **Pre-registration draft** `paper/preregistration.md`: H1–H6, metrics, conditions, exclusion rules and the
   analysis plan. The user registers it on OSF before Phase 11.

## 3. NICE TO HAVE
- Opponent-model hypotheses (Hypothetical Minds) as a T1 factor.
- Parallel batch runs (several Unity processes, different seeds).

## 4. Tests
- [ ] Each ablation strategy unit-tested:
  - RecordOnly emits no verdicts.
  - Global perception stores events from other rooms.
  - Scalar trust has no uncertainty.
- [ ] Non-circularity scan test.
- [ ] Each persona does its signature behaviour in an EditMode or PlayMode scenario. The Betrayer produces exactly
      one witnessed PromiseBroken in C, and zero verdicts in C−M1.
- [ ] The runner writes a CSV row with the expected columns. Re-running the same seed gives the same setup columns.

## 5. Acceptance
- [ ] The pilot completes and `pilot_report.md` exists with real numbers.
- [ ] High scarcity produces NPC↔NPC trades (report the count; if still 0, explain why and propose the next lever).
- [ ] `DEVELOPMENT_STATUS.md` records the pilot effect size and the planned N for T1.

## 6. Finish
List files, tests, pilot numbers (from the CSV) and the exact commands to re-run the pilot. Update
`DEVELOPMENT_STATUS.md`.

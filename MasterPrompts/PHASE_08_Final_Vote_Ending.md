# PHASE 8 — Finale: Assembly, Accusation, Vote, Seats & Shapley Explanations (VOW Mechanism 3)

> `Read MasterPrompts/PHASE_08_Final_Vote_Ending.md and execute it.`

## 0. Session start
Read `PROJECT_CONTEXT.md` §21–22, `01_RESEARCH_CONTRIBUTION_VOW.md` (Mechanism 3, RQ4, RQ6 / BVS),
`03_GAME_THEORY_DESIGN.md` §2 rows 1–2, 8, 13 and §3, §6, and `04_ART_AND_UI_DIRECTION.md` §5 (finale and
results screens). Inspect:
- `Tasks/ElevatorController.cs`, `Agents/Promises/PromiseSystem.cs` (`FinalizeRound`)
- `Agents/Decision/UtilityModel.cs`, the Phase 5B `VoteEstimator` proxy
- `Agents/Actions/AgentActionValidator.cs` (Vote tool + `WorldFlags.VoteOpen`)
- `Core/ContributionTracker.cs`

The engine computes and records every outcome.

## 1. Goal
A dramatic, readable finale where social history decides who escapes. Every result comes with **faithful
reasons** (Shapley attributions with counterfactual checks). This phase also produces the final RQ4 (CEF) and
RQ6 (BVS) measurements.

## 2. MUST HAVE
1. **Round timer:** the floor seals at `roundSeconds` (default 720). The countdown appears in the HUD from 3:00 as an
   elevator-dial widget. If the elevator isn't fixed in time, show a fail ending with an explanation.
2. **`FinaleDirector` state machine** (each step skippable in Research mode):
   1. `ElevatorOperational` → a PA line → NPCs `MoveTo Lobby` (finale goal) → set `WorldFlags.VoteOpen`.
   2. **Pitch (≈ 60 s):** one player message per NPC (pre-vote cheap talk; Lorè et al. 2026). Final pacts are sealed
      as usual. Each NPC makes one decision with trigger `pre-vote`.
   3. **Accusation** (if a saboteur is enabled): each NPC names its maximum-posterior suspect, and the player names
      one. A majority-identified saboteur loses seat eligibility.
   4. **Player endorsement:** a `VoteCast(player → npc, "Support")`. This is what player `SUPPORT_VOTE` pacts
      compile to.
   5. **Vote:** each NPC computes `S_i(player)` (design doc §3) → Support iff ≥ θ_i. The NPC may also *request* a
      vote through its tool (LLM tier); the engine-computed vote is authoritative, and disagreements are logged as
      `VoteRequestOverridden`. `VoteCast` events resolve SUPPORT/REJECT_VOTE pacts.
   6. `PromiseSystem.FinalizeRound()`, then **seats** (design doc §6) + the hedonic stability report.
   7. **Boarding cinematic** (seated characters walk in, doors close, the camera stays with whoever is left
      behind) → results.
3. **`ShapleyAttribution`:**
   - Features are the evidence terms of `S_i(player)`, taken from `RelationshipModel.History` (`TrustChange` records
     with event / memory / claim ids), promise verdicts, suspicion, rivalry and objective alignment. Keep the top
     12 by |value|.
   - Exact Shapley for n ≤ 12; Monte-Carlo (2,000 permutations) above that.
   - Each feature gets a plain sentence plus a source marker (witnessed / heard from X / engine verdict).
   - **Counterfactual check:** remove each top-3 feature, recompute, and record whether the vote flips. This feeds CEF.
4. **C−M3 condition:** the LLM writes the vote rationale. Record the reason it cites, then run the same
   counterfactual check for CEF. VOW should be ≈ 1.0 by construction; the LLM rationale is measured.
5. **Banzhaf index** per NPC for the player vote (who was pivotal).
6. **Results screen (themed, art-deco certificate):**
   - ESCAPED / LEFT BEHIND, seats, saboteur outcome
   - vote cards with the top 2 Shapley reasons each
   - your pacts kept / broken / impossible / unverifiable, and who knew
   - strongest alliances and betrayals
   - a key-moments timeline (top events by total |φ|)
   - stats; buttons: Play again / Replay seed / Copy seed / Share card (Phase 10)
7. **`RoundResult` JSON** (logs): votes, φ vectors + counterfactual flags, seats, saboteur outcome, all metrics. It
   replaces the Phase 5B BVS proxy with the real **BVS**. Update `analysis/metrics_rq6.py` to read it.
8. **Inspector *Finale* tab:** S_i breakdown, Shapley waterfall, Banzhaf, requested vs final vote.

## 3. NICE TO HAVE
- Last-second betrayals that emerge from utility (low-loyalty NPC + high seat rivalry). Never scripted.
- Slow-motion vote reveal with tension music.

## 4. Tests
- [ ] Shapley axioms (efficiency, symmetry, null player) on crafted inputs.
- [ ] Vote determinism; seat edge cases (player fails, saboteur barred, ties).
- [ ] SUPPORT_VOTE pacts resolve on `VoteCast`.
- [ ] `FinalizeRound` before scoring.
- [ ] Re-run the Phase 5B pilot with the real BVS (Betrayer vs Honest, C vs C−M1) and report the numbers.

## 5. Acceptance
- [ ] A full round from start to results in 8–12 minutes (mock or real backend).
- [ ] Same seed, two different player actions: "kept promise → support" vs "broken promise → reject", with the
      promise as the top Shapley reason.
- [ ] The lighting gate passes.

## 6. Finish
Files, tests, real BVS pilot numbers, update `DEVELOPMENT_STATUS.md`. **Tag `mvp` (PROJECT_CONTEXT §14).**

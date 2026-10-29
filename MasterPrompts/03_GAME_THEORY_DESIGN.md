# LIFTPACT — Multi-Agent Game Theory Design

Game theory is the **deterministic decision core** of every NPC. The LLM handles language, persuasion,
interpretation and *candidate* generation. The game-theory layer scores the options and the engine executes.
That split follows Xu et al. (ICML 2024), where the LLM proposes and a policy selects. It also means the game
still plays when the LLM is offline.

All weights live in ScriptableObjects (`GameTheoryConfig`, `AgentProfile`), never in code.

---

## 1. The game, formally (one paragraph for the report)

LIFTPACT is a finite, partially observable, **mixed-motive n-player game** (n = 6) with
- a **cooperative stage**: the repairs are a public good, and everyone needs the elevator;
- a **competitive stage**: 3 seats, so seats are rival. That makes it a constant-sum coalition formation
  problem;
- **hidden information**: private objectives, an optional saboteur (a Bayesian game with types, after Harsanyi),
  and witness-limited observation;
- **communication**: cheap talk, plus *verifiable commitments* through VOW.

The tension between the two stages (cooperate to repair, compete for seats) is the design engine of the game.

## 2. Mechanics ↔ concepts

| # | Mechanic | Concept | Formula / rule | Priority |
|---|---|---|---|---|
| 1 | **Escape seats** | Coalition formation, hedonic games | Each NPC ranks partners by trust; finale checks Nash stability (no NPC prefers to leave its coalition) and reports it in Inspector | MUST (simple) |
| 2 | **Final vote** | Weighted voting, Banzhaf power | Player needs ≥ θ_vote supports (default 3 of 5). Inspector shows each NPC's Banzhaf index = how often it is pivotal | MUST vote / NICE index |
| 3 | **Promises** | Cheap talk → credible commitment (Crawford–Sobel, Schelling) | Unverifiable promise weight = w_cheap (low); DSL-verified promise weight = w_commit (high) | MUST |
| 4 | **Item lending** | Trust Game (Berg et al.) | NPC lends item if E[return] = P(trustworthy)·V_return − (1−P)·V_loss > 0; P from the Subjective-Logic opinion | MUST |
| 5 | **Deals / trades** | Nash bargaining | Accept if ΔU_self > d_self and ΔU_other > 0; counter-offer = argmax (ΔU_self − d_self)(ΔU_other − d_other) over a small offer set | MUST (small offer set) |
| 6 | **Gossip & reputation** | Indirect reciprocity / image scoring (Nowak–Sigmund) | Witnessed help: image +; witnessed betrayal: image −; spreads via ShareInformation with SL discounting | MUST |
| 7 | **Saboteur** | Bayesian game with hidden type | Each NPC keeps posterior P(x is saboteur) updated by Bayes from evidence likelihoods (table in config) | MUST if saboteur enabled |
| 8 | **Accusation round** | Collective inference / majority rule | Before the seat vote, each NPC names its MAP saboteur suspect; a majority-identified saboteur loses seat eligibility | NICE (high drama, cheap) |
| 9 | **Bounded rationality** | Quantal response (logit) | P(a) = exp(λ·U(a)) / Σ exp(λ·U(a')), λ per personality (analyst high, opportunist low). Sampled with the **round RNG**, so it is reproducible | MUST |
| 10 | **Opponent modelling** | Level-k / Hypothetical Minds | Per character: hypotheses {Cooperator, Betrayer, Manipulator, Saboteur} with running prediction-accuracy scores | NICE |
| 11 | **Shared repairs** | Public-goods game / free-riding (GovSim) | Contribution score per character (repairs done, items delivered); free-riders lose image | MUST (score) |
| 12 | **Two-key authorization** | Mechanism design: forced cooperation | Security terminal needs two characters present (player + NPC) → requires a deal | NICE (great for demo) |
| 13 | **Vote explanation** | Shapley value | φ_i = Σ_S |S|!(n−|S|−1)!/n! · [U(S∪{i}) − U(S)] over evidence items | MUST (VOW M3) |

## 3. NPC utility model (the "brain")

For NPC *i* evaluating action/option *a*:

```
U_i(a) =  w_goal   · ΔProgress_privateObjective(a)
        + w_escape · ΔP(i escapes | a)
        + w_rel    · Σ_j  trust_i(j) · ΔBenefit_j(a)          // care for allies
        − w_risk   · Risk(a) · (1 − riskTolerance_i)
        + w_honest · HonestyTerm(a) · truthfulness_i            // lying costs honest NPCs
        + w_promise· PromiseTerm(a)                             // keeping own promises (loyalty_i)
```

Support utility for the final vote (NPC i → candidate c):

```
S_i(c) =  α · trustScore_i(c)                    // SL expected value mapped to −1..1
        + Σ_k β_k · verdict_k(c → i)             // promises by c to i: Fulfilled +, Broken −− (VOW M1)
        + γ · witnessedHelp_i(c) − δ · witnessedHarm_i(c)
        − ε · P_i(c is saboteur)
        − ζ · seatRivalry_i(c)                   // c competes with i or i's ally for a seat
        + η · objectiveAlignment_i(c)
Vote = SUPPORT if S_i(c) ≥ θ_i   (θ_i from personality); Shapley over the evidence terms explains it.
```

Personality → parameters (examples; tune in `AgentProfile` assets):

| Archetype | λ (rationality) | loyalty | truthfulness | risk tol. | θ_i | Special |
|---|---|---|---|---|---|---|
| Mechanic (deals) | 2.5 | 0.6 | 0.8 | 0.5 | 0.10 | bonus for task contribution |
| Analyst (evidence) | 4.0 | 0.5 | 0.95 | 0.3 | 0.20 | ignores unverified claims (high SL uncertainty penalty) |
| Charmer (manipulator) | 2.0 | 0.3 | 0.4 | 0.6 | 0.00 | strategic lies when ΔU > lie cost |
| Protector (loyal) | 2.0 | 0.95 | 0.8 | 0.4 | 0.15 | huge weight on one bonded NPC |
| Opportunist (survivor) | 1.2 | 0.2 | 0.6 | 0.8 | 0.05 | re-weights toward whoever is winning |

## 4. Lying model (makes deception emergent, not scripted)

An NPC may produce a false claim only if
`ΔU(lie) − lieCost_i · (1 + P(caught)) > ΔU(truth)`, with `lieCost_i = w_honest · truthfulness_i`.
`P(caught)` rises with the number of witnesses to the true event. The engine knows the truth and logs every
lie as `LieTold` (hidden from agents). If someone later surfaces contradicting evidence, the engine publishes a
`LieDetected` event to the witnesses.

## 5. Bayesian saboteur inference (MUST when saboteur enabled)

```
prior P(x = saboteur) = 1 / |eligible|
For each observed evidence e:  posterior ∝ prior · L(e | saboteur) / L(e | innocent)
```
Likelihood ratios come from a small config table, for example:
- seen near the fuse box before the fuse went missing: 3.0
- caught lying: 2.0
- completed a repair: 0.4
- gave a key item away: 0.5

Claims from others enter with their SL-discounted confidence c, using a tempered likelihood
`LR^c`. That one line connects game theory to VOW Mechanism 2.

## 6. Seat allocation after the player vote (deterministic)

1. If player support ≥ θ_vote, the player takes seat 1.
2. NPC standing = Σ over other NPCs of S_j(i) (support each NPC would give) + contribution score
   + `endorsementBonus` if the player endorsed i. The player's endorsement is what a player
   `SUPPORT_VOTE(npc)` promise compiles to. Saboteur excluded if majority-accused.
3. Remaining seats go to the top-standing NPCs. Ties are broken by the round RNG.
4. Stability report: for each left-behind NPC, show whether any seated NPC would have preferred them. This is
   the hedonic stability check, and it makes the results screen "why" richer.

## 7. What the Inspector shows (game-theory panel)
U for the top 3 candidate actions with the QRE probabilities, the chosen action, the trust opinion triangle
(b, d, u), the saboteur posterior bars, S_i(player) with its Shapley breakdown, and Banzhaf pivotality in the
finale.

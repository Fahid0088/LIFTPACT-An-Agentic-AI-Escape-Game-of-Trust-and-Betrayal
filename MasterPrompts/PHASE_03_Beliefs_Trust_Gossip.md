# PHASE 3 — Beliefs, Subjective-Logic Trust, Information Sharing (VOW Mechanism 2)

> `Read MasterPrompts/PHASE_03_Beliefs_Trust_Gossip.md and execute it.`

## 0. Session start
Read `PROJECT_CONTEXT.md`, `DEVELOPMENT_STATUS.md`, `01_RESEARCH_CONTRIBUTION_VOW.md` (Mechanism 2),
`03_GAME_THEORY_DESIGN.md` (§2 rows 6–7, §5). Inspect the Memory code from Phase 2. Hard rules apply.

## 1. Goal
Separate **world facts** (WorldState) from **agent beliefs**. Trust and suspicion become **Subjective-Logic
opinions** built from evidence. NPCs **share claims** with each other (and with the player) through an explicit
action with a **provenance chain**. Receivers discount claims by trust in the source and fuse corroborating reports.

## 2. Subjective Logic (implement exactly — ~150 lines, fully unit-tested)
`Opinion { b, d, u, a }` with b + d + u = 1, base rate a (default 0.5).
- **From evidence** (beta mapping, W = 2): r positive, s negative, `b = r/(r+s+W)`, `d = s/(r+s+W)`, `u = W/(r+s+W)`.
- **Expected value** `E = b + a·u`; UI trust = round((2E − 1)·100) ∈ [−100, 100].
- **Discounting** (A trusts B; B's opinion about x): `b = b_AB·b_Bx`, `d = b_AB·d_Bx`, `u = d_AB + u_AB + b_AB·u_Bx`.
  Chains apply this repeatedly along the provenance chain.
- **Cumulative fusion** of independent opinions A, B (u_A + u_B − u_A·u_B ≠ 0):
  `b = (b_A·u_B + b_B·u_A)/k`, `d = (d_A·u_B + d_B·u_A)/k`, `u = (u_A·u_B)/k`, `k = u_A + u_B − u_A·u_B`.
  Fuse only *independent* sources: skip fusion when two claims share the same origin in their chain (that is
  double counting).

## 3. MUST HAVE
1. **`TrustConfig` SO**: evidence weights per event kind (promise fulfilled +3, broken −5 (× loyalty factor),
   helped my objective +2, gave me item +2, caught lying −4, verified evidence shared +1.5, accused me falsely −2,
   witnessed betrayal of someone else −1.5 (image scoring)); prior evidence from initial relationships.
2. **`RelationshipModel`** per NPC: for each other character, `TrustOpinion` (from r/s evidence counts) and
   **Suspicion** = 100 · P(character is saboteur or acting against the group). Saboteur posterior uses the
   likelihood table from `03_GAME_THEORY_DESIGN.md` §5, so put that table in config. Every change is a logged
   `TrustChanged` record: who, toward whom, Δr/Δs, cause eventId/memoryId. The Inspector and Shapley (Phase 8)
   need it.
3. **`Claim`**: claimId, content as a structured triple `(subject, predicate, object)` with a predicate enum
   (`Holds(item)`, `Stole(item)`, `Broke(promiseId)`, `IsSaboteur`, `WasIn(room, time)`, `Lied(about)`,
   `Did(task)`, `Promised(...)`), statedConfidence, speakerId, **provenance[]** (ordered ids back to the
   origin), originEvidence (eventId if eyewitness), and `engineTruth` (computed by the engine for logs and metrics,
   **never visible to agents**).
4. **`Belief`**: subject, predicate, object, `Opinion`, sources (claimIds / memoryIds), supportingEvidence[],
   contradictingEvidence[], lastUpdated. Direct eyewitness memories give strong opinions (u small). Claims are
   discounted.
5. **`BeliefSystem.Integrate(claim)`**:
   (a) discount by the trust opinion in the speaker (and along the chain);
   (b) **evidence check** (ThinkThrice-style verification): if the agent holds a direct memory that contradicts the
   claim, the claim is rejected and the speaker gets `s += lieSuspicionWeight` when the agent is confident;
   (c) fuse with the existing belief when the sources are independent;
   (d) if the resulting E crosses 0.6, the agent "adopts" the belief and creates a memory (`source = ToldBy:x`).
6. **`ShareInformation` action** (engine-side, validated): speaker and listener in the same room. It publishes a
   `ClaimShared` WorldEvent whose witnesses can **overhear** (they integrate with lower weight). Private sharing
   through room adjacency only; there is no telepathy.
7. **Deterministic gossip policy** (no LLM yet): when two NPCs are in the same room with mutual trust E > 0.55,
   each may share its top unshared high-importance belief about a third party (cooldown 30 s per pair). Deceptive
   sharing comes in Phase 5.
8. **Player → NPC claims** (debug UI now; real dialogue in Phase 7): a temporary F3 menu: "Tell [NPC]
   that [character] [predicate] [object]". **Show evidence**: if the player holds an evidence item, sharing
   it creates a claim with originEvidence and high weight (verifiable).
9. **Inspector tabs**: *Beliefs* (each with an opinion bar b/d/u, sources, and the provenance chain rendered as
   "You → Iris → Marco"), *Relationships* (trust value + small b/d/u triangle or stacked bar + suspicion %, last
   5 trust changes with causes).

## 4. NICE TO HAVE
- **Opponent model** (Hypothetical Minds, ICLR 2025): per character, hypotheses {Cooperator, Betrayer,
  Manipulator, Saboteur} whose scores are updated by prediction accuracy of observed actions.
- Engine `LieDetected` event when a claim with `engineTruth = false` is contradicted by evidence shown publicly.

## 5. Tests
- [ ] SL math: known values for discount and fusion; b + d + u = 1 always; fusion skips dependent sources.
- [ ] Rumour from a distrusted source (E = 0.3) stays below adoption; two independent trusted sources adopt.
- [ ] Eyewitness contradiction rejects the claim and raises suspicion of the speaker.
- [ ] Overhearing: a third NPC in the room gets a weaker belief; an NPC in another room gets nothing.

## 6. Acceptance (Play) — "gossip demo"
Tell Iris (with no evidence) that Kade stole the fuse, then watch Iris share it with Tomas. Tomas's belief shows
the chain "You → Iris" with a high u. Then show Iris the real evidence and watch the confidence jump.

## 7. Finish
Files, tests, Editor steps, update `DEVELOPMENT_STATUS.md`.

# PHASE 4 — Promise Ledger with Runtime Monitors (VOW Mechanism 1)

> `Read MasterPrompts/PHASE_04_Promise_Ledger_VOW.md and execute it.`

## 0. Session start
Read `PROJECT_CONTEXT.md` §11, `DEVELOPMENT_STATUS.md`, **`01_RESEARCH_CONTRIBUTION_VOW.md` (all of §2)**,
and inspect the Memory / Belief / Trust code. This phase is the core of the research contribution. Keep it
clean, tested and explainable.

## 1. Goal
Promises are **structured commitments** C(debtor, creditor, antecedent, consequent) in a small DSL. The engine
attaches a **runtime monitor** that decides `Fulfilled / Broken / Impossible / Expired` from objective
WorldEvents. Verdicts reach agents **only through witness gating** (Mechanism 2), then update trust.

## 2. MUST HAVE
1. **Data** (`Agents/Promises`):
   - `CommitmentTerm` (serializable): `type` enum {GIVE, NOT_GIVE, RETURN, SUPPORT_VOTE, REJECT_VOTE, DO_TASK,
     MEET, NOT_REVEAL, UNLOCK_FOR}, `itemId?`, `targetCharacterId?`, `taskId?`, `roomId?`, `factClaimId?`,
     `deadline` {kind: `BeforeEvent(eventType or flag)` | `AtTime(t)` | `None`}, `antecedent?`
     (conditional promises: "if you give me the key, I'll give you the fuse").
   - `PromiseRecord`: promiseId, promisorId, promiseeId, terms (natural-language text as spoken), `CommitmentTerm`,
     `verifiability` {Verifiable, Unverifiable}, createdAt, witnesses[], status {Proposed, Active, Fulfilled,
     Broken, Cancelled, Impossible, Expired}, statusHistory[] (time, status, causeEventId), evidenceEventIds[],
     source {PlayerUI, NpcDeal, LlmExtracted}.
2. **`PromiseSystem`** (engine authority):
   - `Propose(...)` → `Accept/Reject` by the promisee (NPC acceptance uses a rule now and utility in Phase 5;
     the player accepts via UI) → `Active` + `PromiseCreated` WorldEvent (witnesses = room).
   - Subscribes to `WorldEventBus`. Each active promise has an **`IPromiseMonitor`** (one class per term type, each
     a small state machine). Examples:
     - `GIVE(item,to)`: `ItemGiven(promisor→to,item)` → Fulfilled; `ItemGiven(promisor→other,item)` or
       `ItemInstalled(by promisor)` → Broken; item lost by the promisor or deadline passed → Broken/Expired;
       item installed by someone else → Impossible.
     - `SUPPORT_VOTE(target)`: `VoteCast(promisor, target, Support)` → Fulfilled; Reject → Broken.
     - `DO_TASK(task)`: `RepairCompleted(actor = promisor)` → Fulfilled; completed by another before the deadline → Impossible.
     - `MEET(room, t)`: promisor `RoomEntered(room)` before t → Fulfilled; t passed → Expired.
     - `NOT_REVEAL(fact,to)`: `ClaimShared(promisor → to)` containing the fact → Broken.
     - Conditional: the antecedent monitor must fire first; until then the status is `Active (waiting)`.
   - On a verdict, publish `PromiseFulfilled / PromiseBroken / PromiseImpossible / PromiseExpired` WorldEvents.
3. **Observability rule** (who learns the verdict; this is the bridge to Mechanism 2):
   - Witnesses of the *cause event* learn it (normal witness gating).
   - The **creditor (promisee) always learns** verdicts that are self-evident to them: they did not receive the
     item by the deadline, or they saw the vote.
   - Everyone else learns only via gossip (Phase 3 `ShareInformation`) and discounting.
   Put this in one documented method; it matters for the paper.
4. **Trust effects**: verdict memory → `RelationshipModel` evidence (Fulfilled r += w_f; Broken s += w_b ×
   (1 + loyalty_promisee); witnesses get image-score deltas). NPCs that value loyalty (Tomas, Marco) react most.
   Impossible promises are neutral (no blame, but logged).
5. **NPC-side promises** (data only for now): NPCs can be promisors too (used in Phase 5 deals). The same monitors
   apply, which is how an NPC breaking a promise to the player gets detected.
6. **Temporary Promise UI** (replaced by dialogue in Phase 7): when facing an NPC, P opens "Make a pact":
   choose a template ("I will give you {item}", "I'll back you for a seat" (= SUPPORT via the player's endorsement
   vote, Phase 8), "I'll do {task}", "Meet me in {room} before {deadline}") → the NPC accepts or rejects by rule →
   a **"PACT SEALED"** stamp toast. Pressing L opens the **Pact Ledger** panel: the player's promises with status
   icons (this is the player-facing view; it shows only what the player knows).
7. **Inspector tab *Promises***: all promises involving the NPC: DSL term, monitor state, status history with
   cause events, plus "known to this NPC? yes/no" for each verdict (it demonstrates witness gating).
8. **Logging**: every status change goes to JSONL with cause eventId (needed for the PSA and FAR metrics).

## 3. NICE TO HAVE
- Cancellation by mutual agreement.
- Promise-related barks: "You said you'd bring me the fuse…" when the promise is Active and the deadline is near.

## 4. Tests (EditMode, table-driven: one test per term type × outcome)
- [ ] GIVE fulfilled / broken-by-giving-to-other / impossible-by-installation / expired.
- [ ] Conditional promise only activates after the antecedent.
- [ ] Observability: a broken promise witnessed by Iris only → Iris and the creditor know; Kade doesn't.
- [ ] Trust: Broken with loyalty 0.95 lowers E more than with loyalty 0.2.

## 5. Acceptance — "betrayal demo"
Promise the fuse to Marco (P menu), then give it to Kade in front of Iris. The ledger shows Broken; Marco learns
(self-evident when the fuse is installed / deadline passes) and Iris learns (witness). Kade's trust in you rises.
Then trigger gossip and watch Tomas hear it from Iris with a discounted opinion. Every step is visible in the Inspector.

## 6. Finish
Files, tests, Editor steps, update `DEVELOPMENT_STATUS.md`.

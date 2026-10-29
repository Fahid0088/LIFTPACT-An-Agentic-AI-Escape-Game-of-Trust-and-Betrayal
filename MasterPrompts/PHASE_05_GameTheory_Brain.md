# PHASE 5 — Game-Theory Brain: Tools, Validator, Utility & Offline Policy

> `Read MasterPrompts/PHASE_05_GameTheory_Brain.md and execute it.`

## 0. Session start
Read `PROJECT_CONTEXT.md` §9 and §15, `DEVELOPMENT_STATUS.md`, **`03_GAME_THEORY_DESIGN.md` (all)**, and
inspect the Agents / Memory / Beliefs / Promises code. Hard rules apply.

## 1. Goal
NPCs become **goal-directed agents without any LLM**. They observe → retrieve memory → update beliefs →
evaluate goals → generate candidate actions → score them with the **utility model** → pick with **quantal
response** → request a **tool** → the engine **validates** → executes → stores the result → replans on
meaningful events.
This offline brain is both the **deterministic fallback** and the **selection policy** that the LLM will feed in
Phase 7 (LLM proposes, policy selects; Xu et al. ICML 2024).

## 2. MUST HAVE
1. **Tool / action layer** (Agents/Actions):
   - `AgentActionRequest { agentId, tool, targetId?, itemId?, roomId?, args (dict), sourceTag (Offline|LLM), intent }`.
   - Tools: `MoveTo, Inspect, PickUp, DropItem, GiveItem, RequestItem, OfferDeal, OfferPromise, AcceptPromise,
     RejectPromise, ShareInformation, OperateInteractable, Speak (bark), Wait, Vote` (Vote is only active in the finale).
   - **`AgentActionValidator`**: checks existence, same room, possession (WorldState), door locks, cooldowns,
     phase legality and argument types. It returns `ToolResult { ok, reason, eventIds }`.
     **`LegalActions(agent)`** lists the currently legal tool instances. This list is what the LLM will see.
   - **`AgentActionExecutor`**: executes only validated requests through WorldState / PromiseSystem /
     BeliefSystem / NpcController. A rejected request publishes `ActionRejected` and is logged (MAST failure taxonomy
     field: `InvalidAction | PreconditionFailed | WrongPhase | Loop`).
   - `WorldState.TryDropItem` (new): the item goes to the current room. It is needed for hiding items.
2. **`GameTheoryConfig` SO** + parameters in `AgentProfile` (λ, loyalty, truthfulness, riskTolerance, θ). No
   magic numbers in code.
3. **`UtilityModel`**: implements `U_i(a)` from the design doc §3 with a **per-term breakdown** (dictionary term →
   value) for the Inspector.
4. **`CandidateGenerator`** (deterministic): from goal + LegalActions + beliefs, produces ≤ 6 candidates (e.g.
   go to the room with the needed item, request an item from its holder, offer a deal, share the top belief,
   help a repair, wait).
5. **`QuantalSelector`**: `P(a) ∝ exp(λ·U(a))`, sampled with a per-agent RNG derived from the round seed, so it is
   reproducible.
6. **Deals = Nash bargaining** (`DealEvaluator`): a deal is {give X ↔ receive Y / a promise / information}.
   Accept iff ΔU_self > d_self and the requester's ΔU (estimated) > 0. Counter-offers come from a small set and
   maximise the Nash product. Accepted deals create **Promise records** (Phase 4) for the deferred parts, so NPC
   deals are verifiable too.
7. **Item lending = Trust Game**: lend if `P_trust·V_return − (1−P_trust)·V_loss > 0`, which creates a `RETURN`
   promise automatically.
8. **Lying model** (§4 of the design doc): honest NPCs almost never lie; the Charmer and the saboteur lie when it
   pays. A lie is a `ShareInformation` whose claim has `engineTruth = false`. The engine logs `LieTold` (hidden).
9. **Saboteur behaviour** (if assigned): a hidden objective (delay the repairs and escape anyway). Tactics: pick
   up and hide the fuse in another room (DropItem), lie about who has it, steer suspicion toward a rival. It must
   stay believable: it does normal tasks too (Among Us / Traitors insight).
10. **Bayesian saboteur inference**: every NPC updates `P(x is saboteur)` from witnessed evidence and discounted
    claims (likelihood table in config; tempered by claim confidence).
11. **`AgentBrain` loop**:
    - Cheap tick every 0.5 s: movement and routine continue.
    - **Decision tick only on triggers**: important memory (importance ≥ 0.6), promise verdict, item lost, plan step
      failed / rejected, approached by the player, repair completed, timer (≥ 20 s without a decision).
    - Each decision is logged as a `DecisionRecord`: trigger, retrieved memory ids, candidates with U breakdown +
      probabilities, chosen action, tool request, tool result, short summary string ("Trust in You dropped after
      broken promise; seeking Iris as ally"). **No chain-of-thought exists or is stored.**
    - **Replanning**: a rejected tool or an impossible plan step causes immediate re-decision with that result in
      context (shown in the Inspector as a replanning event).
12. **NPC ↔ NPC interactions**: deals, gossip and requests between NPCs go through the same tools. Barks come from
    profile templates (offline text) and show as speech bubbles (world-space TMP).
13. **Inspector tabs**: *Decision* (last 5 DecisionRecords: candidates table with U and P, chosen tool, result,
    summary) and *Game Theory* (saboteur posterior bars, current deals, intent vs announced vs action, from the
    When Agents Lie, 2026 framing).
14. **Public-goods contribution score** per character (repairs done, items delivered). It is used by utilities and
    the vote.

## 3. NICE TO HAVE
- **Two-key authorization**: the security terminal requires the player + one NPC present (mechanism design → forced
  cooperation). Add as a `RepairStation` option `requiresCompanion`.
- Opponent-model hypotheses influence candidate scoring.

## 4. Tests
- [ ] The validator rejects: giving an item you don't hold, unlocking without a key, ShareInformation across rooms.
- [ ] QRE determinism for a fixed seed; high λ → argmax, λ = 0 → uniform.
- [ ] Nash-bargaining acceptance for crafted utilities.
- [ ] Bayesian posterior moves in the right direction for each evidence type.

## 5. Acceptance (Play, LLM disabled)
- [ ] Within 3–4 minutes NPCs autonomously help a repair, trade at least once, gossip at least once.
- [ ] The saboteur (when enabled) hides the fuse at least sometimes, and someone eventually suspects them.
- [ ] Forcing an invalid action (debug button) shows the rejection + replanning in the Inspector.
- [ ] The whole round is still completable by the player alone.

## 6. Finish
Files, tests, update `DEVELOPMENT_STATUS.md`. Note the measured average decisions per minute per NPC.

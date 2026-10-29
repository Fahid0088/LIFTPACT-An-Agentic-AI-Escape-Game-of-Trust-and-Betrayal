# PHASE 2 — Witness-Gated Memory + Agent Inspector v1

> `Read MasterPrompts/PHASE_02_Memory_and_Inspector.md and execute it.`

## 0. Session start
Read `PROJECT_CONTEXT.md`, `DEVELOPMENT_STATUS.md`, `MasterPrompts/01_RESEARCH_CONTRIBUTION_VOW.md`
(Mechanism 2) and `02_LITERATURE_MAP_2024_2026.md` §B. Inspect the existing Agents code from Phase 1 before
writing. Hard rules apply.

## 1. Goal
Each NPC has its **own** memory, built only from what it witnessed, what was public, or what it was told (the
last arrives in Phase 3). Retrieval is deterministic, weighted and explainable. The **Agent Inspector** shows
memories and the exact memories retrieved for the latest decision.
Techniques: Generative Agents scoring (Park 2023), A-Mem tags + links (NeurIPS 2025), G-Memory tiers
(NeurIPS 2025), Mem0 / MemoryAgentBench consolidation (2025 / ICLR 2026), LongMemEval abstention (ICLR 2025).

## 2. MUST HAVE
1. **`AgentMemory`** (Agents/Memory): memoryId, gameTime, eventType, actorId, targetId, description, source
   (`Witnessed | Public | ToldBy:<id> | Inferred`), confidence 0..1, importance 0..1, emotionalImpact −1..1,
   isPublic, witnesses[], relatedPromiseId, relatedEvidenceId (itemId), relatedEventId, **tags[]** (character
   ids, item ids, room, event type, task ids), **linkedMemoryIds[]**, **tier** (`Episodic | Insight`),
   **supersededBy** (memoryId or null), `timesRetrieved`, `lastRetrievedAt`.
2. **`MemoryConfig` SO**: importance per `WorldEventType` (e.g. ItemGiven 0.6, PromiseBroken 0.95, RoomEntered 0.05),
   retrieval weights (w_rel, w_imp, w_rec, w_relationship, w_promise), recency half-life (s), topK (default 6),
   short-term capacity (20), RoomEntered memory policy (only if it involves a tracked character in an unusual room).
3. **`AgentPerception`**: subscribes to `WorldEventBus`; for each event, if the NPC ∈ witnesses or the event
   is public, build a memory (description rewritten in the NPC's perspective: "I saw *You* give the fuse to Kade").
   emotionalImpact is set when the NPC or its bonded/ally character is actor or target.
4. **`AgentMemoryManager`**: short-term ring buffer + long-term store (importance ≥ threshold or promise/evidence
   related is promoted). **Consolidation** (Mem0 style ADD / UPDATE / NOOP): a new fact about the same subject and
   predicate supersedes the old one (e.g. item holder changed). History is kept, never deleted, and marked
   superseded. **Linking**: memories sharing ≥ 2 tags with a recent important memory get linked.
5. **`MemoryRetriever`**:
   `score = w_rel·relevance + w_imp·importance + w_rec·0.5^(Δt/halfLife) + w_relationship·rel(actor/target) + w_promise·[promise-related]`.
   relevance = weighted Jaccard between the query tag set and the memory tags. Superseded memories get × 0.3.
   Return the top-K with a **per-memory score breakdown** (shown in the Inspector). If the best relevance < ε,
   return `abstain = true` so the agent should say "I don't know" (LongMemEval).
   Store `lastQuery` + `lastRetrieved` on the agent.
6. **Insights (tier 2)**, deterministic for now: rules such as "same actor helped me ≥ 2 times → Insight: X is
   helpful", "X lied to me → Insight: X is unreliable". Insights link to their source memories. An LLM
   reflection may later rewrite insight *wording*, never the facts.
7. **Knowledge-boundary guarantee**: an `AgentKnowledge.CanKnow(eventId)` check used by later phases and by the
   Epistemic Leakage metric. It returns true only if the event is in the agent's memories or reachable via a
   received claim.
8. **Agent Inspector v1** (Debug/, **F2**): NPC selector (1–5 keys + click on NPC), tabs:
   *Overview* (profile, objective, saboteur flag in debug only, room, inventory from WorldState),
   *Memories* (recent / long-term / insights, filter by tag),
   *Last Retrieval* (query tags + top-K with score breakdown bars).
   Use uGUI + TextMeshPro, or IMGUI if faster, but keep the Inspector a separate component so it can be restyled
   later. Readable at 1080p on a projector: font ≥ 16 px.
9. **Memory log export**: `logs/round_<seed>_memories_<npc>.json` at round end and on demand (F9).

## 3. NICE TO HAVE
- "Gaze" witnessing: also require line of sight (raycast) inside the same room.
- Memory decay for unimportant episodic memories (archived, not deleted).

## 4. Tests (EditMode)
- [ ] An event in a room without NPC X gives no memory in X (core leakage test).
- [ ] A public event (RepairCompleted) is stored by all NPCs.
- [ ] Consolidation: the fuse holder changes twice, so the latest memory is active and the older ones are superseded.
- [ ] Retrieval determinism and ranking for a crafted memory set; abstain triggers on an unrelated query.

## 5. Acceptance (Play)
- [ ] Give or pick up an item in front of Marco only. Marco's Inspector shows it; Iris's doesn't.
- [ ] Press the debug "Query" button in the Inspector with tags {player, elevator_fuse} to see the ranked memories
      with breakdown.

## 6. Out of scope
Embeddings / vector DB (only if everything else is done), the LLM, trust (Phase 3).

## 7. Finish
Files changed, test results, Editor steps, update `DEVELOPMENT_STATUS.md`.

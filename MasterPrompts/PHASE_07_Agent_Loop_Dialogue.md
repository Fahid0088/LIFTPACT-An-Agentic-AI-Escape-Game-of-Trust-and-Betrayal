# PHASE 7 — LLM in the Loop (Tier T2), Themed Dialogue UI & Pact Sealing

> `Read MasterPrompts/PHASE_07_Agent_Loop_Dialogue.md and execute it.`

## 0. Session start
Read `PROJECT_CONTEXT.md` §16 + §19, `DEVELOPMENT_STATUS.md`, `01_RESEARCH_CONTRIBUTION_VOW.md` (§3.1, §3.2),
**`04_ART_AND_UI_DIRECTION.md` §4–§6**, and `backend/contract/schema.json`. Inspect:
- `Agents/Decision/AgentBrain.cs` (`Decide`, `Notify`, `RespondToDeal`), `CandidateGenerator.cs`
- `Agents/Actions/*`, `Agents/NpcBrainDriver.cs`
- `UI/NpcActionMenu.cs` and `UI/PactMenu.cs` (both are replaced by dialogue here)

Hard rules: the LLM only **proposes**; Unity validates and selects. No keys in Unity.

## 1. Goal
Conversations feel like a game: short, characterful and consequential. The LLM adds **candidates and language**
at meaningful moments; the offline policy still **selects and validates**. Promises spoken in dialogue become
**engine-checked pacts**. Everything needed for T2 is logged.

## 2. MUST HAVE
1. **`LlmApiClient`** (Networking/):
   - UnityWebRequest + `Awaitable`, 10 s timeout, cancellation per conversation.
   - URL from a `BackendConfig` SO. WebGL-safe (no threads).
   - C# contract types mirror `schema.json` exactly. Contract tests deserialise the backend's sample JSON.
2. **`AgentContextBuilder`:**
   - Builds the context from `AgentMind`: retrieved memories via `MemoryRetriever` (ids recorded in the
     DecisionRecord), beliefs, SL relationships, promises (with **verifiability** and verdicts *the agent knows*),
     `WorldState` inventory, `Validator.LegalActions()`, recent dialogue, `Experiment.Current.condition`, and
     `promiseFraming`.
   - Only knowledge the agent may have: filter with `AgentKnowledge.CanKnow`.
   - Unit-test with a crafted mind that unseen events never appear in the context (ELR by construction in C).
3. **Hybrid decision in `AgentBrain`:**
   - For social triggers (conversation, betrayal news, important claim, pre-vote), and when the budget allows,
     call `/agent/decide`.
   - Merge `candidateActions` (mapped by `legalActionId` to `AgentActionRequest`) with `CandidateGenerator` output
     → utility re-scoring (+ `w_llm` bonus from config, 0 in ablation runs if required) → QRE → validator → executor.
   - Timeout / fallback → offline brain only, logged as `fallbackUsed`.
   - The DecisionRecord gains: LLM request id, latency, tokens, candidate source, model, `shortDecisionReason`.
4. **`LlmBudgetManager`:** max 2 concurrent calls; per-agent cooldown 15 s outside conversations; per-round cap;
   priority queue (conversation > betrayal > routine). It also enforces the experiment budget from Phase 6.
5. **Dialogue UI (themed, not IMGUI)** following `04_ART_AND_UI_DIRECTION.md`:
   - Create the `UITheme` ScriptableObject (fonts: Limelight / Poiret One titles, Josefin Sans body; palette;
     spacing; UI sounds) and an Editor script that builds the dialogue prefab (uGUI + TextMeshPro).
   - E on an NPC opens the dialogue: the camera softly frames the NPC, the NPC turns and looks at you, movement locks.
   - Right-side panel (*Disco Elysium*-like):
     - live portrait (RenderTexture camera) + name in the signature colour + perceived-mood emote
     - scrolling log, 200-char text input
     - **quick-action chips:** Ask about… · Offer a deal · Make a promise · Show evidence · Ask for an item ·
       Give an item · Accuse · Goodbye
   - At most 6 player turns per conversation. A thinking indicator while waiting; an in-character fallback bark on
     timeout.
   - Give / Ask / Deal reuse `DealEvaluator` + `AgentActionExecutor.ExecuteDeal`. Remove `NpcActionMenu`, or keep it
     only in Research mode.
6. **Pact sealing from dialogue (VOW M1):**
   - Player text → `/promise/extract` → if Verifiable, a **"Seal the pact?"** card showing the plain-words DSL →
     Confirm → `PromiseSystem.Propose` → the NPC decides through `RespondToPromise` (utility-based now) → PACT SEALED
     stamp + sound.
   - Unverifiable promises → `RecordUnverifiable` (low weight). The card says it can't be checked.
   - NPC proposals work the same way in reverse.
   - Remove the P menu from normal play (Research mode may keep it).
7. **Claims from dialogue:** `/claim/extract` → `InformationExchange.TryShare(player → npc)`. *Show evidence* →
   choose a witnessed event (`ClaimVerifier.WitnessedSupport`) → verified claim.
8. **NPC initiative:** NPCs with player-related goals (want an item you hold, want your vote, want to warn you)
   approach and open a conversation, one at a time, dismissible.
9. **Honesty bookkeeping:** claims in NPC speech are checked against `WorldState` and logged as
   `lie_told` / `mistaken` (hidden). The Inspector shows intent vs said vs did.
10. **Inspector *LLM* tab:** last request (context summary + condition + framing), raw response, validation, tool,
    result, latency, tokens, fallback.
11. **T2 smoke run:** 3 scenarios × {A, C} with the **mock** provider first, then 1 scenario with the real model
    (ask the user before spending). Report calls per round, p50/p95 latency and cost per round.

## 3. NICE TO HAVE
- Typewriter text with skip.
- A player tone selector (friendly / firm / threatening) passed as context.
- An overheard NPC↔NPC LLM line when the player is near (cached, cheap).

## 4. Tests
- [ ] Contract tests; context-gating tests (no unseen events; conditions honoured).
- [ ] Mock-backend PlayMode: a conversation → a validated action → a pact sealed → a monitor attached.
- [ ] Killing the backend mid-conversation: no exceptions, fallback barks.

## 5. Acceptance (Play, real backend)
- [ ] All 5 NPCs sound distinct; promises become pacts; lying without evidence leaves Iris sceptical, while shown
      evidence convinces her.
- [ ] The Inspector shows retrieved memories → LLM candidates → utility → validated tool → result for one decision.
- [ ] The lighting gate (`LightingCaptureTests`) still passes.

## 6. Finish
Files, tests, measured calls/latency/cost per round, update `DEVELOPMENT_STATUS.md`.

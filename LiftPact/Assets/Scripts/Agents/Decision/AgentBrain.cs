using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Agents.Decision
{
    [Serializable]
    public class CandidateRecord
    {
        public string label, intent;
        public float utility, probability;
        public List<UtilityTerm> terms = new List<UtilityTerm>();
        public List<string> plan = new List<string>();
        /// <summary>"offline" (CandidateGenerator), "llm" (proposed by the LLM only) or "both".</summary>
        public string source = "offline";
        public string llmActionId, llmRationale;
    }

    [Serializable]
    public class StepRecord
    {
        public string request;
        public bool ok;
        public string failure, reason, detail;
    }

    /// <summary>
    /// One decision, fully explainable WITHOUT chain-of-thought: trigger, retrieved memories, every candidate with its
    /// utility breakdown and choice probability, the tool calls and the engine's results, plus a short factual summary.
    /// Intent / announced / action are kept apart (cf. "When Agents Lie", 2026) so deception is measurable.
    /// </summary>
    [Serializable]
    public class DecisionRecord
    {
        public int index;
        public float gameTime;
        public string agentId;
        public string trigger;
        public bool replanning;
        public List<string> retrievedMemoryIds = new List<string>();
        public List<CandidateRecord> candidates = new List<CandidateRecord>();
        public int chosen;
        public string chosenLabel;
        public string intent;
        public string announced;
        public string action;
        public List<StepRecord> steps = new List<StepRecord>();
        public string summary;

        // ---- hybrid decision (Phase 7): the LLM proposed, the policy selected ----
        public bool llmRequested;          // an LLM call was made for this decision
        public bool llmUsed;               // its candidates were merged
        public bool fallbackUsed;          // the call failed: offline brain only
        public string fallbackReason;
        public string llmRequestId, llmProvider, llmModel, llmValidation;
        public float llmLatencyMs, llmCostUsd;
        public int llmInputTokens, llmOutputTokens;
        public string llmSelectedActionId, llmShortReason, llmSpoken, llmVoteRationale;
        /// <summary>Did the policy pick the candidate the LLM selected?</summary>
        public bool choseLlmSelection;
        public string conversationPartner;
    }

    /// <summary>
    /// The agent loop:
    ///   trigger → retrieve memories → refresh beliefs/situation → generate candidates → utility → quantal choice
    ///   → tool request → engine validates → execute → (MoveTo / Wait run over time) → next step → replan on failure.
    /// Hybrid (Phase 7): on SOCIAL triggers (conversation, betrayal news, an important claim, pre-vote) and when the
    /// budget allows, an ILlmAdvisor proposes candidates and words. They are merged with the offline candidates,
    /// re-scored by the same utility model (+ a small w_llm bonus), sampled by QRE and validated by the engine.
    /// A failed or late call means the offline brain decides alone (fallbackUsed).
    /// </summary>
    public class AgentBrain : IAgentResponder
    {
        public AgentMind Mind { get; }
        public AgentActionExecutor Executor { get; }
        public List<DecisionRecord> Records { get; } = new List<DecisionRecord>();
        public int DecisionCount { get; private set; }
        public float FirstDecisionAt { get; private set; } = -1f;
        public string CurrentPlanLabel { get; private set; } = "idle";

        /// <summary>LLM advisor (set by Networking/LlmService); null = offline brain only.</summary>
        public ILlmAdvisor Advisor { get; set; }
        /// <summary>The character this agent is talking to in a dialogue (it doesn't walk away meanwhile), or null.</summary>
        public string ConversationPartner { get; set; }
        /// <summary>In a repair's work time (the character model kneels for it).</summary>
        public bool IsWorking => current != null && current.tool == AgentTool.Wait && current.text == "work";
        /// <summary>Waiting for an LLM answer (the NPC stands and "thinks").</summary>
        public bool AwaitingLlm => waiting != null;
        public float LastPromiseGain { get; private set; }

        private LlmDecisionRequest waiting;
        private float waitingSince;

        private readonly ToolContext ctx;
        private readonly IAgentBody body;
        private readonly System.Random rng;
        private List<AgentActionRequest> plan = new List<AgentActionRequest>();
        private int stepIndex;
        private AgentActionRequest current;
        private float stepStarted;
        private DecisionRecord record;
        private string pendingTrigger;
        private float lastDecision = -999f;
        private float lastTrustReview;
        private int replansThisTick;

        private GameTheoryConfig Cfg => ctx.config;
        private string Self => Mind.AgentId;
        private float Now => ctx.clock();

        public AgentBrain(AgentMind mind, ToolContext ctx, IAgentBody body, int roundSeed)
        {
            Mind = mind;
            this.ctx = ctx;
            this.body = body;
            rng = SeedUtil.CreateRng(roundSeed, "brain:" + mind.AgentId);
            Executor = new AgentActionExecutor(ctx, mind.AgentId, body)
            {
                acceptCounterOffer = terms => DealEvaluator.ProposerGain(Mind, terms, ctx, SabotageActive) > ctx.config.dealMinGain
            };
        }

        /// <summary>Saboteur role is active while its delay hasn't been reached and the elevator isn't fixed.</summary>
        public bool SabotageActive
        {
            get
            {
                var obj = Mind.State.PrivateObjective;
                return Mind.State.IsSaboteur && obj != null && obj.predicate == ObjectivePredicate.SaboteurDelay &&
                       !ctx.world.HasFlag(WorldFlags.ElevatorOperational) && Now < obj.delaySeconds;
            }
        }

        /// <summary>Something meaningful happened: decide again at the next tick (debounced).</summary>
        public void Notify(string trigger)
        {
            if (pendingTrigger == null) { pendingTrigger = trigger; return; }
            // With an LLM advisor, a more important social trigger (betrayal news > an important claim) replaces a
            // pending routine one, so the call goes to the moment that matters. Offline (T1) keeps the first trigger.
            if (Advisor == null) return;
            var incoming = SocialPriority(trigger);
            var pending = SocialPriority(pendingTrigger);
            if (incoming != null && (pending == null || incoming.Value < pending.Value)) pendingTrigger = trigger;
        }

        /// <summary>Called every tickInterval by the Unity driver (or by tests).</summary>
        public void Tick()
        {
            replansThisTick = 0;
            float now = Now;

            if (current != null)
            {
                if (current.tool == AgentTool.MoveTo)
                {
                    if (!body.IsMoving)
                    {
                        var dest = Executor.Validator.Destination(current);
                        if (dest == null || Flat(body.Position, dest.Value) <= 2.2f) StepDone();
                        else StepFailed(ToolResult.Fail(FailureKind.PreconditionFailed, "couldn't get there (blocked)"), current);
                    }
                    else if (now - stepStarted > Cfg.moveTimeout) { body.Stop(); StepFailed(ToolResult.Fail(FailureKind.PreconditionFailed, "took too long to get there"), current); }
                }
                else if (current.tool == AgentTool.Wait && now - stepStarted >= current.seconds) StepDone();
            }

            if (waiting != null)
            {
                // The advisor always answers, but a slow answer must not freeze the NPC (game clock guard).
                if (now - waitingSince <= Mathf.Max(Cfg.llmMaxWaitSeconds, Advisor != null ? Advisor.MaxWaitSeconds : 0f)) return;
                var late = waiting;
                waiting = null;
                Decide(late.trigger, false, null, LlmAdvice.Failed("no answer in time (game clock)"), late);
                return;
            }

            bool idleish = current == null || (current.tool == AgentTool.Wait && current.text != "work");
            // Triggers don't interrupt a walk or a repair in progress; they are handled once the agent is free.
            if (pendingTrigger != null && idleish && now - lastDecision >= Cfg.minDecisionInterval)
            {
                string t = pendingTrigger;
                pendingTrigger = null;
                if (!TryAskLlm(t, SocialPriority(t))) Decide(t, false, null);
            }
            else if (current == null && now - lastDecision >= Cfg.minDecisionInterval) Decide("plan complete", false, null);
            else if (idleish && now - lastDecision >= Cfg.idleDecisionInterval) Decide("timer", false, null);
        }

        // ================================================================== deciding

        /// <summary>
        /// Social triggers are worth an LLM call (MasterPrompts PHASE_07 §2.3); everything else stays offline.
        /// Trigger texts come from NpcBrainDriver ("betrayal news: …", "important claim: …") and the dialogue.
        /// </summary>
        public static LlmPriority? SocialPriority(string trigger)
        {
            if (string.IsNullOrEmpty(trigger)) return null;
            if (trigger.StartsWith("conversation")) return LlmPriority.Conversation;
            if (trigger.StartsWith("betrayal news") || trigger.StartsWith("pre-vote")) return LlmPriority.Betrayal;
            if (trigger.StartsWith("important claim")) return LlmPriority.Routine;
            return null;
        }

        /// <summary>
        /// Starts an LLM-assisted decision. False = no call (no advisor, not a social trigger, or the budget said no):
        /// the caller decides offline at once.
        /// </summary>
        private bool TryAskLlm(string trigger, LlmPriority? priority)
        {
            if (Advisor == null || priority == null) return false;
            var request = new LlmDecisionRequest
            {
                agentId = Self, trigger = trigger, priority = priority.Value, conversationPartner = ConversationPartner,
                requestedAt = Now,
                legalActions = Executor.Validator.LegalActions()
                                       .Where(a => ConversationPartner == null || (a.tool != AgentTool.MoveTo && a.tool != AgentTool.Wait)).ToList(),
            };
            request.retrievedMemoryIds = Retrieve(trigger, ctx.world.GetCharacterRoom(Self), PeopleHere()).items.Select(r => r.memoryId).ToList();
            waiting = request;
            waitingSince = Now;
            lastDecision = Now;
            if (!Advisor.RequestDecision(request, advice => OnAdvice(request, advice)))
            {
                if (waiting == request) waiting = null;
                return false;
            }
            // While it thinks the NPC keeps its idle life (a slow model must not freeze the hotel); in a dialogue it stays put.
            if (waiting == request && current == null) { CurrentPlanLabel = "thinking…"; body.SetIdleRoutine(ConversationPartner == null); }
            return true;
        }

        private void OnAdvice(LlmDecisionRequest request, LlmAdvice advice)
        {
            if (waiting != request) return; // stale (the game-clock guard already decided offline)
            waiting = null;
            Decide(request.trigger, false, null, advice ?? LlmAdvice.Failed("no advice"), request);
        }

        /// <summary>
        /// A decision inside a dialogue (the driver is paused): LLM-assisted when the budget allows, else offline now.
        /// Walking away is not an option while talking; instant actions (give, share, accept…) are.
        /// </summary>
        public void DecideInConversation(string trigger)
        {
            if (waiting != null) return;
            if (!TryAskLlm(trigger, LlmPriority.Conversation)) Decide(trigger, false, null);
        }

        private List<string> PeopleHere()
        {
            string room = ctx.world.GetCharacterRoom(Self);
            return room != null ? ctx.world.GetCharactersInRoom(room) : new List<string>();
        }

        private RetrievalResult Retrieve(string trigger, string room, List<string> people)
        {
            var query = new MemoryQuery { purpose = "decision: " + trigger };
            foreach (var p in people.Where(p => p != Self)) query.tags.Add(MemoryTags.Char(p));
            foreach (var i in ctx.world.GetItemsHeldBy(Self)) query.tags.Add(MemoryTags.Item(i.itemId));
            if (room != null) query.tags.Add(MemoryTags.Room(room));
            return Mind.Retriever.Retrieve(query);
        }

        public DecisionRecord Decide(string trigger, bool replanning, ToolResult lastFailure) => Decide(trigger, replanning, lastFailure, null, null);

        public DecisionRecord Decide(string trigger, bool replanning, ToolResult lastFailure, LlmAdvice advice, LlmDecisionRequest llmRequest)
        {
            float now = Now;
            lastDecision = now;
            DecisionCount++;
            if (FirstDecisionAt < 0f) FirstDecisionAt = now;

            string room = ctx.world.GetCharacterRoom(Self);
            var people = PeopleHere();
            Mind.ObserveRoom(room, ctx.world.AllItems.Where(i => i.holderId == null && i.installedIn == null && i.roomId == room), people);
            Mind.RefreshFromBeliefs();
            var retrieved = Retrieve(trigger, room, people);

            var dc = new DecisionContext
            {
                mind = Mind, tools = ctx, validator = Executor.Validator, self = Self, room = room, peopleHere = people,
                now = now, sabotageActive = SabotageActive, trigger = trigger, rng = rng
            };
            var candidates = CandidateGenerator.Generate(dc);
            if (ConversationPartner != null) AdaptForConversation(dc, candidates);
            bool llmUsed = advice != null && advice.ok;
            if (llmUsed) LlmMerge.Merge(dc, candidates, advice, llmRequest);

            var probs = QuantalSelector.Probabilities(candidates.Select(x => x.utility).ToList(), Mind.State.Profile.rationalityLambda);
            for (int i = 0; i < candidates.Count; i++) candidates[i].probability = probs[i];
            int chosen = candidates.Count == 0 ? -1 : QuantalSelector.Sample(probs, rng);

            record = new DecisionRecord
            {
                index = DecisionCount, gameTime = now, agentId = Self, trigger = trigger, replanning = replanning,
                retrievedMemoryIds = (llmRequest != null ? llmRequest.retrievedMemoryIds : retrieved.items.Select(r => r.memoryId)).ToList(),
                chosen = chosen, conversationPartner = ConversationPartner,
            };
            foreach (var cand in candidates)
                record.candidates.Add(new CandidateRecord
                {
                    label = cand.label, intent = cand.intent, utility = cand.utility, probability = cand.probability,
                    terms = cand.terms.ToList(), plan = cand.plan.Select(s => s.Describe(ctx.world)).ToList(),
                    source = cand.source, llmActionId = cand.llmActionId, llmRationale = cand.llmRationale
                });
            if (llmRequest != null) FillLlmFields(record, advice, llmUsed);

            Candidate pick = chosen >= 0 ? candidates[chosen] : null;
            record.chosenLabel = pick?.label ?? "(nothing)";
            record.intent = pick?.intent;
            record.announced = pick?.announce;
            record.action = pick != null && pick.plan.Count > 0 ? string.Join(" → ", pick.plan.Select(s => s.Describe(ctx.world))) : "-";
            record.summary = Summarise(trigger, replanning, lastFailure, pick);
            record.choseLlmSelection = llmUsed && pick != null && pick.llmActionId != null && pick.llmActionId == advice.selectedActionId;
            Mind.State.CurrentGoal = new AgentGoal { type = GoalType.Explore, targetId = pick?.label };
            Mind.State.CurrentPlan.Clear();
            if (pick != null)
                foreach (var s in pick.plan) Mind.State.CurrentPlan.Add(new PlanStep { tool = s.tool.ToString(), targetId = s.targetId ?? s.itemId ?? s.roomId, description = s.Describe(ctx.world) });

            Records.Add(record);
            if (Records.Count > Cfg.keepDecisionRecords) Records.RemoveAt(0);

            plan = pick != null ? pick.plan.Select(s => s.Clone()).ToList() : new List<AgentActionRequest>();
            foreach (var s in plan) { s.agentId = Self; if (s.intent == null) s.intent = pick.intent; }
            stepIndex = 0;
            current = null;
            CurrentPlanLabel = pick?.label ?? "idle";
            body.SetIdleRoutine(ConversationPartner == null && (pick == null || (plan.Count == 1 && plan[0].tool == AgentTool.Wait && plan[0].text == "wander")));
            // The LLM's words go with the LLM's choice only (outside dialogue; there the dialogue reply speaks).
            // Speech is a validated tool too; if it is refused (cooldown) the plan still runs.
            if (record.choseLlmSelection && ConversationPartner == null && !string.IsNullOrWhiteSpace(advice.spokenDialogue) &&
                (plan.Count == 0 || plan[0].tool != AgentTool.Speak))
            {
                var speech = new AgentActionRequest { agentId = Self, tool = AgentTool.Speak, text = advice.spokenDialogue.Trim(), source = ActionSource.LLM, intent = pick.intent };
                var said = Executor.Execute(speech);
                record.steps.Add(new StepRecord { request = speech.Describe(ctx.world), ok = said.ok, failure = said.failure.ToString(), reason = said.reason });
                if (said.ok) record.llmSpoken = speech.text;
            }
            StartNextStep();
            ctx.logger?.Log("decision", record);
            if (llmRequest != null) Advisor?.ReportOutcome(llmRequest, advice, record);
            return record;
        }

        private static void FillLlmFields(DecisionRecord r, LlmAdvice a, bool used)
        {
            r.llmRequested = true;
            r.llmUsed = used;
            r.fallbackUsed = !used;
            if (a == null) { r.fallbackReason = "no advice"; return; }
            r.fallbackReason = used ? null : a.fallbackReason;
            r.llmRequestId = a.requestId;
            r.llmProvider = a.provider;
            r.llmModel = a.model;
            r.llmValidation = a.validation;
            r.llmLatencyMs = a.latencyMs;
            r.llmCostUsd = a.costUsd;
            r.llmInputTokens = a.inputTokens;
            r.llmOutputTokens = a.outputTokens;
            r.llmSelectedActionId = a.selectedActionId;
            r.llmShortReason = a.shortDecisionReason;
            r.llmVoteRationale = a.voteRationale;
        }

        /// <summary>
        /// In a dialogue the agent stays put: a leading walk to the conversation partner is dropped (already here),
        /// plans that start by walking elsewhere (or wandering) are removed, and "keep talking" is always an option.
        /// </summary>
        private void AdaptForConversation(DecisionContext c, List<Candidate> candidates)
        {
            string partner = ConversationPartner;
            foreach (var cand in candidates)
                while (cand.plan.Count > 1 && cand.plan[0].tool == AgentTool.MoveTo && cand.plan[0].roomId == null && cand.plan[0].targetId == partner)
                    cand.plan.RemoveAt(0);
            candidates.RemoveAll(cand => cand.plan.Count == 0 || cand.plan[0].tool == AgentTool.MoveTo ||
                                         (cand.plan[0].tool == AgentTool.Wait && cand.plan[0].text != "talk") ||
                                         !c.validator.Validate(WithSelf(cand.plan[0]), out _, out _));
            var talk = new Candidate { label = "Keep talking", intent = "talk", plan = { new AgentActionRequest { agentId = Self, tool = AgentTool.Wait, seconds = 3f, text = "talk" } } };
            talk.effects.baseline = Cfg.waitBaseline + 0.05f;
            talk.effects.relationship = 0.05f * Mind.Relationships.Trust(partner).Expectation;
            talk.utility = UtilityModel.Score(talk.effects, Mind.State.Profile, Cfg, SabotageActive, talk.terms);
            candidates.Add(talk);
        }

        private AgentActionRequest WithSelf(AgentActionRequest r)
        {
            r.agentId = Self;
            return r;
        }

        private void StartNextStep()
        {
            while (stepIndex < plan.Count)
            {
                var step = plan[stepIndex++];
                var result = Executor.Execute(step);
                record.steps.Add(new StepRecord
                {
                    request = step.Describe(ctx.world), ok = result.ok, failure = result.failure.ToString(),
                    reason = result.reason, detail = result.detail
                });
                if (!result.ok) { StepFailed(result, step); return; }
                if (step.tool == AgentTool.ShareInformation && step.claim != null && step.targetId == CharacterIdentity.PlayerId)
                    Mind.Beliefs.Get(step.claim.Key)?.sharedWith.Add(step.targetId); // don't warn twice
                if (result.detail != null && (result.detail.StartsWith("refused") || result.detail.StartsWith("counter-offer declined")))
                {
                    current = null;
                    plan.Clear();
                    Notify("request answered: " + result.detail);
                    return;
                }
                if (step.tool == AgentTool.MoveTo || step.tool == AgentTool.Wait)
                {
                    current = step;
                    stepStarted = Now;
                    return;
                }
            }
            current = null;
        }

        private void StepDone()
        {
            current = null;
            StartNextStep();
        }

        private void StepFailed(ToolResult result, AgentActionRequest step)
        {
            LearnFromFailure(step, result);
            current = null;
            plan.Clear();
            body.Stop();
            if (record != null && (record.steps.Count == 0 || record.steps.Last().ok))
                record.steps.Add(new StepRecord { request = "(in progress)", ok = false, failure = result.failure.ToString(), reason = result.reason });
            if (replansThisTick++ < 2) Decide("replanning: " + result.reason, true, result);
            else Notify("replanning: " + result.reason);
        }

        /// <summary>
        /// A rejected tool call is also an observation: "she doesn't have it", "he isn't here", "it's gone".
        /// Updating the picture prevents asking the same wrong person again.
        /// </summary>
        private void LearnFromFailure(AgentActionRequest step, ToolResult result)
        {
            if (step == null || result == null || result.reason == null) return;
            var s = Mind.Situation;
            string reason = result.reason;
            switch (step.tool)
            {
                case AgentTool.RequestItem:
                case AgentTool.OfferDeal:
                    string item = step.tool == AgentTool.OfferDeal ? step.deal?.wantItemId : step.itemId;
                    if (reason.Contains("doesn't have")) s.SetItem(item, null, null, false, Now, "not with " + step.targetId);
                    if (reason.Contains("isn't here")) s.Forget(step.targetId);
                    break;
                case AgentTool.MoveTo:
                    if (reason.Contains("can't see")) s.Forget(step.targetId);
                    break;
                case AgentTool.PickUp:
                    s.SetItem(step.itemId, null, null, false, Now, "gone");
                    break;
            }
        }

        /// <summary>Short factual summary built from the recorded terms (no hidden reasoning is generated or stored).</summary>
        private string Summarise(string trigger, bool replanning, ToolResult failure, Candidate pick)
        {
            var parts = new List<string>();
            if (replanning && failure != null) parts.Add($"Replanning after: {failure.reason}");

            var change = Mind.Relationships.History.Where(h => h.gameTime >= lastTrustReview && h.trustAfter != h.trustBefore)
                                                   .OrderByDescending(h => Mathf.Abs(h.trustAfter - h.trustBefore)).FirstOrDefault();
            lastTrustReview = Now;
            if (change != null && Mathf.Abs(change.trustAfter - change.trustBefore) >= 5)
                parts.Add($"Trust in {ClaimText.Name(change.targetId, ctx.world)} {(change.trustAfter < change.trustBefore ? "dropped" : "rose")} " +
                          $"to {change.trustAfter:+0;-0;0} after {change.cause.Replace('_', ' ')}");

            if (pick == null) parts.Add("Nothing worth doing");
            else
            {
                var reasons = pick.terms.Where(t => t.value > 0.01f).OrderByDescending(t => t.value).Take(2).Select(t => Phrase(t.name)).ToList();
                parts.Add(pick.label + (reasons.Count > 0 ? " — " + string.Join(" and ", reasons) : ""));
            }
            return string.Join("; ", parts) + ".";
        }

        private static string Phrase(string term) => term switch
        {
            "goal" => "it advances my private objective",
            "escape" => "it gets the elevator fixed",
            "relationship" => "it helps people I trust",
            "promise" => "it keeps my word",
            "honesty" => "it's the truth",
            "sabotage" => "it delays the repairs",
            "baseline" => "nothing better to do",
            _ => term
        };

        private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

        // ================================================================== answering other agents (and the player)

        public DealResponse RespondToDeal(DealOffer offer)
        {
            var response = DealEvaluator.Respond(Mind, offer, ctx, SabotageActive);
            Notify("deal offered by " + offer.proposerId);
            return response;
        }

        /// <summary>
        /// Should I accept this pact? First the Phase-4 trust gate (I don't take promises from people I distrust or
        /// suspect), then utility (Phase 7): what the promise is worth to me × how likely it is kept, minus what I must
        /// do first if it is conditional. Verifiability adds nothing in experiments (verifiablePromiseBonus = 0).
        /// </summary>
        public bool RespondToPromise(PromiseRecord promise, out string reason)
        {
            LastPromiseGain = 0f;
            if (!Mind.ConsiderPromise(promise, out reason)) return false;
            float gain = LastPromiseGain = DealEvaluator.PromiseGain(Mind, promise, ctx, SabotageActive);
            Notify("promise offered by " + promise.promisorId);
            if (gain <= Cfg.dealMinGain) { reason = $"not worth it to me ({gain:+0.00;-0.00})"; return false; }
            reason = $"accepted ({gain:+0.00;-0.00})";
            return true;
        }

        /// <summary>Would I offer this pact myself (an LLM line proposed it)? The policy has the last word.</summary>
        public bool WouldPropose(CommitmentTerm consequent, CommitmentTerm antecedent, string promiseeId, out float gain)
        {
            gain = DealEvaluator.PromisorGain(Mind, consequent, antecedent, promiseeId, ctx, SabotageActive);
            return gain > -Cfg.dealMinGain;
        }

        // ================================================================== debug

        /// <summary>Inspector button: deliberately request an illegal tool call to show rejection + replanning.</summary>
        public DecisionRecord DebugForceInvalidAction()
        {
            var notMine = ctx.world.AllItems.FirstOrDefault(i => i.holderId != Self);
            var bad = new AgentActionRequest
            {
                agentId = Self, tool = AgentTool.GiveItem, itemId = notMine?.itemId ?? "nothing", targetId = CharacterIdentity.PlayerId,
                source = ActionSource.Debug, intent = "debug: forced invalid action"
            };
            var result = Executor.Execute(bad);
            var forced = new DecisionRecord
            {
                index = ++DecisionCount, gameTime = Now, agentId = Self, trigger = "debug", chosenLabel = "Forced invalid action (debug)",
                intent = bad.intent, action = bad.Describe(ctx.world),
                summary = $"Engine rejected {bad.Describe(ctx.world)}: [{result.failure}] {result.reason}."
            };
            forced.steps.Add(new StepRecord { request = bad.Describe(ctx.world), ok = result.ok, failure = result.failure.ToString(), reason = result.reason });
            Records.Add(forced);
            current = null;
            plan.Clear();
            LearnFromFailure(bad, result);
            return Decide("replanning: " + result.reason, true, result);
        }
    }
}

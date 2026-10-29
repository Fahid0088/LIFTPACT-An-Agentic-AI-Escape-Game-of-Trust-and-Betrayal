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
    }

    /// <summary>
    /// The offline agent loop (no LLM):
    ///   trigger → retrieve memories → refresh beliefs/situation → generate candidates → utility → quantal choice
    ///   → tool request → engine validates → execute → (MoveTo / Wait run over time) → next step → replan on failure.
    /// Phase 7 lets an LLM add candidates and dialogue; selection and validation stay here.
    /// </summary>
    public class AgentBrain : IAgentResponder
    {
        public AgentMind Mind { get; }
        public AgentActionExecutor Executor { get; }
        public List<DecisionRecord> Records { get; } = new List<DecisionRecord>();
        public int DecisionCount { get; private set; }
        public float FirstDecisionAt { get; private set; } = -1f;
        public string CurrentPlanLabel { get; private set; } = "idle";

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
            if (pendingTrigger == null) pendingTrigger = trigger;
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

            bool idleish = current == null || (current.tool == AgentTool.Wait && current.text != "work");
            // Triggers don't interrupt a walk or a repair in progress; they are handled once the agent is free.
            if (pendingTrigger != null && idleish && now - lastDecision >= Cfg.minDecisionInterval)
            {
                string t = pendingTrigger;
                pendingTrigger = null;
                Decide(t, false, null);
            }
            else if (current == null && now - lastDecision >= Cfg.minDecisionInterval) Decide("plan complete", false, null);
            else if (idleish && now - lastDecision >= Cfg.idleDecisionInterval) Decide("timer", false, null);
        }

        // ================================================================== deciding

        public DecisionRecord Decide(string trigger, bool replanning, ToolResult lastFailure)
        {
            float now = Now;
            lastDecision = now;
            DecisionCount++;
            if (FirstDecisionAt < 0f) FirstDecisionAt = now;

            string room = ctx.world.GetCharacterRoom(Self);
            var people = room != null ? ctx.world.GetCharactersInRoom(room) : new List<string>();
            Mind.ObserveRoom(room, ctx.world.AllItems.Where(i => i.holderId == null && i.installedIn == null && i.roomId == room), people);
            Mind.RefreshFromBeliefs();

            var query = new MemoryQuery { purpose = "decision: " + trigger };
            foreach (var p in people.Where(p => p != Self)) query.tags.Add(MemoryTags.Char(p));
            foreach (var i in ctx.world.GetItemsHeldBy(Self)) query.tags.Add(MemoryTags.Item(i.itemId));
            if (room != null) query.tags.Add(MemoryTags.Room(room));
            var retrieved = Mind.Retriever.Retrieve(query);

            var dc = new DecisionContext
            {
                mind = Mind, tools = ctx, validator = Executor.Validator, self = Self, room = room, peopleHere = people,
                now = now, sabotageActive = SabotageActive, trigger = trigger, rng = rng
            };
            var candidates = CandidateGenerator.Generate(dc);
            var probs = QuantalSelector.Probabilities(candidates.Select(x => x.utility).ToList(), Mind.State.Profile.rationalityLambda);
            for (int i = 0; i < candidates.Count; i++) candidates[i].probability = probs[i];
            int chosen = candidates.Count == 0 ? -1 : QuantalSelector.Sample(probs, rng);

            record = new DecisionRecord
            {
                index = DecisionCount, gameTime = now, agentId = Self, trigger = trigger, replanning = replanning,
                retrievedMemoryIds = retrieved.items.Select(r => r.memoryId).ToList(), chosen = chosen,
            };
            foreach (var cand in candidates)
                record.candidates.Add(new CandidateRecord
                {
                    label = cand.label, intent = cand.intent, utility = cand.utility, probability = cand.probability,
                    terms = cand.terms.ToList(), plan = cand.plan.Select(s => s.Describe(ctx.world)).ToList()
                });

            Candidate pick = chosen >= 0 ? candidates[chosen] : null;
            record.chosenLabel = pick?.label ?? "(nothing)";
            record.intent = pick?.intent;
            record.announced = pick?.announce;
            record.action = pick != null && pick.plan.Count > 0 ? string.Join(" → ", pick.plan.Select(s => s.Describe(ctx.world))) : "-";
            record.summary = Summarise(trigger, replanning, lastFailure, pick);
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
            body.SetIdleRoutine(pick == null || (plan.Count == 1 && plan[0].tool == AgentTool.Wait && plan[0].text == "wander"));
            StartNextStep();
            ctx.logger?.Log("decision", record);
            return record;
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

        public bool RespondToPromise(PromiseRecord promise, out string reason) => Mind.ConsiderPromise(promise, out reason);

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

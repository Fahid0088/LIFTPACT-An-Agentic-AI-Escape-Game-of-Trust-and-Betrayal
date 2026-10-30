using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Agents.Decision
{
    /// <summary>
    /// Merges the LLM's candidates (legal action ids) into the offline candidate set, so ONE utility model scores
    /// both and QRE selects:
    ///   * an LLM candidate whose first step equals an offline plan's first step marks that plan "both";
    ///   * otherwise it becomes an "llm" candidate whose effects are estimated from the agent's OWN knowledge
    ///     (item values, trust, beliefs), never from engine truth;
    ///   * the LLM's selected candidate gets +w_llm, its other candidates +w_llm/2 (an explicit, ablatable preference).
    /// Ids that are not in the legal snapshot, or that are no longer valid now, are ignored.
    /// </summary>
    public static class LlmMerge
    {
        public static void Merge(DecisionContext c, List<Candidate> candidates, LlmAdvice advice, LlmDecisionRequest request)
        {
            if (advice == null || request == null) return;
            var cfg = c.tools.config;
            var legal = request.legalActions.Where(a => a.legalActionId != null).ToDictionary(a => a.legalActionId);
            var ordered = advice.candidates.Where(x => x != null && !string.IsNullOrEmpty(x.legalActionId))
                                .OrderByDescending(x => x.legalActionId == advice.selectedActionId).ToList();
            if (!string.IsNullOrEmpty(advice.selectedActionId) && ordered.All(x => x.legalActionId != advice.selectedActionId))
                ordered.Insert(0, new LlmCandidateAdvice { legalActionId = advice.selectedActionId, rationale = advice.shortDecisionReason });

            var seen = new HashSet<string>();
            foreach (var adv in ordered)
            {
                if (!seen.Add(adv.legalActionId) || !legal.TryGetValue(adv.legalActionId, out var snapshot)) continue;
                var step = ToRequest(c, snapshot, advice);
                if (step == null || !c.validator.Validate(step, out _, out _)) continue;
                float bonus = cfg.wLlm * (adv.legalActionId == advice.selectedActionId ? 1f : 0.5f);

                var match = candidates.FirstOrDefault(x => x.plan.Count > 0 && SameStep(x.plan[0], step));
                if (match != null)
                {
                    match.source = "both";
                    match.llmActionId = adv.legalActionId;
                    match.llmRationale = adv.rationale;
                    AddBonus(match, bonus);
                    continue;
                }

                var cand = new Candidate
                {
                    label = "LLM: " + step.Describe(c.tools.world), intent = Intent(advice.intent, step), source = "llm",
                    llmActionId = adv.legalActionId, llmRationale = adv.rationale,
                    announce = step.tool == AgentTool.Speak ? step.text : step.claim != null ? ClaimText.Describe(step.claim, c.tools.world) : null,
                };
                cand.plan.Add(step);
                cand.effects = Estimate(c, step);
                cand.utility = UtilityModel.Score(cand.effects, c.Profile, cfg, c.sabotageActive, cand.terms);
                AddBonus(cand, bonus);
                candidates.Add(cand);
            }
        }

        private static void AddBonus(Candidate cand, float bonus)
        {
            if (Mathf.Abs(bonus) < 1e-5f) return;
            cand.utility += bonus;
            cand.terms.Add(new UtilityTerm { name = "llm", value = bonus });
        }

        /// <summary>The concrete tool call for a legal action id; content (speech, claim) comes from the advice.</summary>
        public static AgentActionRequest ToRequest(DecisionContext c, AgentActionRequest snapshot, LlmAdvice advice)
        {
            var r = snapshot.Clone();
            r.agentId = c.self;
            r.source = ActionSource.LLM;
            switch (r.tool)
            {
                case AgentTool.Speak:
                    if (string.IsNullOrWhiteSpace(advice.spokenDialogue)) return null;
                    r.text = advice.spokenDialogue.Trim();
                    break;
                case AgentTool.ShareInformation:
                {
                    var said = advice.claims.FirstOrDefault(x => x.toCharacterId == r.targetId) ?? advice.claims.FirstOrDefault(x => string.IsNullOrEmpty(x.toCharacterId));
                    if (said == null) return null;
                    var belief = c.mind.Beliefs.Get(said.subjectId, said.predicate, Claim.TakesObject(said.predicate) ? said.objectId : null);
                    bool backed = belief != null && belief.Expectation >= c.mind.TrustConfig.adoptionThreshold;
                    r.claim = backed
                        ? c.mind.Beliefs.MakeClaim(belief)
                        : new Claim
                        {
                            subjectId = said.subjectId, predicate = said.predicate, objectId = Claim.TakesObject(said.predicate) ? said.objectId : null,
                            speakerId = c.self, statedConfidence = 0.7f, assertedOpinion = new Opinion(0.7f, 0f, 0.3f, 0.3f)
                        };
                    // Saying what I don't believe is a lie by our bookkeeping (logged engine-side if it is also false).
                    r.intent = backed ? "inform: (LLM)" : "deceive: unsupported claim (LLM)";
                    break;
                }
            }
            return r;
        }

        private static bool SameStep(AgentActionRequest a, AgentActionRequest b) =>
            a.tool == b.tool && a.targetId == b.targetId && a.itemId == b.itemId && a.roomId == b.roomId && a.promiseId == b.promiseId &&
            (a.tool != AgentTool.ShareInformation || (a.claim != null && b.claim != null && a.claim.Key == b.claim.Key));

        private static string Intent(string llmIntent, AgentActionRequest step) =>
            step.intent ?? (string.IsNullOrEmpty(llmIntent) ? "llm suggestion" : llmIntent.Replace('_', ' '));

        /// <summary>Utility effects of a single legal step, estimated from what the agent knows and values.</summary>
        public static UtilityEffects Estimate(DecisionContext c, AgentActionRequest r)
        {
            var cfg = c.tools.config;
            var world = c.tools.world;
            var e = new UtilityEffects();
            var obj = c.mind.State.PrivateObjective;
            bool ObjectiveItem(string item) => obj != null && obj.predicate == ObjectivePredicate.HoldItemAtEnd && obj.itemId == item;
            bool RepairItem(string item) => DealEvaluator.NeededForRepair(item, c.tools.registry);

            switch (r.tool)
            {
                case AgentTool.OperateInteractable:
                {
                    var entry = c.tools.registry?.OperableEntry(r.targetId);
                    bool door = entry != null && entry.kind == WorldObjectRegistry.Door;
                    e.escape = door ? cfg.escapeFetch : cfg.escapeOperate;
                    if (!door && obj != null && obj.predicate == ObjectivePredicate.CompleteTask && obj.taskId == r.targetId) e.goal = 1f;
                    e.sabotage = -e.escape * 1.5f;
                    break;
                }
                case AgentTool.PickUp:
                    if (RepairItem(r.itemId)) { e.escape = cfg.escapeFetch; e.sabotage = -e.escape; }
                    if (ObjectiveItem(r.itemId)) e.goal = 0.8f;
                    e.baseline = 0.05f;
                    break;
                case AgentTool.GiveItem:
                {
                    float trust = c.mind.Relationships.Trust(r.targetId).Expectation;
                    e.relationship = 0.3f * trust;
                    if (RepairItem(r.itemId)) { e.escape = cfg.groupBenefit; e.sabotage = -0.5f; }
                    if (ObjectiveItem(r.itemId)) e.goal = -0.8f;
                    e.cost = 0.5f * DealEvaluator.PrivateValue(c.mind, r.itemId, c.tools, c.sabotageActive);
                    if (Owes(c, r.targetId, r.itemId)) e.promise = 1f;
                    break;
                }
                case AgentTool.DropItem:
                    e.cost = 0.2f;
                    if (RepairItem(r.itemId)) e.sabotage = c.room != "Lobby" ? 0.5f : 0.1f;
                    if (ObjectiveItem(r.itemId)) e.goal = -0.8f;
                    break;
                case AgentTool.RequestItem:
                    if (RepairItem(r.itemId)) { e.escape = cfg.escapeAsk; e.sabotage = c.sabotageActive ? 0.3f : -e.escape; }
                    if (ObjectiveItem(r.itemId)) e.goal = 0.8f;
                    e.relationship = 0.05f;
                    break;
                case AgentTool.ShareInformation:
                {
                    bool lie = r.intent != null && r.intent.StartsWith("deceive");
                    e.honesty = lie ? -(1f + cfg.lieBaseCatchProbability) : 0.2f;
                    e.relationship = 0.1f * c.mind.Relationships.Trust(r.targetId).Expectation;
                    break;
                }
                case AgentTool.Speak:
                    e.baseline = c.trigger != null && c.trigger.StartsWith("conversation") ? 0.15f : 0.08f;
                    e.relationship = 0.1f * c.mind.Relationships.Trust(CharacterIdentity.PlayerId).Expectation;
                    break;
                case AgentTool.AcceptPromise:
                {
                    var p = c.tools.promises?.Get(r.promiseId);
                    if (p != null) e.goal = DealEvaluator.PromiseGain(c.mind, p, c.tools, c.sabotageActive);
                    break;
                }
                case AgentTool.RejectPromise:
                    e.baseline = 0.02f;
                    break;
                case AgentTool.MoveTo:
                    e.baseline = 0.05f;
                    e.cost = cfg.travelCostPerStep;
                    break;
                case AgentTool.Wait:
                    e.baseline = cfg.waitBaseline;
                    break;
                default:
                    e.baseline = 0.02f;
                    break;
            }
            return e;
        }

        private static bool Owes(DecisionContext c, string to, string item) =>
            c.tools.promises != null && c.tools.promises.All.Any(p => p.status == PromiseStatus.Active && p.promisorId == c.self &&
                (p.consequent.type == CommitmentType.GIVE || p.consequent.type == CommitmentType.RETURN) && p.consequent.itemId == item &&
                (p.promiseeId == to || p.consequent.targetCharacterId == to));
    }
}

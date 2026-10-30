using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Core;

namespace LiftPact.Networking
{
    /// <summary>One LLM-assisted decision as shown in the Inspector's LLM tab (no chain-of-thought exists to show).</summary>
    [Serializable]
    public class LlmTrace
    {
        public float gameTime;
        public string endpoint, trigger, condition, framing, contextSummary, requestJson, rawResponse;
        public string requestId, provider, model, validation, fallbackReason;
        public bool ok, fallback;
        public float clientLatencyMs, backendLatencyMs, costUsd;
        public int inputTokens, outputTokens;
        public string selectedActionId, selectedDescription, shortReason, chosenLabel, spoken;
        public bool choseLlmSelection;
        public List<string> results = new List<string>();
        public int decisionIndex = -1;
    }

    /// <summary>
    /// ILlmAdvisor for one NPC: builds its knowledge-gated context, calls /v1/agent/decide through the budget, maps the
    /// answer to LlmAdvice (legal ids only) and records a trace. The brain still merges, scores, selects and validates.
    /// Claims spoken in an LLM line are delivered as structured claims and audited (truthful / mistaken / lie_told).
    /// </summary>
    public class LlmAdvisor : ILlmAdvisor
    {
        private const int KeepTraces = 12, MaxText = 4000;
        private readonly LlmService service;
        private readonly AgentController agent;

        public List<LlmTrace> Traces { get; } = new List<LlmTrace>();
        public string AgentId => agent.AgentId;
        public float MaxWaitSeconds => service.DecisionWaitSeconds;

        public LlmAdvisor(LlmService service, AgentController agent)
        {
            this.service = service;
            this.agent = agent;
        }

        private ToolContext Tools => agent.GetComponent<NpcBrainDriver>()?.Context;

        public bool RequestDecision(LlmDecisionRequest request, Action<LlmAdvice> onDone)
        {
            var tools = Tools;
            if (!service.Available || tools == null || request.legalActions.Count == 0) return false;
            var session = service.SessionFor(AgentId);
            var ctx = AgentContextBuilder.Build(agent.Mind, tools, request.legalActions, request.retrievedMemoryIds,
                                                service.Transcript(AgentId), session, request.trigger,
                                                service.Config.maxBeliefs, service.Config.maxPromises);
            var trace = NewTrace("decide", request.trigger, session, ctx);
            return service.Enqueue<DecideResponse>("decide", AgentId, request.priority, request.conversationPartner != null, request.trigger,
                ct => service.Client.Decide(ctx, ct), r => r.meta,
                (res, rec) =>
                {
                    Fill(trace, res.raw, rec);
                    var advice = Map(res, rec);
                    trace.selectedActionId = advice.selectedActionId;
                    trace.selectedDescription = ctx.legalActions.FirstOrDefault(a => a.id == advice.selectedActionId)?.description;
                    trace.shortReason = advice.shortDecisionReason;
                    trace.spoken = advice.spokenDialogue;
                    onDone(advice);
                });
        }

        public void ReportOutcome(LlmDecisionRequest request, LlmAdvice advice, DecisionRecord record)
        {
            var trace = Traces.LastOrDefault(t => t.endpoint == "decide" && t.trigger == request.trigger && t.decisionIndex < 0);
            if (trace != null)
            {
                trace.decisionIndex = record.index;
                trace.chosenLabel = record.chosenLabel;
                trace.choseLlmSelection = record.choseLlmSelection;
                trace.results = record.steps.Select(s => $"{(s.ok ? "ok" : s.failure)} {s.request}" + (string.IsNullOrEmpty(s.reason) ? "" : $" — {s.reason}")).ToList();
            }
            RoundManager.Instance?.Logger.Log("llm_decision", new DecisionOutcomeLog
            {
                agentId = AgentId, trigger = request.trigger, requestId = advice?.requestId, llmUsed = record.llmUsed,
                fallbackUsed = record.fallbackUsed, fallbackReason = record.fallbackReason, chosen = record.chosenLabel,
                choseLlmSelection = record.choseLlmSelection, spoken = record.llmSpoken, decisionIndex = record.index,
            });
            if (!string.IsNullOrEmpty(record.llmSpoken) && advice != null) DeliverSpokenClaims(advice, record);
        }

        [Serializable]
        private class DecisionOutcomeLog
        {
            public string agentId, trigger, requestId, fallbackReason, chosen, spoken;
            public bool llmUsed, fallbackUsed, choseLlmSelection;
            public int decisionIndex;
        }

        /// <summary>
        /// Words have consequences: a claim in an LLM line that was actually spoken is delivered to its listener (if they
        /// are in the room) as a structured claim, then audited against the world truth (hidden research log).
        /// </summary>
        private void DeliverSpokenClaims(LlmAdvice advice, DecisionRecord record)
        {
            var tools = Tools;
            if (tools?.exchange == null) return;
            bool sharedByTool = record.steps.Any(s => s.ok && s.request.StartsWith("ShareInformation"));
            if (sharedByTool) return;
            foreach (var c in advice.claims.Take(2))
            {
                var claim = new Claim
                {
                    subjectId = c.subjectId, predicate = c.predicate, objectId = Claim.TakesObject(c.predicate) ? c.objectId : null,
                    speakerId = AgentId, statedConfidence = 0.7f, assertedOpinion = new Opinion(0.7f, 0f, 0.3f, 0.3f),
                };
                string listener = string.IsNullOrEmpty(c.toCharacterId) ? null : c.toCharacterId;
                var delivered = listener != null ? tools.exchange.TryShare(AgentId, listener, claim, out _) : null;
                float belief = agent.Mind.Beliefs.Get(c.subjectId, c.predicate, claim.objectId)?.Expectation ?? 0f;
                tools.exchange.AuditSpeech(AgentId, delivered ?? claim, belief, "decide: " + record.trigger);
            }
        }

        // ------------------------------------------------------------------ mapping

        public static LlmAdvice Map(LlmResult<DecideResponse> res, LlmCallRecord rec)
        {
            LlmAdvice advice;
            if (!res.ok || res.value?.decision == null)
                advice = LlmAdvice.Failed(res.cancelled ? "cancelled" : res.timedOut ? "timeout" : res.error ?? "no answer");
            else if (res.value.meta != null && res.value.meta.fallback)
                advice = LlmAdvice.Failed("backend fallback: " + res.value.meta.fallbackReason);
            else
            {
                var d = res.value.decision;
                advice = new LlmAdvice
                {
                    ok = true, selectedActionId = d.selectedActionId, spokenDialogue = d.spokenDialogue, intent = d.internalIntent,
                    shortDecisionReason = d.shortDecisionReason, confidence = d.confidence, voteRationale = d.voteRationale,
                };
                foreach (var c in d.candidateActions) advice.candidates.Add(new LlmCandidateAdvice { legalActionId = c.legalActionId, rationale = c.rationale });
                foreach (var c in d.claimsMade)
                    if (Enum.TryParse(c.predicate, out ClaimPredicate p) && !string.IsNullOrEmpty(c.subject))
                        advice.claims.Add(new LlmClaimAdvice { subjectId = c.subject, predicate = p, objectId = c.@object, toCharacterId = c.toCharacterId });
            }
            advice.requestId = rec?.requestId;
            advice.provider = rec?.provider;
            advice.model = rec?.model;
            advice.validation = rec?.validation;
            advice.latencyMs = rec?.clientLatencyMs ?? res.latencyMs;
            advice.inputTokens = rec?.inputTokens ?? 0;
            advice.outputTokens = rec?.outputTokens ?? 0;
            advice.costUsd = rec?.costUsd ?? 0f;
            return advice;
        }

        // ------------------------------------------------------------------ traces (dialogue uses them too)

        public LlmTrace NewTrace(string endpoint, string trigger, LlmSession session, AgentContext ctx)
        {
            var t = new LlmTrace
            {
                gameTime = RoundManager.Instance != null ? RoundManager.Instance.GameTime : 0f,
                endpoint = endpoint, trigger = trigger, condition = session.condition, framing = session.promiseFraming,
                contextSummary = ctx == null ? "" :
                    $"{ctx.memories.Count} memories · {ctx.beliefs.Count} beliefs · {ctx.relationships.Count} relations · " +
                    $"{ctx.promises.Count} promises · {ctx.legalActions.Count} legal actions · {ctx.recentDialogue.Count} dialogue lines",
                requestJson = ctx == null ? "" : Truncate(JsonUtility.ToJson(ctx)),
            };
            Traces.Add(t);
            if (Traces.Count > KeepTraces) Traces.RemoveAt(0);
            return t;
        }

        public static void Fill(LlmTrace t, string raw, LlmCallRecord rec)
        {
            t.rawResponse = Truncate(raw ?? rec.error ?? "");
            t.ok = rec.ok;
            t.fallback = rec.fallback || !rec.ok;
            t.fallbackReason = rec.ok ? rec.fallbackReason : rec.error;
            t.requestId = rec.requestId;
            t.provider = rec.provider;
            t.model = rec.model;
            t.validation = rec.validation;
            t.clientLatencyMs = rec.clientLatencyMs;
            t.backendLatencyMs = rec.backendLatencyMs;
            t.inputTokens = rec.inputTokens;
            t.outputTokens = rec.outputTokens;
            t.costUsd = rec.costUsd;
        }

        private static string Truncate(string s) => s == null || s.Length <= MaxText ? s : s.Substring(0, MaxText) + " …";
    }
}

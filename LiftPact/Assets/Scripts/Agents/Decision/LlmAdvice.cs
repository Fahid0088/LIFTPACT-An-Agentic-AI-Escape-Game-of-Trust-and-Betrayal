using System;
using System.Collections.Generic;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;

namespace LiftPact.Agents.Decision
{
    /// <summary>Who gets an LLM call first when the budget is tight (conversation &gt; betrayal &gt; routine).</summary>
    public enum LlmPriority { Conversation = 0, Betrayal = 1, Routine = 2 }

    /// <summary>What the brain asks the LLM for: candidates for one decision, from a snapshot of the legal actions.</summary>
    public class LlmDecisionRequest
    {
        public string agentId;
        public string trigger;
        public LlmPriority priority;
        /// <summary>Conversation partner (the player) when the decision happens inside a dialogue, else null.</summary>
        public string conversationPartner;
        /// <summary>LegalActions() at request time; the LLM may only name these ids.</summary>
        public List<AgentActionRequest> legalActions = new List<AgentActionRequest>();
        public List<string> retrievedMemoryIds = new List<string>();
        public float requestedAt;
    }

    public class LlmCandidateAdvice
    {
        public string legalActionId;
        public string rationale;
    }

    /// <summary>A structured claim the LLM wants to make in speech (subject, predicate, object → listener).</summary>
    public class LlmClaimAdvice
    {
        public string subjectId;
        public ClaimPredicate predicate;
        public string objectId;
        public string toCharacterId;
    }

    /// <summary>
    /// The LLM's proposal for one decision (mapped from /v1/agent/decide). It is ADVICE: the brain merges the
    /// candidates with its own, re-scores them with the utility model, samples with QRE and the engine validates.
    /// </summary>
    public class LlmAdvice
    {
        /// <summary>A usable answer. False on timeout, transport error, budget refusal or backend fallback.</summary>
        public bool ok;
        public string fallbackReason;
        public string requestId, provider, model, validation;
        public float latencyMs;
        public int inputTokens, outputTokens;
        public float costUsd;

        public string selectedActionId;
        public string spokenDialogue;
        public string intent;
        public string shortDecisionReason;
        public float confidence;
        /// <summary>Condition C_M3 only: the LLM's own reason for how it would vote (measured against the engine, RQ4).</summary>
        public string voteRationale;
        public List<LlmCandidateAdvice> candidates = new List<LlmCandidateAdvice>();
        public List<LlmClaimAdvice> claims = new List<LlmClaimAdvice>();

        public static LlmAdvice Failed(string reason) => new LlmAdvice { ok = false, fallbackReason = reason };
    }

    /// <summary>
    /// The brain's only view of the LLM (implemented in Networking/). Agent code never sees HTTP, keys or the
    /// experimental condition; it gets candidates and words, and still selects and validates itself.
    /// </summary>
    public interface ILlmAdvisor
    {
        /// <summary>
        /// Asks for candidates. Returns false when the budget refuses (cooldown, cap, backend offline): the brain then
        /// decides offline at once. When true, onDone is called exactly once, later, with ok or failed advice.
        /// </summary>
        bool RequestDecision(LlmDecisionRequest request, Action<LlmAdvice> onDone);

        /// <summary>How long (seconds) this advisor may take to answer; the brain's game-clock guard waits at least this.</summary>
        float MaxWaitSeconds { get; }

        /// <summary>The decision built from this advice (what was chosen, said and done), for logs and the Inspector.</summary>
        void ReportOutcome(LlmDecisionRequest request, LlmAdvice advice, DecisionRecord record);
    }
}

using System.Collections.Generic;

namespace LiftPact.Agents.Memory
{
    /// <summary>
    /// The knowledge-boundary guarantee: may this agent know about a given WorldEvent?
    /// True only if the event is in its own memories (witnessed / public) or it reached the agent through a claim
    /// it received (Phase 3 registers those). Used by later phases to filter LLM context and by the Epistemic
    /// Leakage Rate metric (Phase 11).
    /// </summary>
    public class AgentKnowledge
    {
        private readonly AgentMemoryManager memory;
        private readonly HashSet<string> eventsLearnedFromClaims = new HashSet<string>();

        public AgentKnowledge(AgentMemoryManager memory)
        {
            this.memory = memory;
        }

        public bool CanKnow(string eventId)
        {
            if (string.IsNullOrEmpty(eventId)) return false;
            return memory.HasMemoryOfEvent(eventId) || eventsLearnedFromClaims.Contains(eventId);
        }

        /// <summary>The event reached this agent through a claim (never true for one it merely perceived).</summary>
        public bool LearnedFromClaim(string eventId) => !string.IsNullOrEmpty(eventId) && eventsLearnedFromClaims.Contains(eventId);

        /// <summary>Phase 3: called when a received claim refers to a concrete event.</summary>
        public void RegisterLearnedFromClaim(string eventId)
        {
            if (!string.IsNullOrEmpty(eventId)) eventsLearnedFromClaims.Add(eventId);
        }
    }
}

using System;
using System.Collections.Generic;
using LiftPact.World;

namespace LiftPact.Agents.Memory
{
    /// <summary>How the agent came to know something. Determines confidence and what it may legitimately say.</summary>
    public enum MemorySource { Witnessed, Public, ToldBy, Inferred }

    /// <summary>G-Memory style tiers: raw episodes vs. distilled insights that link back to their episodes.</summary>
    public enum MemoryTier { Episodic, Insight }

    /// <summary>
    /// One memory belonging to ONE agent. Agents never share memory objects: an NPC knows something only if it
    /// witnessed it, it was public, or (Phase 3) someone told it. Tags + links follow A-Mem (NeurIPS 2025);
    /// supersededBy implements Mem0 / MemoryAgentBench-style consolidation (old facts are kept, marked stale).
    /// </summary>
    [Serializable]
    public class AgentMemory
    {
        public string memoryId;
        public float gameTime;
        public WorldEventType eventType;
        public string actorId;
        public string targetId;
        public string description;

        public MemorySource source;
        public string sourceCharacterId;   // who told me (ToldBy only)
        public float confidence;            // 0..1
        public float importance;            // 0..1
        public float emotionalImpact;       // -1..1
        public bool isPublic;
        public List<string> witnesses = new List<string>();

        public string relatedPromiseId;
        public string relatedEvidenceId;    // item id of evidence
        public string relatedEventId;       // WorldEvent this memory came from

        public List<string> tags = new List<string>();
        public List<string> linkedMemoryIds = new List<string>();
        public MemoryTier tier = MemoryTier.Episodic;
        public string supersededBy;         // memoryId of the newer fact, or empty while active

        /// <summary>Consolidation key, e.g. "holder:elevator_fuse". Memories with the same key describe the same fact.</summary>
        public string factKey;
        public string factValue;

        public bool isLongTerm;
        public bool isArchived;             // evicted from short-term and not important: kept for logs, not retrieved
        public int timesRetrieved;
        public float lastRetrievedAt = -1f;

        public bool IsActive => string.IsNullOrEmpty(supersededBy);
        public bool IsPromiseRelated => !string.IsNullOrEmpty(relatedPromiseId) ||
                                        eventType == WorldEventType.PromiseCreated ||
                                        eventType == WorldEventType.PromiseFulfilled ||
                                        eventType == WorldEventType.PromiseBroken;

        public string SourceLabel => source == MemorySource.ToldBy ? $"ToldBy:{sourceCharacterId}" : source.ToString();
    }
}

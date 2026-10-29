using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Ablations;

namespace LiftPact.Agents.Memory
{
    [Serializable]
    public class MemoryQuery
    {
        public List<string> tags = new List<string>();
        public string purpose = "debug";   // e.g. "player_approach", later "decision:<trigger>"
    }

    /// <summary>One retrieved memory with its full score breakdown (shown in the Agent Inspector).</summary>
    [Serializable]
    public class RetrievedMemory
    {
        public string memoryId;
        public float relevance, importance, recency, relationship, promise;
        public float total;
        public bool superseded;
        [NonSerialized] public AgentMemory memory;
    }

    [Serializable]
    public class RetrievalResult
    {
        public string agentId;
        public float gameTime;
        public MemoryQuery query;
        public List<RetrievedMemory> items = new List<RetrievedMemory>();
        public float bestRelevance;
        public bool abstain;   // LongMemEval-style: nothing relevant enough -> agent should say "I don't know"
    }

    /// <summary>
    /// Deterministic, explainable retrieval (no embeddings in the MVP):
    ///   score = wRel·relevance + wImp·importance + wRec·0.5^(Δt/halfLife) + wRelationship·rel + wPromise·[promise]
    /// Superseded (stale) facts are down-weighted. Ties are broken by memory id, so results are reproducible.
    /// </summary>
    public class MemoryRetriever
    {
        private readonly AgentMemoryManager memory;
        private readonly Func<string, float> relationshipStrength;
        private readonly Func<float> clock;
        private readonly IMemoryHorizon horizon;

        public RetrievalResult LastResult { get; private set; }

        /// <param name="relationshipStrength">0..1 importance of a character to this agent (self/bonded = 1).</param>
        /// <param name="horizon">Which memories are still retrievable (condition A keeps only the last 20 s).</param>
        public MemoryRetriever(AgentMemoryManager memory, Func<string, float> relationshipStrength, Func<float> clock,
                               IMemoryHorizon horizon = null)
        {
            this.memory = memory;
            this.relationshipStrength = relationshipStrength;
            this.clock = clock;
            this.horizon = horizon ?? new UnlimitedHorizon();
        }

        public RetrievalResult Retrieve(MemoryQuery query, bool markRetrieved = true)
        {
            var cfg = memory.Config;
            float now = clock();
            var queryTags = new HashSet<string>(query.tags);

            var scored = new List<RetrievedMemory>();
            foreach (var m in memory.Retrievable)
            {
                if (!horizon.Available(m, now)) continue;
                var r = new RetrievedMemory
                {
                    memoryId = m.memoryId,
                    memory = m,
                    relevance = MemoryTags.WeightedJaccard(queryTags, m.tags),
                    importance = m.importance,
                    recency = Mathf.Pow(0.5f, Mathf.Max(0f, now - m.gameTime) / Mathf.Max(1f, cfg.recencyHalfLife)),
                    relationship = Mathf.Max(Rel(m.actorId), Rel(m.targetId)),
                    promise = m.IsPromiseRelated ? 1f : 0f,
                    superseded = !m.IsActive,
                };
                r.total = cfg.wRelevance * r.relevance + cfg.wImportance * r.importance + cfg.wRecency * r.recency
                        + cfg.wRelationship * r.relationship + cfg.wPromise * r.promise;
                if (r.superseded) r.total *= cfg.supersededPenalty;
                scored.Add(r);
            }

            var top = scored.OrderByDescending(r => r.total)
                            .ThenBy(r => r.memoryId, StringComparer.Ordinal)
                            .Take(cfg.topK).ToList();

            var result = new RetrievalResult
            {
                agentId = memory.AgentId,
                gameTime = now,
                query = query,
                items = top,
                bestRelevance = scored.Count == 0 ? 0f : scored.Max(r => r.relevance),
            };
            result.abstain = result.bestRelevance < cfg.abstainRelevance;

            if (markRetrieved)
            {
                foreach (var r in top)
                {
                    r.memory.timesRetrieved++;
                    r.memory.lastRetrievedAt = now;
                }
                LastResult = result;
            }
            return result;
        }

        private float Rel(string characterId) =>
            string.IsNullOrEmpty(characterId) || relationshipStrength == null ? 0f : Mathf.Clamp01(relationshipStrength(characterId));
    }
}

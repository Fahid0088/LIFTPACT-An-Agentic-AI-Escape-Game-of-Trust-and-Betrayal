using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.World;

namespace LiftPact.Agents.Memory
{
    /// <summary>Result of adding a fact-bearing memory (Mem0-style consolidation operations).</summary>
    public enum ConsolidationOp { Add, Update, Noop }

    /// <summary>
    /// One agent's private memory store.
    /// - Short-term: the most recent N episodic memories (ring buffer view).
    /// - Long-term: important, promise- or evidence-related memories (promoted, never evicted).
    /// - Insights: deterministic tier-2 conclusions that link to their source episodes.
    /// - Archive: unimportant episodes pushed out of short-term. Kept for logs/knowledge checks, not retrieved.
    /// Nothing is ever deleted: history matters for explanations and the research metrics.
    /// </summary>
    public class AgentMemoryManager
    {
        public string AgentId { get; }
        public MemoryConfig Config { get; }

        /// <summary>Raised after a memory is stored (perception, insights, later: claims). Used for logging.</summary>
        public event Action<AgentMemory, ConsolidationOp> MemoryAdded;

        private readonly List<AgentMemory> all = new List<AgentMemory>();
        private readonly List<AgentMemory> shortTerm = new List<AgentMemory>();
        private readonly Dictionary<string, AgentMemory> byId = new Dictionary<string, AgentMemory>();
        private int nextId = 1;

        public IReadOnlyList<AgentMemory> All => all;
        public IReadOnlyList<AgentMemory> ShortTerm => shortTerm;
        public IEnumerable<AgentMemory> LongTerm => all.Where(m => m.isLongTerm && m.tier == MemoryTier.Episodic);
        public IEnumerable<AgentMemory> Insights => all.Where(m => m.tier == MemoryTier.Insight);

        /// <summary>Memories that retrieval may return: short-term, long-term and insights (not archived).</summary>
        public IEnumerable<AgentMemory> Retrievable => all.Where(m => !m.isArchived);

        public int CountAdds { get; private set; }
        public int CountUpdates { get; private set; }
        public int CountNoops { get; private set; }

        public AgentMemoryManager(string agentId, MemoryConfig config)
        {
            AgentId = agentId;
            Config = config;
        }

        public AgentMemory Get(string memoryId) => memoryId != null && byId.TryGetValue(memoryId, out var m) ? m : null;

        public bool HasMemoryOfEvent(string eventId) => all.Any(m => m.relatedEventId == eventId);

        /// <summary>
        /// Stores a memory, applying consolidation, promotion, linking and insight rules.
        /// Returns the stored memory, or the existing one when the operation is a NOOP.
        /// </summary>
        public AgentMemory Add(AgentMemory memory)
        {
            var op = ConsolidationOp.Add;

            // 1. Consolidation: same fact key -> same value is a NOOP, a different value supersedes the old fact.
            if (!string.IsNullOrEmpty(memory.factKey))
            {
                var previous = all.LastOrDefault(m => m.IsActive && m.factKey == memory.factKey);
                if (previous != null)
                {
                    if (previous.factValue == memory.factValue && previous.eventType == memory.eventType)
                    {
                        CountNoops++;
                        MemoryAdded?.Invoke(previous, ConsolidationOp.Noop);
                        return previous;
                    }
                    op = ConsolidationOp.Update;
                    memory.memoryId = NewId();
                    previous.supersededBy = memory.memoryId;
                }
            }

            if (string.IsNullOrEmpty(memory.memoryId)) memory.memoryId = NewId();
            if (op == ConsolidationOp.Update) CountUpdates++; else CountAdds++;

            // 2. Long-term promotion.
            memory.isLongTerm = memory.tier == MemoryTier.Insight ||
                                memory.importance >= Config.longTermThreshold ||
                                memory.IsPromiseRelated ||
                                !string.IsNullOrEmpty(memory.relatedEvidenceId);

            // 3. A-Mem style linking to recent memories that share >= N entity tags (when either side matters).
            LinkToRecent(memory);

            all.Add(memory);
            byId[memory.memoryId] = memory;

            // 4. Short-term ring buffer: evicted unimportant episodes are archived (never deleted).
            if (memory.tier == MemoryTier.Episodic)
            {
                shortTerm.Add(memory);
                while (shortTerm.Count > Config.shortTermCapacity)
                {
                    var evicted = shortTerm[0];
                    shortTerm.RemoveAt(0);
                    if (!evicted.isLongTerm) evicted.isArchived = true;
                }
            }

            MemoryAdded?.Invoke(memory, op);
            return memory;
        }

        private void LinkToRecent(AgentMemory memory)
        {
            var entityTags = memory.tags.Where(MemoryTags.IsEntity).ToList();
            if (entityTags.Count == 0) return;

            foreach (var other in all)
            {
                if (memory.gameTime - other.gameTime > Config.linkWindowSeconds) continue;
                if (other.importance < Config.linkImportanceThreshold && memory.importance < Config.linkImportanceThreshold) continue;
                int shared = other.tags.Count(t => MemoryTags.IsEntity(t) && entityTags.Contains(t));
                if (shared < Config.linkMinSharedTags) continue;
                Link(memory, other);
            }
        }

        public static void Link(AgentMemory a, AgentMemory b)
        {
            if (a == b || string.IsNullOrEmpty(a.memoryId) && string.IsNullOrEmpty(b.memoryId)) return;
            if (!string.IsNullOrEmpty(b.memoryId) && !a.linkedMemoryIds.Contains(b.memoryId)) a.linkedMemoryIds.Add(b.memoryId);
            if (!string.IsNullOrEmpty(a.memoryId) && !b.linkedMemoryIds.Contains(a.memoryId)) b.linkedMemoryIds.Add(a.memoryId);
        }

        /// <summary>Adds or refreshes a tier-2 insight identified by a stable key (e.g. "helpful:npc_marco").</summary>
        public AgentMemory UpsertInsight(string insightKey, string description, string subjectId, float importance,
                                         float gameTime, IEnumerable<AgentMemory> sources, params string[] extraTags)
        {
            var existing = all.FirstOrDefault(m => m.tier == MemoryTier.Insight && m.factKey == "insight:" + insightKey);
            var sourceList = sources.ToList();
            if (existing != null)
            {
                existing.description = description;
                existing.gameTime = gameTime;
                existing.importance = Math.Max(existing.importance, importance);
                foreach (var s in sourceList) LinkIds(existing, s);
                return existing;
            }

            var insight = new AgentMemory
            {
                memoryId = NewId(),
                gameTime = gameTime,
                tier = MemoryTier.Insight,
                source = MemorySource.Inferred,
                actorId = subjectId,
                description = description,
                confidence = 0.8f,
                importance = importance,
                factKey = "insight:" + insightKey,
                factValue = "true",
            };
            insight.tags.Add(MemoryTags.Char(subjectId));
            insight.tags.AddRange(extraTags);
            foreach (var s in sourceList) LinkIds(insight, s);

            insight.isLongTerm = true;
            all.Add(insight);
            byId[insight.memoryId] = insight;
            CountAdds++;
            MemoryAdded?.Invoke(insight, ConsolidationOp.Add);
            return insight;
        }

        private static void LinkIds(AgentMemory insight, AgentMemory source)
        {
            if (!insight.linkedMemoryIds.Contains(source.memoryId)) insight.linkedMemoryIds.Add(source.memoryId);
            if (!source.linkedMemoryIds.Contains(insight.memoryId)) source.linkedMemoryIds.Add(insight.memoryId);
        }

        private string NewId() => $"{AgentId}_m{nextId++:000}";
    }
}

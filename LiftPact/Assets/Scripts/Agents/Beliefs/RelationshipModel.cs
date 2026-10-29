using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Memory;
using LiftPact.World;

namespace LiftPact.Agents.Beliefs
{
    /// <summary>One logged change in how an agent sees another character (needed by the Inspector and Shapley).</summary>
    [Serializable]
    public class TrustChange
    {
        public float gameTime;
        public string observerId;
        public string targetId;
        public float dr, ds;          // trust evidence added
        public float suspicionBefore, suspicionAfter;
        public int trustBefore, trustAfter;
        public string cause;          // e.g. "gave_me_item", "claim_contradicted", "adopted_claim:c_003"
        public string eventId;
        public string memoryId;
        public string claimId;
    }

    /// <summary>
    /// One agent's view of every other character:
    ///  - Trust = Subjective-Logic opinion from positive/negative evidence counts (r, s).
    ///  - Suspicion = 100·P(character works against the group), Bayesian log-odds updated by likelihood ratios.
    ///    Each character is assessed independently (the agent does not know whether a saboteur exists).
    /// Evidence only arrives through the agent's own memories or claims it received (witness-gated).
    /// </summary>
    public class RelationshipModel
    {
        public class Entry
        {
            public string characterId;
            public float r, s;
            public float suspicionLogOdds;
            public readonly List<TrustChange> recent = new List<TrustChange>();

            public float Suspicion01 => 1f / (1f + Mathf.Exp(-suspicionLogOdds));
        }

        public event Action<TrustChange> Changed;

        private readonly string selfId;
        private readonly AgentState self;
        private readonly TrustConfig config;
        private readonly Func<float> clock;
        private readonly ITrustCalculus calculus;
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private readonly List<TrustChange> history = new List<TrustChange>();

        public IReadOnlyList<TrustChange> History => history;
        public IEnumerable<Entry> Entries => entries.Values;
        public TrustConfig Config => config;

        /// <param name="calculus">How evidence becomes a trust opinion (Subjective Logic, or scalar in the M2 ablation).</param>
        public RelationshipModel(AgentState self, TrustConfig config, Func<float> clock, ITrustCalculus calculus = null)
        {
            this.self = self;
            selfId = self.AgentId;
            this.config = config;
            this.clock = clock;
            this.calculus = calculus ?? new SubjectiveLogicTrust();

            // Prior: cautious stranger + authored/seeded bias (positive bias → r, negative → s).
            foreach (var kv in self.InitialTrustBias)
            {
                var e = GetOrCreate(kv.Key);
                float evidence = Mathf.Abs(kv.Value) * config.biasToEvidence;
                if (kv.Value >= 0) e.r += evidence; else e.s += evidence;
            }
        }

        private Entry GetOrCreate(string id)
        {
            if (entries.TryGetValue(id, out var e)) return e;
            float p = config.priorSuspicion;
            e = new Entry { characterId = id, r = config.priorPositive, s = config.priorNegative,
                            suspicionLogOdds = Mathf.Log(p / (1f - p)) };
            entries[id] = e;
            return e;
        }

        public Entry Get(string id) => string.IsNullOrEmpty(id) ? null : GetOrCreate(id);

        /// <summary>Trust opinion toward a character. I fully trust myself.</summary>
        public Opinion Trust(string id)
        {
            if (id == selfId) return new Opinion(1f, 0f, 0f);
            var e = GetOrCreate(id);
            return calculus.FromEvidence(e.r, e.s);
        }

        public int TrustScore(string id) => Trust(id).TrustScore;
        public float Suspicion(string id) => id == selfId ? 0f : 100f * GetOrCreate(id).Suspicion01;

        /// <summary>Adds trust evidence (r good, s bad) and records why.</summary>
        public void AddEvidence(string targetId, float dr, float ds, string cause, string eventId = null,
                                string memoryId = null, string claimId = null)
        {
            if (string.IsNullOrEmpty(targetId) || targetId == selfId || (dr == 0f && ds == 0f)) return;
            var e = GetOrCreate(targetId);
            int before = calculus.FromEvidence(e.r, e.s).TrustScore;
            e.r += Mathf.Max(0f, dr);
            e.s += Mathf.Max(0f, ds);
            Record(e, new TrustChange
            {
                dr = dr, ds = ds, cause = cause, eventId = eventId, memoryId = memoryId, claimId = claimId,
                trustBefore = before, trustAfter = calculus.FromEvidence(e.r, e.s).TrustScore,
                suspicionBefore = 100f * e.Suspicion01, suspicionAfter = 100f * e.Suspicion01
            });
        }

        /// <summary>Bayesian suspicion update: odds *= LR^weight (weight = claim confidence for hearsay, 1 for direct).</summary>
        public void AddSuspicionEvidence(string targetId, SuspicionEvidence kind, float weight, string cause,
                                         string eventId = null, string memoryId = null, string claimId = null)
        {
            if (string.IsNullOrEmpty(targetId) || targetId == selfId || weight <= 0f) return;
            var e = GetOrCreate(targetId);
            float before = 100f * e.Suspicion01;
            e.suspicionLogOdds += weight * Mathf.Log(config.GetLikelihoodRatio(kind));
            int trust = calculus.FromEvidence(e.r, e.s).TrustScore;
            Record(e, new TrustChange
            {
                cause = cause + ":" + kind, eventId = eventId, memoryId = memoryId, claimId = claimId,
                trustBefore = trust, trustAfter = trust, suspicionBefore = before, suspicionAfter = 100f * e.Suspicion01
            });
        }

        private void Record(Entry e, TrustChange change)
        {
            change.gameTime = clock();
            change.observerId = selfId;
            change.targetId = e.characterId;
            history.Add(change);
            e.recent.Add(change);
            if (e.recent.Count > 5) e.recent.RemoveAt(0);
            Changed?.Invoke(change);
        }

        // ------------------------------------------------------------------ rules: what I saw → how I see people

        /// <summary>Applies trust/suspicion rules to a newly stored memory (witnessed or public events only).</summary>
        public void ApplyMemory(AgentMemory m)
        {
            if (m.source == MemorySource.ToldBy) return; // second-hand effects are applied by BeliefSystem on adoption
            string actor = m.actorId, target = m.targetId, bonded = self.Profile.bondedCharacterId;

            switch (m.eventType)
            {
                case WorldEventType.ItemGiven:
                    if (target == selfId)
                    {
                        AddEvidence(actor, config.gaveMeItem, 0f, "gave_me_item", m.relatedEventId, m.memoryId);
                        var obj = self.PrivateObjective;
                        if (obj != null && obj.predicate == ObjectivePredicate.HoldItemAtEnd && m.tags.Contains(MemoryTags.Item(obj.itemId)))
                            AddEvidence(actor, config.helpedMyObjective, 0f, "helped_my_objective", m.relatedEventId, m.memoryId);
                    }
                    else if (!string.IsNullOrEmpty(bonded) && target == bonded)
                        AddEvidence(actor, config.gaveMeItem * config.gaveBondedFactor, 0f, "gave_bonded_item", m.relatedEventId, m.memoryId);
                    AddSuspicionEvidence(actor, SuspicionEvidence.GaveKeyItemAway, 1f, "gave_item_away", m.relatedEventId, m.memoryId);
                    break;

                case WorldEventType.RepairCompleted:
                    AddEvidence(actor, config.completedRepair, 0f, "completed_repair", m.relatedEventId, m.memoryId);
                    AddSuspicionEvidence(actor, SuspicionEvidence.CompletedRepair, 1f, "completed_repair", m.relatedEventId, m.memoryId);
                    break;

                case WorldEventType.PromiseFulfilled:
                    AddEvidence(actor, target == selfId ? config.promiseFulfilled : config.promiseFulfilled * 0.3f, 0f,
                                "promise_fulfilled", m.relatedEventId, m.memoryId);
                    break;

                case WorldEventType.PromiseBroken:
                    if (target == selfId)
                        AddEvidence(actor, 0f, config.promiseBroken * (1f + self.Profile.loyalty), "promise_broken_to_me", m.relatedEventId, m.memoryId);
                    else
                        AddEvidence(actor, 0f, config.witnessedBetrayalOfOther, "witnessed_betrayal", m.relatedEventId, m.memoryId);
                    break;

                case WorldEventType.PromiseExpired:
                    if (target == selfId)
                        AddEvidence(actor, 0f, config.promiseBroken * (1f + self.Profile.loyalty) * config.promiseExpiredFactor,
                                    "promise_expired_to_me", m.relatedEventId, m.memoryId);
                    else
                        AddEvidence(actor, 0f, config.witnessedBetrayalOfOther * config.promiseExpiredFactor, "witnessed_expired_promise",
                                    m.relatedEventId, m.memoryId);
                    break;

                // PromiseImpossible / PromiseCancelled: nobody is to blame (still remembered and logged).

                case WorldEventType.LieDetected:
                    AddEvidence(actor, 0f, config.caughtLying, "caught_lying", m.relatedEventId, m.memoryId);
                    AddSuspicionEvidence(actor, SuspicionEvidence.CaughtLying, 1f, "caught_lying", m.relatedEventId, m.memoryId);
                    break;

                case WorldEventType.NPCAccused:
                    // Accusations are judged in Phase 8; for now an accusation against me costs the accuser trust.
                    if (target == selfId) AddEvidence(actor, 0f, config.accusedMeFalsely, "accused_me", m.relatedEventId, m.memoryId);
                    break;
            }

            if (m.tier == MemoryTier.Insight && m.factKey != null && m.factKey.StartsWith("insight:hoarding:"))
                AddSuspicionEvidence(m.actorId, SuspicionEvidence.HoardingKeyItems, 1f, "insight_hoarding", null, m.memoryId);
        }

        /// <summary>Characters ordered by how much they matter to me (for the Inspector).</summary>
        public IEnumerable<Entry> ByImportance() => entries.Values.OrderByDescending(e => Mathf.Abs(Trust(e.characterId).TrustScore) + Suspicion(e.characterId));
    }
}

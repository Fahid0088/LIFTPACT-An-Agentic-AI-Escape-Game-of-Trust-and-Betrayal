using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.World;

namespace LiftPact.Agents.Decision
{
    /// <summary>One term of the support utility (Phase 8 computes Shapley values over these).</summary>
    [Serializable]
    public class SupportTerm
    {
        public string name;
        public float value;
    }

    /// <summary>
    /// PROVISIONAL support utility S_i(c) for the final vote (03_GAME_THEORY_DESIGN.md §3), used as the
    /// "BVS proxy" until Phase 8 implements the real vote. Only the agent's own knowledge goes in:
    ///   S = α·trust(c) + Σ verdicts of c's promises to me that I know of + γ·help I saw − δ·betrayals of others I believe
    ///       − ε·P(c is the saboteur)
    /// Seat rivalry and objective alignment are left out until Phase 8. Support iff S ≥ θ_i (profile.voteThreshold).
    /// </summary>
    public static class VoteEstimator
    {
        public const float Alpha = 0.5f;        // trust (−1..1)
        public const float BetaKept = 0.3f;     // each kept promise to me
        public const float BetaBroken = 0.6f;   // each broken promise to me (expired counts 0.6 of this)
        public const float Gamma = 0.1f;        // each help I witnessed (gift to me, repair)
        public const float Delta = 0.3f;        // each adopted belief that c broke a promise to someone else
        public const float Epsilon = 0.5f;      // suspicion (0..1)

        public static float Support(AgentMind mind, string candidateId, List<SupportTerm> terms = null)
        {
            string self = mind.AgentId;
            float total = 0f;
            void Term(string name, float v)
            {
                if (Mathf.Abs(v) < 1e-5f) return;
                total += v;
                terms?.Add(new SupportTerm { name = name, value = v });
            }

            Term("trust", Alpha * mind.Relationships.TrustScore(candidateId) / 100f);

            var mine = mind.Memory.All.Where(m => m.tier == MemoryTier.Episodic && m.source != MemorySource.ToldBy && m.actorId == candidateId).ToList();
            int kept = mine.Count(m => m.eventType == WorldEventType.PromiseFulfilled && m.targetId == self);
            int broken = mine.Count(m => m.eventType == WorldEventType.PromiseBroken && m.targetId == self);
            int expired = mine.Count(m => m.eventType == WorldEventType.PromiseExpired && m.targetId == self);
            Term("promises_kept", BetaKept * kept);
            Term("promises_broken", -BetaBroken * (broken + 0.6f * expired));

            int help = mine.Count(m => (m.eventType == WorldEventType.ItemGiven && m.targetId == self) || m.eventType == WorldEventType.RepairCompleted);
            Term("help_seen", Gamma * help);

            int harm = mind.Beliefs.All.Count(b => b.subjectId == candidateId && b.predicate == ClaimPredicate.Broke &&
                                                   b.Expectation >= mind.TrustConfig.adoptionThreshold &&
                                                   !mine.Any(m => m.eventType == WorldEventType.PromiseBroken && m.targetId == self &&
                                                                  m.relatedPromiseId == b.objectId));
            Term("betrayals_of_others", -Delta * harm);

            Term("suspicion", -Epsilon * mind.Relationships.Suspicion(candidateId) / 100f);
            return total;
        }

        public static bool WouldSupport(AgentMind mind, string candidateId) =>
            Support(mind, candidateId) >= mind.State.Profile.voteThreshold;
    }
}

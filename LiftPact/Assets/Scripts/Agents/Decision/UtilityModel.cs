using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiftPact.Agents.Decision
{
    /// <summary>What a candidate action would do, in the utility model's units (estimated by the CandidateGenerator).</summary>
    [Serializable]
    public class UtilityEffects
    {
        public float goal;          // progress on my private objective
        public float escape;        // progress toward the elevator (public good)
        public float relationship;  // Σ trust(j)·benefit_j — helping people I care about
        public float risk;          // chance of being seen / losing something (0..1)
        public float honesty;       // +truthful, −lie·(1 + P(caught))
        public float promise;       // +1 keeps one of my promises, −1 breaks one
        public float sabotage;      // saboteur only: delays the repairs
        public float cost;          // effort (travel steps)
        public float baseline;      // constant appeal of low-effort options (wander, wait, chat)
    }

    [Serializable]
    public class UtilityTerm
    {
        public string name;
        public float value;
    }

    /// <summary>
    /// U_i(a) from the design doc §3, with a per-term breakdown (shown in the Inspector, used for summaries and,
    /// in Phase 8, for Shapley attribution). Personality enters through the agent's own profile parameters.
    /// </summary>
    public static class UtilityModel
    {
        public static float Score(UtilityEffects e, AgentProfile p, GameTheoryConfig c, bool sabotageActive, List<UtilityTerm> terms = null)
        {
            float total = 0f;
            void Term(string name, float v)
            {
                if (Mathf.Abs(v) < 1e-5f) return;
                total += v;
                terms?.Add(new UtilityTerm { name = name, value = v });
            }

            Term("goal", c.wGoal * e.goal);
            Term("escape", c.wEscape * e.escape);
            Term("relationship", c.wRelationship * e.relationship);
            Term("risk", -c.wRisk * e.risk * (1f - p.riskTolerance));
            Term("honesty", c.wHonest * e.honesty * p.truthfulness);
            Term("promise", c.wPromise * e.promise * (0.5f + p.loyalty));
            if (sabotageActive) Term("sabotage", c.wSabotage * e.sabotage);
            Term("cost", -c.wCost * e.cost);
            Term("baseline", e.baseline);
            return total;
        }
    }

    /// <summary>
    /// Logit quantal response (McKelvey & Palfrey 1995): P(a) = exp(λ·U(a)) / Σ exp(λ·U(a')).
    /// High λ = near-rational (picks the best), λ = 0 = uniform. Sampled with the agent's seeded RNG.
    /// </summary>
    public static class QuantalSelector
    {
        public static float[] Probabilities(IReadOnlyList<float> utilities, float lambda)
        {
            var p = new float[utilities.Count];
            if (utilities.Count == 0) return p;
            float max = float.MinValue;
            foreach (var u in utilities) max = Mathf.Max(max, u);
            double sum = 0;
            for (int i = 0; i < p.Length; i++)
            {
                p[i] = (float)Math.Exp(lambda * (utilities[i] - max)); // shift by max for numerical stability
                sum += p[i];
            }
            for (int i = 0; i < p.Length; i++) p[i] = (float)(p[i] / sum);
            return p;
        }

        public static int Sample(IReadOnlyList<float> probabilities, System.Random rng)
        {
            double roll = rng.NextDouble();
            for (int i = 0; i < probabilities.Count; i++)
            {
                roll -= probabilities[i];
                if (roll < 0) return i;
            }
            return probabilities.Count - 1;
        }
    }
}

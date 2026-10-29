using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents;

namespace LiftPact.Core
{
    [Serializable]
    public class RelationshipSeed
    {
        public string characterId;
        public int trustBias;
    }

    [Serializable]
    public class AgentSetup
    {
        public string agentId;
        public string objectiveId;
        public string objectiveDescription;
        public bool isSaboteur;
        public List<RelationshipSeed> relationships = new List<RelationshipSeed>();

        [NonSerialized] public ObjectiveDefinition objective;
    }

    /// <summary>Everything randomized at round start. Serialized to logs/round_&lt;seed&gt;_setup.json.</summary>
    [Serializable]
    public class RoundSetupResult
    {
        public int seed;
        public bool saboteurEnabled;
        public string saboteurId; // empty when there is no saboteur
        public List<AgentSetup> agents = new List<AgentSetup>();

        public AgentSetup ForAgent(string agentId) => agents.FirstOrDefault(a => a.agentId == agentId);
    }

    /// <summary>
    /// Pure, deterministic round initialization: saboteur, private objectives, initial relationships.
    /// Uses its own sub-seed and processes agents sorted by id, so the result depends ONLY on
    /// (seed, config, cast) — not on scene order or on other systems' use of randomness.
    /// </summary>
    public static class RoundSetup
    {
        public static RoundSetupResult Run(int seed, RoundConfig config, IReadOnlyList<AgentProfile> cast,
                                           IEnumerable<string> otherCharacterIds = null)
        {
            var rng = SeedUtil.CreateRng(seed, "round_setup");
            var profiles = cast.Where(p => p != null).OrderBy(p => p.agentId, StringComparer.Ordinal).ToList();
            bool saboteurEnabled = config != null && config.enableSaboteur;
            int jitter = config != null ? config.relationshipJitter : 0;

            var result = new RoundSetupResult { seed = seed, saboteurEnabled = saboteurEnabled, saboteurId = "" };

            // 1. Saboteur (hidden role)
            var eligible = profiles.Where(p => p.saboteurEligible).ToList();
            if (saboteurEnabled && eligible.Count > 0)
                result.saboteurId = eligible[rng.Next(eligible.Count)].agentId;

            // 2. Private objectives
            foreach (var p in profiles)
            {
                var setup = new AgentSetup { agentId = p.agentId, isSaboteur = p.agentId == result.saboteurId };
                ObjectiveDefinition objective = null;
                if (setup.isSaboteur && config != null && config.saboteurObjective != null)
                    objective = config.saboteurObjective;
                else if (p.privateObjectivePool != null && p.privateObjectivePool.Length > 0)
                    objective = p.privateObjectivePool[rng.Next(p.privateObjectivePool.Length)];

                setup.objective = objective;
                setup.objectiveId = objective != null ? objective.objectiveId : "";
                setup.objectiveDescription = objective != null ? objective.description : "";
                result.agents.Add(setup);
            }

            // 3. Initial relationships = authored bias + seeded jitter, toward every other character.
            var everyone = profiles.Select(p => p.agentId)
                                   .Concat(otherCharacterIds ?? Enumerable.Empty<string>())
                                   .Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();
            foreach (var p in profiles)
            {
                var setup = result.ForAgent(p.agentId);
                foreach (var other in everyone)
                {
                    if (other == p.agentId) continue;
                    int bias = p.GetInitialBias(other) + (jitter > 0 ? rng.Next(-jitter, jitter + 1) : 0);
                    setup.relationships.Add(new RelationshipSeed { characterId = other, trustBias = Math.Max(-100, Math.Min(100, bias)) });
                }
            }
            return result;
        }
    }
}

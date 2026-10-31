using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Experiments
{
    /// <summary>What a scenario changes at round start (logged as cat "scenario").</summary>
    [Serializable]
    public class ScenarioRecord
    {
        public string scarcity;
        public string sharedDemandItem;
        public List<string> sharedDemandAgents = new List<string>();
        public List<string> startingItems = new List<string>();   // "itemId>holderId"
    }

    /// <summary>
    /// Scarcity as an EXPERIMENTAL FACTOR (MasterPrompts/01 §4 "Contention scenarios"). Low = the Phase-5 game.
    /// High adds three designer-made levers, reported as such:
    ///   1. selling: NPCs may offer items they can't use yet for a vote promise (GameTheoryConfig.enableSelling);
    ///   2. shared demand: two NPCs get HoldItemAtEnd objectives on the same item (the Security Keycard);
    ///   3. a starting item: the Elevator Fuse starts in the scripted player's pocket (Honest / Betrayer personas) or
    ///      in a seeded NPC's pocket (NPC-only rounds).
    /// All choices use their own SeedUtil stream, so the same seed gives the same scenario.
    /// </summary>
    public static class ScenarioSetup
    {
        public const string SharedDemandItem = "security_keycard";
        public const string StartingItem = "elevator_fuse";

        /// <summary>Runs inside RoundManager.Awake, right after RoundSetup (before agents read their objectives).</summary>
        public static ScenarioRecord ApplyObjectives(RoundSetupResult setup, ExperimentSettings s)
        {
            var record = new ScenarioRecord { scarcity = s.scarcity.ToString() };
            if (s.scarcity != Scarcity.High) return record;

            var rng = SeedUtil.CreateRng(setup.seed, "scenario:shared_demand");
            var pool = setup.agents.Where(a => !a.isSaboteur).OrderBy(a => a.agentId, StringComparer.Ordinal).ToList();
            record.sharedDemandItem = SharedDemandItem;
            for (int i = 0; i < 2 && pool.Count > 0; i++)
            {
                var a = pool[rng.Next(pool.Count)];
                pool.Remove(a);
                var obj = ScriptableObject.CreateInstance<ObjectiveDefinition>();
                obj.name = obj.objectiveId = "obj_scarce_" + SharedDemandItem;
                obj.predicate = ObjectivePredicate.HoldItemAtEnd;
                obj.itemId = SharedDemandItem;
                obj.description = "Keep the Security Keycard when we get out. It opens more than one door for me.";
                a.objective = obj;
                a.objectiveId = obj.objectiveId;
                a.objectiveDescription = obj.description;
                record.sharedDemandAgents.Add(a.agentId);
            }
            return record;
        }

        /// <summary>Who starts with which item (applied once every item and character is registered).</summary>
        public static List<(string itemId, string holderId)> StartingItems(RoundSetupResult setup, ExperimentSettings s)
        {
            var list = new List<(string, string)>();
            if (!string.IsNullOrEmpty(s.scenarioId))
            {
                // A scenario says who holds what. "item>$x" = a seeded non-saboteur NPC; the script binds $x to it later.
                var script = ScenarioLibrary.Load(s.scenarioId);
                var rng = SeedUtil.CreateRng(setup.seed, "scenario:script_items");
                var pool = setup.agents.Where(a => !a.isSaboteur).OrderBy(a => a.agentId, StringComparer.Ordinal).ToList();
                foreach (var entry in script?.startingItems ?? new List<string>())
                {
                    var parts = entry.Split('>');
                    if (parts.Length == 1) list.Add((parts[0], CharacterIdentity.PlayerId));
                    else if (pool.Count > 0)
                    {
                        var who = pool[rng.Next(pool.Count)];
                        pool.Remove(who);
                        list.Add((parts[0], who.agentId));
                    }
                }
                return list;
            }
            if (s.scarcity != Scarcity.High) return list;
            if (s.persona == PersonaKind.Betrayer || s.persona == PersonaKind.Honest)
                list.Add((StartingItem, CharacterIdentity.PlayerId));
            else
            {
                var rng = SeedUtil.CreateRng(setup.seed, "scenario:starting_item");
                var pool = setup.agents.Where(a => !a.isSaboteur).OrderBy(a => a.agentId, StringComparer.Ordinal).ToList();
                if (pool.Count > 0) list.Add((StartingItem, pool[rng.Next(pool.Count)].agentId));
            }
            return list;
        }
    }
}

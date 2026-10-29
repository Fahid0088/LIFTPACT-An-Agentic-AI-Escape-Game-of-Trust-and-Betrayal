using System.Collections.Generic;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Agents
{
    public enum GoalType { Explore, GoToRoom, FindItem, HelpRepair, TalkTo, Wait }

    public class AgentGoal
    {
        public GoalType type = GoalType.Explore;
        public string targetId; // room, item, task or character id depending on type

        public override string ToString() => targetId == null ? type.ToString() : $"{type}({targetId})";
    }

    public class PlanStep
    {
        public string tool;        // later: one of the legal agent tools (MoveTo, GiveItem, ...)
        public string targetId;
        public string description;

        public override string ToString() => description;
    }

    /// <summary>
    /// The runtime mind-state of one NPC. Plain C# so it is easy to test, log and show in the Agent Inspector.
    /// Inventory is deliberately NOT stored here: it is always read from the authoritative WorldState.
    /// Memory, beliefs and trust opinions are added in Phases 2-3.
    /// </summary>
    public class AgentState
    {
        public AgentProfile Profile { get; }
        public string AgentId => Profile.agentId;

        public ObjectiveDefinition PrivateObjective { get; }
        public bool IsSaboteur { get; }   // hidden role: never shown to the player outside debug views

        public AgentGoal CurrentGoal { get; set; } = new AgentGoal();
        public List<PlanStep> CurrentPlan { get; } = new List<PlanStep>();

        /// <summary>Initial trust bias toward each character (authored + seeded jitter). Phase 3 turns this into opinions.</summary>
        public Dictionary<string, int> InitialTrustBias { get; } = new Dictionary<string, int>();

        public AgentState(AgentProfile profile, AgentSetup setup)
        {
            Profile = profile;
            if (setup == null) return;
            PrivateObjective = setup.objective;
            IsSaboteur = setup.isSaboteur;
            foreach (var r in setup.relationships) InitialTrustBias[r.characterId] = r.trustBias;
        }

        public List<WorldState.ItemRecord> GetInventory(WorldState world) => world.GetItemsHeldBy(AgentId);

        public void SetSinglePlanStep(string tool, string targetId, string description)
        {
            CurrentPlan.Clear();
            CurrentPlan.Add(new PlanStep { tool = tool, targetId = targetId, description = description });
        }
    }
}

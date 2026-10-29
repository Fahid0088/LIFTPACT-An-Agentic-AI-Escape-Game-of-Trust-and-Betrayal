using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Private objectives are decided by engine predicates, never by the LLM.</summary>
    public class ObjectiveEvaluatorTests
    {
        private WorldEventBus bus;
        private WorldState world;
        private ObjectiveDefinition objective;

        [SetUp]
        public void SetUp()
        {
            bus = new WorldEventBus(() => 100f);
            world = new WorldState(bus);
            world.RegisterCharacter("npc_marco", "Marco");
            world.RegisterCharacter("player", "You");
            objective = ScriptableObject.CreateInstance<ObjectiveDefinition>();
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(objective);

        [Test]
        public void CompleteTask_RequireSelf_FailsIfSomeoneElseDidIt()
        {
            objective.predicate = ObjectivePredicate.CompleteTask;
            objective.taskId = "restore_power";
            objective.requireSelf = true;
            Assert.AreEqual(ObjectiveStatus.Pending, Eval("npc_marco"));
            world.CompleteRepair("player", "restore_power", "Power", "Generator");
            Assert.AreEqual(ObjectiveStatus.Failed, Eval("npc_marco"));
        }

        [Test]
        public void EscapeWith_UsesEscapedSet()
        {
            objective.predicate = ObjectivePredicate.EscapeWith;
            objective.characterId = "npc_iris";
            Assert.AreEqual(ObjectiveStatus.Pending, Eval("npc_tomas"));
            Assert.AreEqual(ObjectiveStatus.Succeeded, Eval("npc_tomas", new[] { "npc_iris" }));
            Assert.AreEqual(ObjectiveStatus.Failed, Eval("npc_tomas", new[] { "npc_tomas" }));
        }

        [Test]
        public void SaboteurDelay_SucceedsWhenElevatorLate()
        {
            objective.predicate = ObjectivePredicate.SaboteurDelay;
            objective.delaySeconds = 50f;
            world.MarkElevatorOperational(); // happens at t=100 (bus clock)
            Assert.AreEqual(ObjectiveStatus.Succeeded, Eval("npc_kade"));
        }

        private ObjectiveStatus Eval(string agentId, string[] escaped = null) =>
            ObjectiveEvaluator.Evaluate(objective, agentId, world, bus.History, 100f, escaped);
    }
}

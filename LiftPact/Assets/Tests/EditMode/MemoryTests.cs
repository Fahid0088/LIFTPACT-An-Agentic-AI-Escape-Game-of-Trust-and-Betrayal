using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Memory;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 2: witness-gated memory (VOW Mechanism 2), consolidation, retrieval, insights, archive.
    /// Uses the real WorldState/WorldEventBus and the real perception code, without a scene.
    /// </summary>
    public class MemoryTests
    {
        private class Npc
        {
            public AgentState state;
            public AgentMemoryManager memory;
            public AgentPerception perception;
            public AgentKnowledge knowledge;
            public MemoryRetriever retriever;
        }

        private float clock;
        private WorldEventBus bus;
        private WorldState world;
        private MemoryConfig config;
        private readonly List<Object> created = new List<Object>();
        private Npc marco, iris, kade;

        [SetUp]
        public void SetUp()
        {
            clock = 10f;
            bus = new WorldEventBus(() => clock);
            world = new WorldState(bus);
            config = MemoryConfig.CreateRuntimeDefault();
            created.Add(config);

            world.RegisterCharacter("player", "You");
            world.RegisterItem("elevator_fuse", "Elevator Fuse", false, "Storage");
            world.RegisterItem("torn_guest_note", "Torn Guest Note", true, "Lobby");
            marco = MakeNpc("npc_marco", "Marco Reyes");
            iris = MakeNpc("npc_iris", "Dr. Iris Chen");
            kade = MakeNpc("npc_kade", "Kade Mercer");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) Object.DestroyImmediate(o);
            created.Clear();
        }

        private Npc MakeNpc(string id, string name)
        {
            var profile = ScriptableObject.CreateInstance<AgentProfile>();
            profile.agentId = id;
            profile.displayName = name;
            created.Add(profile);
            world.RegisterCharacter(id, name);

            var npc = new Npc { state = new AgentState(profile, null), memory = new AgentMemoryManager(id, config) };
            npc.perception = new AgentPerception(npc.state, world, npc.memory);
            npc.knowledge = new AgentKnowledge(npc.memory);
            npc.retriever = new MemoryRetriever(npc.memory, c => c == "player" ? 0.6f : 0f, () => clock);
            bus.OnEvent += e => npc.perception.Perceive(e);
            return npc;
        }

        private WorldEvent LastOfType(WorldEventType t) => bus.History.Last(e => e.type == t);

        // ------------------------------------------------------------------ knowledge boundary

        [Test]
        public void EventInAnotherRoom_IsNotRemembered()
        {
            world.SetCharacterRoom("npc_marco", "Storage");
            world.SetCharacterRoom("npc_iris", "Lobby");
            world.SetCharacterRoom("player", "Storage");
            Assert.IsTrue(world.TryPickUpItem("player", "elevator_fuse", out _));
            var pickup = LastOfType(WorldEventType.ItemPickedUp);

            var marcoMemory = marco.memory.All.Single(m => m.relatedEventId == pickup.eventId);
            StringAssert.StartsWith("I saw You pick up the Elevator Fuse", marcoMemory.description);
            Assert.AreEqual(MemorySource.Witnessed, marcoMemory.source);
            Assert.IsTrue(marco.knowledge.CanKnow(pickup.eventId));

            Assert.IsFalse(iris.memory.All.Any(m => m.relatedEventId == pickup.eventId), "Iris was not there");
            Assert.IsFalse(iris.knowledge.CanKnow(pickup.eventId));
        }

        [Test]
        public void PublicEvent_IsStoredByEveryone()
        {
            world.SetCharacterRoom("npc_marco", "Storage");
            world.SetCharacterRoom("npc_iris", "Lobby");
            world.CompleteRepair("player", "restore_power", "Restore generator power", "Generator");
            var repair = LastOfType(WorldEventType.RepairCompleted);
            foreach (var npc in new[] { marco, iris, kade })
            {
                var m = npc.memory.All.Single(x => x.relatedEventId == repair.eventId);
                Assert.AreEqual(MemorySource.Public, m.source);
                CollectionAssert.Contains(m.tags, "task:restore_power");
            }
        }

        // ------------------------------------------------------------------ consolidation

        [Test]
        public void ItemHolderChanges_LatestFactActive_OlderSuperseded()
        {
            foreach (var id in new[] { "player", "npc_marco", "npc_iris", "npc_kade" }) world.SetCharacterRoom(id, "Storage");
            world.TryPickUpItem("player", "elevator_fuse", out _);
            clock = 20f; world.TryGiveItem("player", "npc_marco", "elevator_fuse", out _);
            clock = 30f; world.TryGiveItem("npc_marco", "npc_iris", "elevator_fuse", out _);

            var facts = kade.memory.All.Where(m => m.factKey == "holder:elevator_fuse").ToList();
            Assert.AreEqual(3, facts.Count);
            var active = facts.Where(m => m.IsActive).ToList();
            Assert.AreEqual(1, active.Count);
            Assert.AreEqual("npc_iris", active[0].factValue);
            Assert.AreEqual(2, kade.memory.CountUpdates);

            // Retrieval ranks the current fact above the stale ones.
            var result = kade.retriever.Retrieve(new MemoryQuery { tags = { "item:elevator_fuse" } });
            var firstFact = result.items.First(i => i.memory.factKey == "holder:elevator_fuse");
            Assert.AreEqual(active[0].memoryId, firstFact.memoryId);
        }

        // ------------------------------------------------------------------ retrieval

        private AgentMemory Craft(AgentMemoryManager mem, float t, float importance, params string[] tags)
        {
            var m = new AgentMemory { gameTime = t, importance = importance, description = string.Join(",", tags) };
            m.tags.AddRange(tags);
            return mem.Add(m);
        }

        [Test]
        public void Retrieval_IsDeterministic_RanksRelevantFirst_AndAbstains()
        {
            var mem = new AgentMemoryManager("npc_test", config);
            var retriever = new MemoryRetriever(mem, c => 0f, () => 100f);
            var target = Craft(mem, 90f, 0.5f, "char:player", "item:elevator_fuse", "event:ItemGiven");
            Craft(mem, 95f, 0.9f, "char:npc_kade", "room:Lounge", "event:RoomEntered");
            Craft(mem, 50f, 0.4f, "item:elevator_fuse", "room:Storage");
            Craft(mem, 99f, 0.2f, "char:npc_vivian", "item:security_keycard");

            var query = new MemoryQuery { tags = { "char:player", "item:elevator_fuse" } };
            var a = retriever.Retrieve(query);
            var b = retriever.Retrieve(query);
            Assert.AreEqual(target.memoryId, a.items[0].memoryId);
            CollectionAssert.AreEqual(a.items.Select(i => i.memoryId), b.items.Select(i => i.memoryId));
            Assert.IsFalse(a.abstain);
            Assert.Greater(a.items[0].relevance, 0.5f);

            var unrelated = retriever.Retrieve(new MemoryQuery { tags = { "item:crowbar", "char:nobody" } });
            Assert.IsTrue(unrelated.abstain, "nothing relevant: the agent should say it doesn't know");
        }

        // ------------------------------------------------------------------ insights, archive, policy

        [Test]
        public void TwoGifts_CreateHelpfulInsight_LinkedToSources()
        {
            world.RegisterItem("maintenance_key", "Maintenance Key", false, "Storage");
            foreach (var id in new[] { "player", "npc_marco" }) world.SetCharacterRoom(id, "Storage");
            world.TryPickUpItem("player", "elevator_fuse", out _);
            world.TryPickUpItem("player", "maintenance_key", out _);
            world.TryGiveItem("player", "npc_marco", "elevator_fuse", out _);
            world.TryGiveItem("player", "npc_marco", "maintenance_key", out _);

            var insight = marco.memory.Insights.SingleOrDefault(m => m.factKey == "insight:helpful:player");
            Assert.IsNotNull(insight);
            Assert.AreEqual(2, insight.linkedMemoryIds.Count);
            Assert.AreEqual(MemorySource.Inferred, insight.source);
            Assert.IsNotNull(marco.memory.Insights.SingleOrDefault(m => m.factKey == "insight:hoarding:player"),
                             "picking up two key items is also noticed");
        }

        [Test]
        public void ShortTermOverflow_ArchivesUnimportant_KeepsImportant()
        {
            config.shortTermCapacity = 3;
            var mem = new AgentMemoryManager("npc_test", config);
            var important = Craft(mem, 1f, 0.9f, "char:player");
            for (int i = 0; i < 4; i++) Craft(mem, 2f + i, 0.1f, "room:Lobby");

            Assert.AreEqual(5, mem.All.Count, "nothing is deleted");
            Assert.AreEqual(3, mem.ShortTerm.Count);
            Assert.IsFalse(important.isArchived, "long-term memories are never archived");
            Assert.AreEqual(1, mem.All.Count(m => m.isArchived));
            Assert.AreEqual(4, mem.Retrievable.Count());
        }

        [Test]
        public void RoomEntry_RememberedOnlyForWatchedRooms()
        {
            world.SetCharacterRoom("npc_marco", "Lobby");
            world.SetCharacterRoom("player", "Lobby");
            Assert.IsFalse(marco.memory.All.Any(m => m.eventType == WorldEventType.RoomEntered && m.actorId == "player"));

            world.SetCharacterRoom("npc_marco", "Storage");
            world.SetCharacterRoom("player", "Storage");
            Assert.IsTrue(marco.memory.All.Any(m => m.eventType == WorldEventType.RoomEntered && m.actorId == "player"));
            Assert.IsFalse(marco.memory.All.Any(m => m.eventType == WorldEventType.RoomEntered && m.actorId == "npc_marco"),
                           "agents don't store their own movements");
        }

        [Test]
        public void Evidence_IsLongTerm_AndTagged()
        {
            world.SetCharacterRoom("npc_iris", "Lobby");
            world.SetCharacterRoom("player", "Lobby");
            world.TryPickUpItem("player", "torn_guest_note", out _);
            var evidence = iris.memory.All.Single(m => m.eventType == WorldEventType.EvidenceDiscovered);
            Assert.IsTrue(evidence.isLongTerm);
            Assert.AreEqual("torn_guest_note", evidence.relatedEvidenceId);
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 5B: each VOW ablation runs through the REAL code path (PromiseSystem, AgentPerception / AgentMind,
    /// RelationshipModel / BeliefSystem, MemoryRetriever) with the strategy swapped in.
    /// </summary>
    public class AblationTests
    {
        private const string Player = CharacterIdentity.PlayerId, Fuse = "elevator_fuse";
        private float clock;
        private WorldEventBus bus;
        private WorldState world;
        private InformationExchange exchange;
        private TrustConfig trust;
        private MemoryConfig memoryConfig;
        private readonly List<Object> created = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            clock = 10f;
            bus = new WorldEventBus(() => clock);
            world = new WorldState(bus);
            exchange = new InformationExchange(world, bus, null, () => "");
            trust = TrustConfig.CreateRuntimeDefault();
            memoryConfig = MemoryConfig.CreateRuntimeDefault();
            created.Add(trust);
            created.Add(memoryConfig);
            world.RegisterCharacter(Player, "You");
            world.RegisterItem(Fuse, "Elevator Fuse", false, "Storage");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) Object.DestroyImmediate(o);
            created.Clear();
            Experiment.Current = null;
        }

        private AgentMind AddNpc(string id, AblationProfile ablations)
        {
            var profile = ScriptableObject.CreateInstance<AgentProfile>();
            profile.agentId = id;
            profile.displayName = id;
            created.Add(profile);
            world.RegisterCharacter(id, id);
            var mind = new AgentMind(new AgentState(profile, null), world, exchange, memoryConfig, trust, () => clock, ablations);
            bus.OnEvent += mind.HandleEvent;
            return mind;
        }

        /// <summary>Promise the fuse to Marco (Iris watching), then give it to Iris instead.</summary>
        private (PromiseRecord p, PromiseSystem system) BreakAPromise(IPromiseMonitoring monitoring)
        {
            var promises = new PromiseSystem(world, bus, exchange, null, () => clock, monitoring);
            AddNpc("npc_marco", null);
            AddNpc("npc_iris", null);
            foreach (var id in new[] { Player, "npc_marco", "npc_iris" }) world.SetCharacterRoom(id, "Storage");
            Assert.IsTrue(world.TryPickUpItem(Player, Fuse, out var r0), r0);
            var p = promises.Propose(Player, "npc_marco", CommitmentTerm.Give(Fuse, Deadline.AtTime(60f)), null, null, PromiseSource.PlayerUI, out var r1);
            Assert.IsTrue(promises.Accept(p.promiseId, "npc_marco", out r1), r1);
            Assert.IsTrue(world.TryGiveItem(Player, "npc_iris", Fuse, out var r2), r2);
            clock = 100f;
            promises.Tick(clock);
            promises.FinalizeRound();
            return (p, promises);
        }

        private int VerdictEvents() => bus.History.Count(e => PromiseSystem.IsPromiseEvent(e.type) && e.type != WorldEventType.PromiseCreated);

        [Test]
        public void M1_Monitored_PublishesTheBrokenVerdict()
        {
            var (p, _) = BreakAPromise(new MonitoredPromises());
            Assert.AreEqual(PromiseStatus.Broken, p.status);
            Assert.Greater(VerdictEvents(), 0);
        }

        [Test]
        public void M1_RecordOnly_RemembersThePromise_ButEmitsNoVerdicts()
        {
            var (p, system) = BreakAPromise(new RecordOnlyPromises());
            Assert.AreEqual(PromiseStatus.Active, p.status, "no monitor, so nobody ever rules on it");
            Assert.IsFalse(system.IsMonitored(p));
            Assert.AreEqual(0, VerdictEvents());
            Assert.AreEqual(1, bus.History.Count(e => e.type == WorldEventType.PromiseCreated), "the pact itself still happens");
            StringAssert.Contains("record only", p.monitorState);
        }

        [Test]
        public void M2_GlobalPerception_StoresEventsFromOtherRooms()
        {
            var gated = AddNpc("npc_iris", AblationProfile.Full);
            var global = AddNpc("npc_tomas", new AblationProfile { perception = new GlobalGate() });
            world.SetCharacterRoom("npc_iris", "Lobby");
            world.SetCharacterRoom("npc_tomas", "Lobby");
            world.SetCharacterRoom(Player, "Storage");
            Assert.IsTrue(world.TryPickUpItem(Player, Fuse, out var r), r);
            var pickup = bus.History.Last(e => e.type == WorldEventType.ItemPickedUp);

            Assert.IsFalse(gated.Memory.All.Any(m => m.relatedEventId == pickup.eventId), "witness gate: not seen, not remembered");
            Assert.IsFalse(gated.Knowledge.CanKnow(pickup.eventId));
            Assert.IsTrue(global.Memory.All.Any(m => m.relatedEventId == pickup.eventId), "global memory: knows it anyway");
            Assert.IsNotNull(global.Beliefs.Get(Player, ClaimPredicate.Holds, Fuse));
        }

        [Test]
        public void M2_ScalarTrust_HasNoUncertainty_AndKeepsTheSameExpectation()
        {
            var sl = AddNpc("npc_iris", AblationProfile.Full);
            var scalar = AddNpc("npc_tomas", new AblationProfile { trust = new ScalarTrust() });
            sl.Relationships.AddEvidence(Player, 2f, 1f, "test");
            scalar.Relationships.AddEvidence(Player, 2f, 1f, "test");

            Assert.Greater(sl.Relationships.Trust(Player).u, 0.1f);
            Assert.AreEqual(0f, scalar.Relationships.Trust(Player).u, 1e-6f);
            Assert.AreEqual(sl.Relationships.Trust(Player).Expectation, scalar.Relationships.Trust(Player).Expectation, 1e-5f);

            var calc = new ScalarTrust();
            var t = calc.FromEvidence(3f, 1f);
            var rumour = new Opinion(0.8f, 0f, 0.2f, 0.3f);
            Assert.AreEqual(t.Expectation * rumour.Expectation, calc.Discount(t, rumour).Expectation, 1e-5f, "discount = product of expectations");
            Assert.AreEqual(0f, calc.Discount(t, rumour).u, 1e-6f);
            var a = new Opinion(0.6f, 0.4f, 0f); var b = new Opinion(0.2f, 0.8f, 0f);
            Assert.AreEqual(0.4f, calc.Fuse(a, b).Expectation, 1e-5f, "fusion = average");
        }

        [Test]
        public void M2_ScalarTrust_TwoIndependentRumoursNoLongerCorroborate()
        {
            // Under Subjective Logic two independent moderately trusted sources reach adoption; averaging never does.
            float Run(AblationProfile profile, string listenerId)
            {
                var listener = AddNpc(listenerId, profile);
                foreach (var s in new[] { "npc_a" + listenerId, "npc_b" + listenerId })
                {
                    world.RegisterCharacter(s, s);
                    listener.Relationships.AddEvidence(s, 3f, 0f, "friend");
                    world.SetCharacterRoom(s, "Lobby");
                }
                world.SetCharacterRoom(listenerId, "Lobby");
                foreach (var s in new[] { "npc_a" + listenerId, "npc_b" + listenerId })
                    exchange.TryShare(s, listenerId, new Claim { subjectId = Player, predicate = ClaimPredicate.IsSaboteur, statedConfidence = 0.9f,
                                                                 assertedOpinion = new Opinion(0.9f, 0f, 0.1f, 0.3f) }, out _);
                foreach (var s in new[] { "npc_a" + listenerId, "npc_b" + listenerId }) world.SetCharacterRoom(s, "Storage");
                return listener.Beliefs.Get(Player, ClaimPredicate.IsSaboteur, null).Expectation;
            }

            float sl = Run(AblationProfile.Full, "npc_iris");
            float scalar = Run(new AblationProfile { trust = new ScalarTrust() }, "npc_tomas");
            Assert.Greater(sl, scalar, "SL fusion of independent sources is stronger than averaging");
        }

        [Test]
        public void ConditionA_OnlyTheLast20SecondsAreRetrievable()
        {
            var a = AddNpc("npc_iris", Experiment.AblationsFor(Condition.A));
            world.SetCharacterRoom("npc_iris", "Storage");
            world.SetCharacterRoom(Player, "Storage");
            Assert.IsTrue(world.TryPickUpItem(Player, Fuse, out var r), r);
            var query = new MemoryQuery();
            query.tags.Add(MemoryTags.Item(Fuse));
            Assert.IsTrue(a.Retriever.Retrieve(query).items.Any());
            clock += 25f;
            Assert.IsFalse(a.Retriever.Retrieve(query).items.Any(), "older than 20 s: gone from retrieval");
            Assert.IsTrue(a.Memory.All.Any(), "...but the store itself is unchanged");
        }

        [Test]
        public void Conditions_MapToTheDocumentedStrategies()
        {
            Assert.IsInstanceOf<MonitoredPromises>(Experiment.AblationsFor(Condition.C).promises);
            Assert.IsInstanceOf<RecordOnlyPromises>(Experiment.AblationsFor(Condition.C_M1).promises);
            Assert.IsInstanceOf<WitnessGate>(Experiment.AblationsFor(Condition.C_M1).perception);
            Assert.IsInstanceOf<SubjectiveLogicTrust>(Experiment.AblationsFor(Condition.C_M1).trust);
            Assert.IsInstanceOf<GlobalGate>(Experiment.AblationsFor(Condition.C_M2).perception);
            Assert.IsInstanceOf<ScalarTrust>(Experiment.AblationsFor(Condition.C_M2).trust);
            Assert.IsInstanceOf<MonitoredPromises>(Experiment.AblationsFor(Condition.C_M2).promises);
            var a = Experiment.AblationsFor(Condition.A);
            Assert.IsInstanceOf<RecordOnlyPromises>(a.promises);
            Assert.IsInstanceOf<ScalarTrust>(a.trust);
            Assert.IsInstanceOf<ShortTermHorizon>(a.memoryHorizon);
            var b = Experiment.AblationsFor(Condition.B);
            Assert.IsInstanceOf<RecordOnlyPromises>(b.promises);
            Assert.IsInstanceOf<WitnessGate>(b.perception);
            Assert.IsInstanceOf<ScalarTrust>(b.trust);
            Assert.IsInstanceOf<UnlimitedHorizon>(b.memoryHorizon);
        }
    }
}

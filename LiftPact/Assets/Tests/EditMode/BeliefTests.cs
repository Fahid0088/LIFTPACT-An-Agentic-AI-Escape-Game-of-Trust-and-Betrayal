using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 3: beliefs from claims (VOW Mechanism 2) using the real AgentMind wiring and the engine's
    /// InformationExchange, without a scene.
    /// </summary>
    public class BeliefTests
    {
        private const string Player = CharacterIdentity.PlayerId;
        private float clock;
        private WorldEventBus bus;
        private WorldState world;
        private InformationExchange exchange;
        private TrustConfig trust;
        private MemoryConfig memoryConfig;
        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<string, AgentMind> minds = new Dictionary<string, AgentMind>();

        [SetUp]
        public void SetUp()
        {
            clock = 10f;
            bus = new WorldEventBus(() => clock);
            world = new WorldState(bus);
            exchange = new InformationExchange(world, bus, null, () => "npc_kade");
            trust = TrustConfig.CreateRuntimeDefault();
            memoryConfig = MemoryConfig.CreateRuntimeDefault();
            created.Add(trust);
            created.Add(memoryConfig);

            world.RegisterCharacter(Player, "You");
            world.RegisterItem("elevator_fuse", "Elevator Fuse", false, "Storage");
            world.RegisterItem("security_keycard", "Security Keycard", false, "Storage");
            foreach (var (id, name) in new[] { ("npc_marco", "Marco Reyes"), ("npc_iris", "Dr. Iris Chen"),
                                               ("npc_vivian", "Vivian Sloane"), ("npc_tomas", "Tomas Brandt"), ("npc_kade", "Kade Mercer") })
                AddNpc(id, name);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) Object.DestroyImmediate(o);
            created.Clear();
            minds.Clear();
        }

        private void AddNpc(string id, string name)
        {
            var profile = ScriptableObject.CreateInstance<AgentProfile>();
            profile.agentId = id;
            profile.displayName = name;
            created.Add(profile);
            world.RegisterCharacter(id, name);
            var mind = new AgentMind(new AgentState(profile, null), world, exchange, memoryConfig, trust, () => clock);
            bus.OnEvent += mind.HandleEvent;
            minds[id] = mind;
        }

        private AgentMind M(string id) => minds[id];
        private void Place(string room, params string[] ids) { foreach (var id in ids) world.SetCharacterRoom(id, room); }

        private Claim Tell(string speaker, string listener, string subject, ClaimPredicate p, string obj,
                           float confidence = 0.9f, string proofEventId = null)
        {
            var draft = new Claim
            {
                subjectId = subject, predicate = p, objectId = obj, statedConfidence = confidence,
                assertedOpinion = new Opinion(confidence, 0f, 1f - confidence, trust.claimBaseRate),
                originEvidenceEventId = proofEventId, evidencePresented = proofEventId != null
            };
            var claim = exchange.TryShare(speaker, listener, draft, out var reason);
            Assert.IsNotNull(claim, reason);
            return claim;
        }

        private Belief BeliefOf(string agent, string subject, ClaimPredicate p, string obj) => M(agent).Beliefs.Get(subject, p, obj);

        // ------------------------------------------------------------------ discounting + fusion

        [Test]
        public void RumourFromDistrustedSource_IsNotAdopted()
        {
            Place("Lobby", "npc_iris", "npc_kade");
            M("npc_iris").Relationships.AddEvidence("npc_kade", 0f, 3.17f, "test_setup"); // trust E ≈ 0.3
            Assert.AreEqual(0.3f, M("npc_iris").Relationships.Trust("npc_kade").Expectation, 0.01f);

            Tell("npc_kade", "npc_iris", "npc_vivian", ClaimPredicate.Stole, "elevator_fuse");
            var b = BeliefOf("npc_iris", "npc_vivian", ClaimPredicate.Stole, "elevator_fuse");
            Assert.Less(b.Expectation, trust.adoptionThreshold);
            Assert.IsFalse(b.adopted);
            Assert.Greater(b.opinion.u, 0.8f, "a distrusted source leaves me mostly uncertain");
        }

        [Test]
        public void TwoIndependentTrustedSources_AreAdopted()
        {
            Place("Lobby", "npc_iris", "npc_marco");
            Place("Lounge", "npc_tomas");
            M("npc_iris").Relationships.AddEvidence("npc_marco", 1f, 0f, "test_setup");
            M("npc_iris").Relationships.AddEvidence("npc_tomas", 1f, 0f, "test_setup");

            Tell("npc_marco", "npc_iris", "npc_vivian", ClaimPredicate.Stole, "security_keycard");
            var b = BeliefOf("npc_iris", "npc_vivian", ClaimPredicate.Stole, "security_keycard");
            Assert.Less(b.Expectation, trust.adoptionThreshold, "one moderately trusted source is not enough");

            Place("Lobby", "npc_tomas");
            Tell("npc_tomas", "npc_iris", "npc_vivian", ClaimPredicate.Stole, "security_keycard");
            Assert.GreaterOrEqual(b.Expectation, trust.adoptionThreshold, "two independent sources corroborate");
            Assert.IsTrue(b.adopted);
            Assert.IsTrue(M("npc_iris").Memory.All.Any(m => m.source == MemorySource.ToldBy && m.tags.Contains("char:npc_vivian")),
                          "adoption creates a ToldBy memory");
        }

        [Test]
        public void SameOriginTwice_IsNotDoubleCounted()
        {
            Place("Lobby", Player, "npc_iris");
            Tell(Player, "npc_iris", "npc_kade", ClaimPredicate.Stole, "elevator_fuse");
            float first = BeliefOf("npc_iris", "npc_kade", ClaimPredicate.Stole, "elevator_fuse").Expectation;
            Tell(Player, "npc_iris", "npc_kade", ClaimPredicate.Stole, "elevator_fuse");
            Assert.AreEqual(first, BeliefOf("npc_iris", "npc_kade", ClaimPredicate.Stole, "elevator_fuse").Expectation, 1e-5f);
        }

        // ------------------------------------------------------------------ verification against own evidence

        [Test]
        public void EyewitnessContradiction_RejectsClaim_AndRaisesSuspicionOfSpeaker()
        {
            Place("Storage", "npc_iris", "npc_kade", "npc_marco");
            world.TryPickUpItem("npc_kade", "elevator_fuse", out _);
            world.TryGiveItem("npc_kade", "npc_marco", "elevator_fuse", out _); // Iris saw Kade hand it over

            Place("Storage", "npc_vivian");
            int trustBefore = M("npc_iris").Relationships.TrustScore("npc_vivian");
            var claim = Tell("npc_vivian", "npc_iris", "npc_kade", ClaimPredicate.Holds, "elevator_fuse");

            var b = BeliefOf("npc_iris", "npc_kade", ClaimPredicate.Holds, "elevator_fuse");
            Assert.Less(b.Expectation, 0.2f, "Iris keeps what she saw");
            CollectionAssert.Contains(b.contradictingEvidence, claim.claimId);
            Assert.Less(M("npc_iris").Relationships.TrustScore("npc_vivian"), trustBefore);
            Assert.IsTrue(M("npc_iris").Relationships.History.Any(h => h.cause == "claim_contradicted" && h.claimId == claim.claimId));
            Assert.IsFalse(claim.engineTruth, "engine truth: Marco has the fuse");
        }

        [Test]
        public void FalseClaimAboutMe_CostsSpeakerTrust()
        {
            Place("Lobby", "npc_iris", "npc_vivian");
            int before = M("npc_iris").Relationships.TrustScore("npc_vivian");
            Tell("npc_vivian", "npc_iris", "npc_iris", ClaimPredicate.Stole, "security_keycard");
            Assert.Less(M("npc_iris").Relationships.TrustScore("npc_vivian"), before);
        }

        // ------------------------------------------------------------------ witness-gated delivery

        [Test]
        public void Overhearing_GivesWeakerBelief_OtherRoomsGetNothing()
        {
            Place("Lobby", "npc_marco", "npc_iris", "npc_tomas");
            Place("Lounge", "npc_kade");
            Tell("npc_marco", "npc_iris", "npc_vivian", ClaimPredicate.IsSaboteur, null);

            var listener = BeliefOf("npc_iris", "npc_vivian", ClaimPredicate.IsSaboteur, "");
            var bystander = BeliefOf("npc_tomas", "npc_vivian", ClaimPredicate.IsSaboteur, "");
            Assert.IsNotNull(listener);
            Assert.IsNotNull(bystander, "Tomas overheard it");
            Assert.Greater(listener.opinion.b, bystander.opinion.b);
            Assert.Greater(bystander.opinion.b, 0f);
            Assert.IsNull(BeliefOf("npc_kade", "npc_vivian", ClaimPredicate.IsSaboteur, ""), "no telepathy");
        }

        [Test]
        public void ShareAcrossRooms_IsRejectedByEngine()
        {
            Place("Lobby", "npc_marco");
            Place("Lounge", "npc_iris");
            var claim = exchange.TryShare("npc_marco", "npc_iris",
                new Claim { subjectId = "npc_kade", predicate = ClaimPredicate.IsSaboteur, statedConfidence = 0.8f }, out var reason);
            Assert.IsNull(claim);
            StringAssert.Contains("not in the same room", reason);
        }

        // ------------------------------------------------------------------ gossip chain + verified evidence

        [Test]
        public void Gossip_KeepsProvenanceChain_AndUncertaintyGrows()
        {
            Place("Lobby", Player, "npc_iris");
            Place("Lounge", "npc_tomas");
            Tell(Player, "npc_iris", "npc_kade", ClaimPredicate.Stole, "elevator_fuse");
            var irisBelief = BeliefOf("npc_iris", "npc_kade", ClaimPredicate.Stole, "elevator_fuse");
            Assert.GreaterOrEqual(irisBelief.Expectation, trust.gossipMinExpectation, "worth gossiping about");

            Place("Lobby", "npc_tomas");
            var toShare = M("npc_iris").Beliefs.NextToShare("npc_tomas");
            Assert.AreSame(irisBelief, toShare);
            Assert.IsNotNull(exchange.TryShare("npc_iris", "npc_tomas", M("npc_iris").Beliefs.MakeClaim(toShare), out var reason), reason);

            var tomasBelief = BeliefOf("npc_tomas", "npc_kade", ClaimPredicate.Stole, "elevator_fuse");
            CollectionAssert.AreEqual(new[] { Player, "npc_iris" }, tomasBelief.primaryChain);
            Assert.Greater(tomasBelief.opinion.u, irisBelief.opinion.u, "second-hand is more uncertain");
            Assert.AreEqual("You → Dr. Iris Chen", ClaimText.Chain(tomasBelief.primaryChain, world));
        }

        [Test]
        public void ShownEvidence_IsVerified_AndConfidenceJumps()
        {
            Place("Storage", Player, "npc_kade");
            world.TryPickUpItem("npc_kade", "elevator_fuse", out _);
            var pickup = bus.History.Last(e => e.type == WorldEventType.ItemPickedUp);

            Place("Lobby", Player, "npc_iris");
            Tell(Player, "npc_iris", "npc_kade", ClaimPredicate.Stole, "elevator_fuse");
            var b = BeliefOf("npc_iris", "npc_kade", ClaimPredicate.Stole, "elevator_fuse");
            float before = b.Expectation;
            int trustBefore = M("npc_iris").Relationships.TrustScore(Player);

            var proven = Tell(Player, "npc_iris", "npc_kade", ClaimPredicate.Stole, "elevator_fuse", proofEventId: pickup.eventId);
            Assert.Greater(b.Expectation, 0.85f);
            Assert.Greater(b.Expectation, before + 0.3f, "confidence jumps");
            Assert.IsTrue(b.adopted);
            Assert.IsTrue(proven.engineTruth);
            Assert.IsTrue(M("npc_iris").Knowledge.CanKnow(pickup.eventId), "she now knows about the event");
            Assert.Greater(M("npc_iris").Relationships.TrustScore(Player), trustBefore, "showing real evidence earns trust");
        }

        [Test]
        public void FakeEvidence_IsRefusedByEngine()
        {
            Place("Storage", Player, "npc_kade");
            world.TryPickUpItem("npc_kade", "elevator_fuse", out _);
            var pickup = bus.History.Last(e => e.type == WorldEventType.ItemPickedUp);
            Place("Lobby", Player, "npc_iris");

            var draft = new Claim { subjectId = "npc_marco", predicate = ClaimPredicate.Stole, objectId = "elevator_fuse",
                                    statedConfidence = 1f, originEvidenceEventId = pickup.eventId, evidencePresented = true };
            Assert.IsNull(exchange.TryShare(Player, "npc_iris", draft, out var reason));
            StringAssert.Contains("doesn't prove", reason);
        }

        // ------------------------------------------------------------------ trust + suspicion from what I saw

        [Test]
        public void ReceivingItem_RaisesTrust_RepairLowersSuspicion()
        {
            Place("Storage", Player, "npc_marco");
            world.TryPickUpItem(Player, "elevator_fuse", out _);
            int before = M("npc_marco").Relationships.TrustScore(Player);
            world.TryGiveItem(Player, "npc_marco", "elevator_fuse", out _);
            Assert.Greater(M("npc_marco").Relationships.TrustScore(Player), before);

            float suspicion = M("npc_iris").Relationships.Suspicion("npc_kade");
            world.CompleteRepair("npc_kade", "restore_power", "Power", "Generator"); // public announcement
            Assert.Less(M("npc_iris").Relationships.Suspicion("npc_kade"), suspicion);
        }
    }
}

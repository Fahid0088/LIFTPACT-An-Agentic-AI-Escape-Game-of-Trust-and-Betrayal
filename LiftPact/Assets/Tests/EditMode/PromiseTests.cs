using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 4 (VOW Mechanism 1): one table-driven test per commitment type × outcome, conditional promises,
    /// the observability rule, and trust effects. Uses the real PromiseSystem + AgentMind wiring.
    /// </summary>
    public class PromiseTests
    {
        private const string Player = CharacterIdentity.PlayerId;
        private const string Fuse = "elevator_fuse", Key = "maintenance_key", Card = "security_keycard";
        private float clock;
        private WorldEventBus bus;
        private WorldState world;
        private InformationExchange exchange;
        private PromiseSystem promises;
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
            exchange = new InformationExchange(world, bus, null, () => "");
            promises = new PromiseSystem(world, bus, exchange, null, () => clock);
            trust = TrustConfig.CreateRuntimeDefault();
            memoryConfig = MemoryConfig.CreateRuntimeDefault();
            created.Add(trust);
            created.Add(memoryConfig);

            world.RegisterCharacter(Player, "You");
            world.RegisterItem(Fuse, "Elevator Fuse", false, "Storage");
            world.RegisterItem(Key, "Maintenance Key", false, "Storage");
            world.RegisterItem(Card, "Security Keycard", false, "Lounge");
            world.RegisterDoor("door_security", "Security Office Door", true, "Security");
            AddNpc("npc_marco", "Marco Reyes", 0.2f);
            AddNpc("npc_iris", "Dr. Iris Chen", 0.5f);
            AddNpc("npc_tomas", "Tomas Brandt", 0.95f);
            AddNpc("npc_kade", "Kade Mercer", 0.2f);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) Object.DestroyImmediate(o);
            created.Clear();
            minds.Clear();
        }

        private void AddNpc(string id, string name, float loyalty)
        {
            var profile = ScriptableObject.CreateInstance<AgentProfile>();
            profile.agentId = id;
            profile.displayName = name;
            profile.loyalty = loyalty;
            created.Add(profile);
            world.RegisterCharacter(id, name);
            var mind = new AgentMind(new AgentState(profile, null), world, exchange, memoryConfig, trust, () => clock);
            bus.OnEvent += mind.HandleEvent;
            minds[id] = mind;
        }

        private AgentMind M(string id) => minds[id];
        private void Place(string room, params string[] ids) { foreach (var id in ids) world.SetCharacterRoom(id, room); }

        private PromiseRecord Make(string promisor, string promisee, CommitmentTerm consequent, CommitmentTerm antecedent = null)
        {
            var p = promises.Propose(promisor, promisee, consequent, antecedent, null, PromiseSource.PlayerUI, out var reason);
            Assert.IsNotNull(p, reason);
            Assert.IsTrue(promises.Accept(p.promiseId, promisee, out reason), reason);
            Assert.AreNotEqual(PromiseStatus.Proposed, p.status); // usually Active; MEET can be kept on the spot
            return p;
        }

        private void Vote(string voter, string target, string value) =>
            bus.Publish(new WorldEvent { type = WorldEventType.VoteCast, actorId = voter, targetId = target, detail = value,
                                         isPublic = true, witnesses = world.AllCharacters.ToList() });

        private bool Remembers(string agent, WorldEventType type, string promiseId) =>
            M(agent).Memory.All.Any(m => m.eventType == type && m.relatedPromiseId == promiseId);

        // ================================================================== table: one test per type × outcome

        [TestCase("give_to_creditor", PromiseStatus.Fulfilled)]
        [TestCase("give_to_other", PromiseStatus.Broken)]
        [TestCase("install_it_myself", PromiseStatus.Broken)]
        [TestCase("installed_by_someone_else", PromiseStatus.Impossible)]
        [TestCase("deadline_event_passes", PromiseStatus.Expired)]
        [TestCase("deadline_time_passes", PromiseStatus.Expired)]
        public void Give(string scenario, PromiseStatus expected)
        {
            Place("Storage", Player, "npc_marco", "npc_kade");
            world.TryPickUpItem(scenario == "installed_by_someone_else" ? "npc_kade" : Player, Fuse, out _);
            var deadline = scenario == "deadline_time_passes" ? Deadline.AtTime(100f) : Deadline.BeforeEvent(WorldEventType.ElevatorOperational);
            var p = Make(Player, "npc_marco", CommitmentTerm.Give(Fuse, deadline));

            switch (scenario)
            {
                case "give_to_creditor": world.TryGiveItem(Player, "npc_marco", Fuse, out _); break;
                case "give_to_other": world.TryGiveItem(Player, "npc_kade", Fuse, out _); break;
                case "install_it_myself": world.TryInstallItem(Player, Fuse, "install_fuse", "Storage", out _); break;
                case "installed_by_someone_else": world.TryInstallItem("npc_kade", Fuse, "install_fuse", "Storage", out _); break;
                case "deadline_event_passes": world.MarkElevatorOperational(); break;
                case "deadline_time_passes": clock = 101f; promises.Tick(clock); break;
            }
            Assert.AreEqual(expected, p.status, p.statusHistory.Last().reason);
        }

        [TestCase("give_to_other", PromiseStatus.Broken)]
        [TestCase("give_to_creditor_is_allowed", PromiseStatus.Active)]
        [TestCase("deadline_passes_clean", PromiseStatus.Fulfilled)]
        public void NotGive(string scenario, PromiseStatus expected)
        {
            Place("Storage", Player, "npc_marco", "npc_kade");
            world.TryPickUpItem(Player, Fuse, out _);
            var p = Make(Player, "npc_marco", CommitmentTerm.NotGive(Fuse, null, Deadline.BeforeEvent(WorldEventType.ElevatorOperational)));
            if (scenario == "give_to_other") world.TryGiveItem(Player, "npc_kade", Fuse, out _);
            if (scenario == "give_to_creditor_is_allowed") world.TryGiveItem(Player, "npc_marco", Fuse, out _);
            if (scenario == "deadline_passes_clean") world.MarkElevatorOperational();
            Assert.AreEqual(expected, p.status);
        }

        [Test]
        public void Return_Fulfilled()
        {
            Place("Storage", Player, "npc_marco");
            world.TryPickUpItem("npc_marco", Fuse, out _);
            world.TryGiveItem("npc_marco", Player, Fuse, out _); // a loan
            var p = Make(Player, "npc_marco", CommitmentTerm.Return(Fuse, Deadline.AtTime(200f)));
            world.TryGiveItem(Player, "npc_marco", Fuse, out _);
            Assert.AreEqual(PromiseStatus.Fulfilled, p.status);
        }

        [TestCase(true, "Support", PromiseStatus.Fulfilled)]
        [TestCase(true, "Reject", PromiseStatus.Broken)]
        [TestCase(false, "Reject", PromiseStatus.Fulfilled)]
        [TestCase(false, "Support", PromiseStatus.Broken)]
        public void Vote(bool supportPromise, string castVote, PromiseStatus expected)
        {
            Place("Lobby", Player, "npc_marco");
            var p = Make(Player, "npc_marco", supportPromise ? CommitmentTerm.SupportVote("npc_marco") : CommitmentTerm.RejectVote("npc_kade"));
            Vote(Player, supportPromise ? "npc_marco" : "npc_kade", castVote);
            Assert.AreEqual(expected, p.status);
            Assert.Contains("npc_marco", p.informedOfVerdict, "votes are public: the creditor always knows");
        }

        [TestCase("by_promisor", PromiseStatus.Fulfilled)]
        [TestCase("by_someone_else", PromiseStatus.Impossible)]
        [TestCase("never", PromiseStatus.Expired)]
        public void DoTask(string scenario, PromiseStatus expected)
        {
            Place("Lobby", "npc_marco", Player);
            var p = Make("npc_marco", Player, CommitmentTerm.DoTask("restore_power"));
            if (scenario == "by_promisor") world.CompleteRepair("npc_marco", "restore_power", "Power", "Generator");
            if (scenario == "by_someone_else") world.CompleteRepair("npc_kade", "restore_power", "Power", "Generator");
            if (scenario == "never") promises.FinalizeRound();
            Assert.AreEqual(expected, p.status);
        }

        [TestCase("walks_in", PromiseStatus.Fulfilled)]
        [TestCase("too_late", PromiseStatus.Expired)]
        public void Meet(string scenario, PromiseStatus expected)
        {
            Place("Lobby", Player, "npc_iris");
            var p = Make(Player, "npc_iris", CommitmentTerm.Meet("Lounge", Deadline.AtTime(60f)));
            if (scenario == "walks_in") world.SetCharacterRoom(Player, "Lounge");
            else { clock = 61f; promises.Tick(clock); }
            Assert.AreEqual(expected, p.status);
        }

        [Test]
        public void Meet_AlreadyThere_IsFulfilledImmediately()
        {
            Place("Lounge", Player, "npc_iris");
            Assert.AreEqual(PromiseStatus.Fulfilled, Make(Player, "npc_iris", CommitmentTerm.Meet("Lounge", Deadline.AtTime(60f))).status);
        }

        [TestCase("tells_the_secret", PromiseStatus.Broken)]
        [TestCase("tells_something_else", PromiseStatus.Active)]
        [TestCase("keeps_quiet_until_deadline", PromiseStatus.Fulfilled)]
        public void NotReveal(string scenario, PromiseStatus expected)
        {
            Place("Lobby", "npc_iris", Player, "npc_kade");
            string secret = Claim.BeliefKey("npc_marco", ClaimPredicate.Stole, Fuse);
            var p = Make("npc_iris", Player, CommitmentTerm.NotReveal(secret, null, Deadline.BeforeEvent(WorldEventType.ElevatorOperational)));
            var predicate = scenario == "tells_the_secret" ? ClaimPredicate.Stole : ClaimPredicate.Holds;
            if (scenario != "keeps_quiet_until_deadline")
                exchange.TryShare("npc_iris", "npc_kade", new Claim { subjectId = "npc_marco", predicate = predicate, objectId = Fuse, statedConfidence = 0.9f }, out _);
            else world.MarkElevatorOperational();
            Assert.AreEqual(expected, p.status);
        }

        [TestCase("unlocks_it", PromiseStatus.Fulfilled)]
        [TestCase("someone_else_unlocks", PromiseStatus.Impossible)]
        public void UnlockFor(string scenario, PromiseStatus expected)
        {
            Place("Lobby", "npc_iris", Player);
            var p = Make("npc_iris", Player, CommitmentTerm.UnlockFor("door_security"));
            world.TryUnlockDoor(scenario == "unlocks_it" ? "npc_iris" : "npc_kade", "door_security", null, out _);
            Assert.AreEqual(expected, p.status);
        }

        // ================================================================== conditional promises

        [Test]
        public void Conditional_OnlyActivatesAfterAntecedent()
        {
            Place("Storage", Player, "npc_marco");
            world.TryPickUpItem(Player, Fuse, out _);
            world.TryPickUpItem("npc_marco", Key, out _);
            // "If you give me the key, I'll give you the fuse."
            var p = Make(Player, "npc_marco", CommitmentTerm.Give(Fuse), CommitmentTerm.Give(Key));
            Assert.IsTrue(p.waitingForAntecedent);

            world.TryGiveItem("npc_marco", Player, Key, out _);         // condition met
            Assert.IsFalse(p.waitingForAntecedent);
            Assert.AreEqual(PromiseStatus.Active, p.status);

            world.TryGiveItem(Player, "npc_marco", Fuse, out _);
            Assert.AreEqual(PromiseStatus.Fulfilled, p.status);
        }

        [Test]
        public void Conditional_ConsequentEventsBeforeConditionAreIgnored_AndUnmetConditionCancels()
        {
            Place("Storage", Player, "npc_marco", "npc_kade");
            world.TryPickUpItem(Player, Fuse, out _);
            var p = Make(Player, "npc_marco", CommitmentTerm.Give(Fuse), CommitmentTerm.Give(Key, Deadline.AtTime(50f)));
            world.TryGiveItem(Player, "npc_kade", Fuse, out _);       // not a betrayal yet: the deal wasn't on
            Assert.AreEqual(PromiseStatus.Active, p.status);
            clock = 51f;
            promises.Tick(clock);
            Assert.AreEqual(PromiseStatus.Cancelled, p.status);
        }

        // ================================================================== observability (Mechanism 1 → 2)

        [Test]
        public void Betrayal_WitnessAndCreditorLearn_BystanderWithoutContextDoesNot()
        {
            Place("Storage", Player);
            world.TryPickUpItem(Player, Fuse, out _);
            Place("Lobby", Player, "npc_marco", "npc_iris");                   // Iris sees the pact being made
            var p = Make(Player, "npc_marco", CommitmentTerm.Give(Fuse, Deadline.BeforeEvent(WorldEventType.ElevatorOperational)));

            Place("Lounge", "npc_marco");                                     // Marco walks away
            Place("Lobby", "npc_kade");
            int kadeBefore = M("npc_kade").Relationships.TrustScore(Player);
            world.TryGiveItem(Player, "npc_kade", Fuse, out _);               // ... and the fuse goes to Kade, in front of Iris

            Assert.AreEqual(PromiseStatus.Broken, p.status);
            Assert.IsTrue(Remembers("npc_iris", WorldEventType.PromiseBroken, p.promiseId), "Iris witnessed it and knew the pact");
            Assert.IsFalse(Remembers("npc_kade", WorldEventType.PromiseBroken, p.promiseId), "Kade only saw a gift");
            Assert.IsFalse(Remembers("npc_marco", WorldEventType.PromiseBroken, p.promiseId), "not yet self-evident to Marco");
            Assert.Greater(M("npc_kade").Relationships.TrustScore(Player), kadeBefore, "Kade likes the gift");
            Assert.Greater(M("npc_iris").Beliefs.Get(Player, ClaimPredicate.Broke, p.promiseId).Expectation, 0.9f);

            // Causes before effects: the verdict comes after the gift in the event history.
            var history = bus.History.ToList();
            Assert.Greater(history.FindIndex(e => e.type == WorldEventType.PromiseBroken),
                           history.FindIndex(e => e.type == WorldEventType.ItemGiven));

            // It becomes self-evident to Marco when the fuse is installed elsewhere.
            int marcoBefore = M("npc_marco").Relationships.TrustScore(Player);
            world.TryInstallItem("npc_kade", Fuse, "install_fuse", "Lobby", out _);
            Assert.IsTrue(Remembers("npc_marco", WorldEventType.PromiseBroken, p.promiseId));
            Assert.Less(M("npc_marco").Relationships.TrustScore(Player), marcoBefore);
            Assert.IsTrue(p.creditorInformed);
            Assert.IsFalse(Remembers("npc_tomas", WorldEventType.PromiseBroken, p.promiseId), "Tomas can only hear it as gossip");
        }

        [Test]
        public void BrokenProhibition_IsSecret_CreditorLearnsOnlyByWitnessing()
        {
            Place("Storage", Player, "npc_marco");
            world.TryPickUpItem(Player, Fuse, out _);
            var p = Make(Player, "npc_marco", CommitmentTerm.NotGive(Fuse));
            Place("Lounge", "npc_marco");
            Place("Storage", "npc_kade");
            world.TryGiveItem(Player, "npc_kade", Fuse, out _);
            Assert.AreEqual(PromiseStatus.Broken, p.status);
            promises.FinalizeRound();
            Assert.IsFalse(Remembers("npc_marco", WorldEventType.PromiseBroken, p.promiseId), "a secret betrayal stays secret");
        }

        // ================================================================== trust effects

        [Test]
        public void BrokenPromise_HurtsLoyalCreditorMore()
        {
            Place("Storage", Player, "npc_marco");               // Marco: loyalty 0.2
            world.TryPickUpItem(Player, Fuse, out _);
            var toMarco = Make(Player, "npc_marco", CommitmentTerm.Give(Fuse));
            float marcoBefore = M("npc_marco").Relationships.Trust(Player).Expectation;
            Place("Storage", "npc_kade");
            world.TryGiveItem(Player, "npc_kade", Fuse, out _);

            Place("Lounge", Player, "npc_tomas");                // Tomas: loyalty 0.95
            world.TryPickUpItem(Player, Card, out _);
            var toTomas = Make(Player, "npc_tomas", CommitmentTerm.Give(Card));
            float tomasBefore = M("npc_tomas").Relationships.Trust(Player).Expectation;
            Place("Lounge", "npc_kade");
            world.TryGiveItem(Player, "npc_kade", Card, out _);

            Assert.AreEqual(PromiseStatus.Broken, toMarco.status);
            Assert.AreEqual(PromiseStatus.Broken, toTomas.status);
            float marcoDrop = marcoBefore - M("npc_marco").Relationships.Trust(Player).Expectation;
            float tomasDrop = tomasBefore - M("npc_tomas").Relationships.Trust(Player).Expectation;
            Assert.Greater(tomasDrop, marcoDrop, $"loyal Tomas drops {tomasDrop:0.000}, Marco {marcoDrop:0.000}");
        }

        [Test]
        public void KeptPromise_RaisesTrust_ImpossibleIsNeutral()
        {
            Place("Storage", Player, "npc_marco", "npc_kade");
            world.TryPickUpItem(Player, Fuse, out _);
            Make(Player, "npc_marco", CommitmentTerm.Give(Fuse));
            int before = M("npc_marco").Relationships.TrustScore(Player);
            world.TryGiveItem(Player, "npc_marco", Fuse, out _);
            Assert.Greater(M("npc_marco").Relationships.TrustScore(Player), before);

            var impossible = Make(Player, "npc_marco", CommitmentTerm.DoTask("restore_power"));
            int beforeImpossible = M("npc_marco").Relationships.TrustScore(Player);
            world.CompleteRepair("npc_kade", "restore_power", "Power", "Generator");
            Assert.AreEqual(PromiseStatus.Impossible, impossible.status);
            Assert.IsFalse(M("npc_marco").Relationships.History.Any(h => h.cause.StartsWith("promise") && h.eventId != null &&
                bus.History.Any(e => e.eventId == h.eventId && e.type == WorldEventType.PromiseImpossible)), "no blame for impossible");
            Assert.LessOrEqual(Mathf.Abs(M("npc_marco").Relationships.TrustScore(Player) - beforeImpossible), 1);
        }

        // ================================================================== proposals

        [Test]
        public void Proposals_RequireSameRoom_AndNpcRefusesDistrustedPromisor()
        {
            Place("Lobby", Player);
            Place("Lounge", "npc_iris");
            Assert.IsNull(promises.Propose(Player, "npc_iris", CommitmentTerm.Give(Fuse), null, null, PromiseSource.PlayerUI, out _));

            Place("Lounge", Player);
            var p = promises.Propose(Player, "npc_iris", CommitmentTerm.Give(Fuse), null, null, PromiseSource.PlayerUI, out _);
            M("npc_iris").Relationships.AddEvidence(Player, 0f, 6f, "test_setup");
            Assert.IsFalse(M("npc_iris").ConsiderPromise(p, out var why), why);
        }

        [Test]
        public void UnverifiablePromise_IsRecorded_NeverMonitored()
        {
            Place("Lobby", Player, "npc_iris");
            var p = promises.RecordUnverifiable(Player, "npc_iris", "I'll look out for you", PromiseSource.LlmExtracted);
            world.TryPickUpItem(Player, Fuse, out _);
            promises.FinalizeRound();
            Assert.AreEqual(PromiseStatus.Active, p.status);
            Assert.AreEqual(Verifiability.Unverifiable, p.verifiability);
            Assert.IsTrue(Remembers("npc_iris", WorldEventType.PromiseCreated, p.promiseId));
        }
    }
}

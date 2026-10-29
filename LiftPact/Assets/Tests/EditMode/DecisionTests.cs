using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.Interaction;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Phase 5: tools + validator, quantal response, Nash bargaining / Trust Game, Bayesian suspicion, and the brain.</summary>
    public class DecisionTests
    {
        // ------------------------------------------------------------------ fakes

        /// <summary>A repair station / door without Unity: same rules as the real ones.</summary>
        private class FakeOperable : IOperable
        {
            public string id, requiredItem, door, room;
            public string[] prereqs = new string[0];
            public bool done;
            public WorldState world;

            public string OperableId => id;
            public string RequiredItemId => requiredItem;
            public bool IsDone => door != null ? !world.IsDoorLocked(id) : done;
            public string[] Prerequisites => prereqs;
            public string GetPrompt(string c) => id;

            public bool CanOperate(string c, out string reason)
            {
                reason = null;
                if (IsDone) { reason = "already done"; return false; }
                if (prereqs.Any(t => !world.HasFlag(t))) { reason = "not ready"; return false; }
                if (requiredItem != null && !world.HasItem(c, requiredItem)) { reason = $"Requires {requiredItem}."; return false; }
                return true;
            }

            public string Interact(string c)
            {
                if (!CanOperate(c, out var why)) return why;
                if (door != null) { world.TryUnlockDoor(c, id, requiredItem, out _); return "unlocked"; }
                if (requiredItem != null) world.TryInstallItem(c, requiredItem, id, world.GetCharacterRoom(c), out _);
                world.CompleteRepair(c, id, id, world.GetCharacterRoom(c));
                done = true;
                return "done";
            }
        }

        /// <summary>Teleports instantly; can't enter rooms behind locked doors.</summary>
        private class FakeBody : IAgentBody
        {
            public string agentId;
            public DecisionTests t;
            public Vector3 Position { get; set; }
            public bool IsMoving => false;
            public List<string> said = new List<string>();
            public bool CanReach(Vector3 d) => t.registry.IsRoomAccessible(t.RoomAt(d));
            public bool MoveTo(Vector3 d)
            {
                if (!CanReach(d)) return false;
                Position = d;
                t.world.SetCharacterRoom(agentId, t.RoomAt(d));
                return true;
            }
            public void Stop() { }
            public void Say(string text) => said.Add(text);
            public void SetIdleRoutine(bool active) { }
        }

        // ------------------------------------------------------------------ harness

        private const string Player = CharacterIdentity.PlayerId, Fuse = "elevator_fuse", Key = "maintenance_key";
        private float clock;
        private WorldEventBus bus;
        internal WorldState world;
        internal WorldObjectRegistry registry;
        private InformationExchange exchange;
        private PromiseSystem promises;
        private GameTheoryConfig gt;
        private TrustConfig trust;
        private MemoryConfig memoryConfig;
        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<string, AgentBrain> brains = new Dictionary<string, AgentBrain>();
        private readonly Dictionary<string, FakeBody> bodies = new Dictionary<string, FakeBody>();
        private readonly Dictionary<string, Vector3> anchors = new Dictionary<string, Vector3>
        {
            { "Lobby", new Vector3(0, 0, 0) }, { "Storage", new Vector3(-10, 0, -3) }, { "Lounge", new Vector3(10, 0, -3) },
            { "Generator", new Vector3(-10, 0, 3) }, { "Security", new Vector3(10, 0, 3) }
        };

        internal string RoomAt(Vector3 p) => anchors.OrderBy(a => Vector3.Distance(a.Value, p)).First().Key;

        [SetUp]
        public void SetUp()
        {
            clock = 10f;
            bus = new WorldEventBus(() => clock);
            world = new WorldState(bus);
            registry = new WorldObjectRegistry();
            foreach (var a in anchors) registry.RegisterRoomAnchor(a.Key, a.Value);
            exchange = new InformationExchange(world, bus, null, () => "npc_kade");
            promises = new PromiseSystem(world, bus, exchange, null, () => clock);
            gt = GameTheoryConfig.CreateRuntimeDefault();
            trust = TrustConfig.CreateRuntimeDefault();
            memoryConfig = MemoryConfig.CreateRuntimeDefault();
            created.AddRange(new Object[] { gt, trust, memoryConfig });

            world.RegisterCharacter(Player, "You");
            registry.Register(Player, WorldObjectRegistry.Character, () => anchors[world.GetCharacterRoom(Player) ?? "Lobby"]);
            world.RegisterItem(Fuse, "Elevator Fuse", false, "Storage");
            world.RegisterItem(Key, "Maintenance Key", false, "Lounge");
            foreach (var item in new[] { Fuse, Key })
            {
                string id = item;
                registry.Register(id, WorldObjectRegistry.Item, () => anchors[world.GetItem(id).roomId ?? "Lobby"]);
            }
            world.RegisterDoor("door_generator", "Generator Room Door", true, "Generator");
            registry.Register("door_generator", WorldObjectRegistry.Door, () => anchors["Lobby"], "Lobby",
                              new FakeOperable { id = "door_generator", requiredItem = Key, door = "Generator", world = world }, "Generator");
            registry.Register("restore_power", WorldObjectRegistry.Station, () => anchors["Generator"], "Generator",
                              new FakeOperable { id = "restore_power", world = world });
            registry.Register("install_fuse", WorldObjectRegistry.Station, () => anchors["Lobby"], "Lobby",
                              new FakeOperable { id = "install_fuse", requiredItem = Fuse, prereqs = new[] { "restore_power" }, world = world });
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) Object.DestroyImmediate(o);
            created.Clear();
            brains.Clear();
            bodies.Clear();
        }

        private ToolContext Ctx() => new ToolContext
        {
            world = world, bus = bus, registry = registry, exchange = exchange, promises = promises, config = gt,
            clock = () => clock, responders = id => brains.TryGetValue(id, out var b) ? b : null
        };

        private AgentBrain AddNpc(string id, string room, float lambda = 10f, float truthfulness = 0.8f,
                                  ObjectiveDefinition objective = null, bool saboteur = false)
        {
            var profile = ScriptableObject.CreateInstance<AgentProfile>();
            profile.agentId = id;
            profile.displayName = id;
            profile.rationalityLambda = lambda;
            profile.truthfulness = truthfulness;
            profile.riskTolerance = 0.6f;
            created.Add(profile);
            world.RegisterCharacter(id, id);
            registry.Register(id, WorldObjectRegistry.Character, () => anchors[world.GetCharacterRoom(id) ?? "Lobby"]);
            var setup = new Core.AgentSetup { agentId = id, objective = objective, isSaboteur = saboteur };
            var mind = new AgentMind(new AgentState(profile, setup), world, exchange, memoryConfig, trust, () => clock);
            bus.OnEvent += mind.HandleEvent;
            var body = new FakeBody { agentId = id, t = this, Position = anchors[room] };
            world.SetCharacterRoom(id, room);
            var brain = new AgentBrain(mind, Ctx(), body, 1234);
            brains[id] = brain;
            bodies[id] = body;
            return brain;
        }

        private void See(AgentBrain b)
        {
            string room = world.GetCharacterRoom(b.Mind.AgentId);
            b.Mind.ObserveRoom(room, world.AllItems.Where(i => i.holderId == null && i.installedIn == null && i.roomId == room),
                               world.GetCharactersInRoom(room));
        }

        private ObjectiveDefinition Objective(ObjectivePredicate p, float delay = 480f)
        {
            var o = ScriptableObject.CreateInstance<ObjectiveDefinition>();
            o.objectiveId = p.ToString();
            o.predicate = p;
            o.delaySeconds = delay;
            created.Add(o);
            return o;
        }

        // ================================================================== validator

        [Test]
        public void Validator_RejectsIllegalRequests_WithFailureKinds()
        {
            var marco = AddNpc("npc_marco", "Lobby");
            AddNpc("npc_iris", "Lounge");
            var ex = marco.Executor;

            var give = ex.Execute(new AgentActionRequest { tool = AgentTool.GiveItem, itemId = Fuse, targetId = Player });
            Assert.IsFalse(give.ok);
            Assert.AreEqual(FailureKind.PreconditionFailed, give.failure);

            var unlock = ex.Execute(new AgentActionRequest { tool = AgentTool.OperateInteractable, targetId = "door_generator" });
            Assert.IsFalse(unlock.ok, "no key");
            StringAssert.Contains("Requires", unlock.reason);

            var share = ex.Execute(new AgentActionRequest { tool = AgentTool.ShareInformation, targetId = "npc_iris",
                                                            claim = new Claim { subjectId = Player, predicate = ClaimPredicate.IsSaboteur } });
            Assert.IsFalse(share.ok, "Iris is in another room");

            var vote = ex.Execute(new AgentActionRequest { tool = AgentTool.Vote, targetId = Player, vote = "Support" });
            Assert.AreEqual(FailureKind.WrongPhase, vote.failure);

            var nonsense = ex.Execute(new AgentActionRequest { tool = AgentTool.OperateInteractable, targetId = "warp_drive" });
            Assert.AreEqual(FailureKind.InvalidAction, nonsense.failure);

            Assert.GreaterOrEqual(bus.History.Count(e => e.type == WorldEventType.ActionRejected && e.actorId == "npc_marco"), 5,
                                  "every rejection is published");
        }

        [Test]
        public void Validator_DetectsLoops()
        {
            var ex = AddNpc("npc_marco", "Lobby").Executor;
            var bad = new AgentActionRequest { tool = AgentTool.GiveItem, itemId = Fuse, targetId = Player };
            for (int i = 0; i < 3; i++) Assert.AreEqual(FailureKind.PreconditionFailed, ex.Execute(bad).failure);
            Assert.AreEqual(FailureKind.Loop, ex.Execute(bad).failure);
        }

        [Test]
        public void LegalActions_AreAllValid()
        {
            var marco = AddNpc("npc_marco", "Storage");
            world.SetCharacterRoom(Player, "Storage");
            var legal = marco.Executor.Validator.LegalActions();
            Assert.IsTrue(legal.Any(a => a.tool == AgentTool.PickUp && a.itemId == Fuse));
            Assert.IsFalse(legal.Any(a => a.tool == AgentTool.MoveTo && a.roomId == "Generator"), "locked room is not reachable");
            Assert.IsFalse(legal.Any(a => a.tool == AgentTool.Vote), "no voting outside the finale");
            Assert.That(legal.Select(a => a.legalActionId).Distinct().Count(), Is.EqualTo(legal.Count));
        }

        // ================================================================== quantal response

        [Test]
        public void QuantalResponse_DeterministicAndLimits()
        {
            var u = new List<float> { 0.1f, 0.5f, 0.2f };
            var uniform = QuantalSelector.Probabilities(u, 0f);
            foreach (var p in uniform) Assert.AreEqual(1f / 3f, p, 1e-5f);
            var sharp = QuantalSelector.Probabilities(u, 50f);
            Assert.Greater(sharp[1], 0.999f);
            Assert.AreEqual(1f, QuantalSelector.Probabilities(u, 2f).Sum(), 1e-5f);

            var probs = QuantalSelector.Probabilities(u, 2f);
            var a = new System.Random(9); var b = new System.Random(9);
            for (int i = 0; i < 50; i++) Assert.AreEqual(QuantalSelector.Sample(probs, a), QuantalSelector.Sample(probs, b));
        }

        // ================================================================== bargaining + trust game

        [Test]
        public void TrustGame_LendMath()
        {
            Assert.AreEqual(0.8f * 0.5f - 0.2f * 0.6f, DealEvaluator.LendValue(0.8f, 0.5f, 0.6f), 1e-5f);
            Assert.Less(DealEvaluator.LendValue(0.2f, 0.5f, 0.6f), 0f, "don't lend to people you don't trust");
        }

        [Test]
        public void NashBargaining_AcceptsAndPicksBestOption()
        {
            world.CompleteRepair(Player, "restore_power", "Power", "Generator"); // the fuse is now needed
            var kade = AddNpc("npc_kade", "Lobby");
            AddNpc("npc_marco", "Lobby");
            world.SetCharacterRoom(Player, "Lobby");
            world.SetCharacterRoom("npc_kade", "Storage");
            world.TryPickUpItem("npc_kade", Fuse, out _);
            world.SetCharacterRoom("npc_kade", "Lobby");

            kade.Mind.Relationships.AddEvidence("npc_marco", 4f, 0f, "test");      // Kade trusts Marco
            var trusted = DealEvaluator.Respond(kade.Mind, new DealOffer { proposerId = "npc_marco", responderId = "npc_kade", wantItemId = Fuse }, Ctx(), false);
            Assert.IsTrue(trusted.accepted, trusted.reason);
            Assert.Greater(trusted.nashProduct, 0f);

            kade.Mind.Relationships.AddEvidence(Player, 0f, 8f, "test");           // ...but not you
            var distrusted = DealEvaluator.Respond(kade.Mind, new DealOffer { proposerId = Player, responderId = "npc_kade", wantItemId = Fuse }, Ctx(), false);
            Assert.IsFalse(distrusted.accepted);
            Assert.IsFalse(distrusted.terms.lend, "no loans to someone you distrust");
        }

        [Test]
        public void ObjectiveItem_IsNotGivenAway_ButSwapIsPossible()
        {
            var holdKey = Objective(ObjectivePredicate.HoldItemAtEnd);
            holdKey.itemId = Key;
            var vivian = AddNpc("npc_vivian", "Lounge", objective: holdKey);
            world.TryPickUpItem("npc_vivian", Key, out _);
            var r = DealEvaluator.Respond(vivian.Mind, new DealOffer { proposerId = Player, responderId = "npc_vivian", wantItemId = Key }, Ctx(), false);
            Assert.IsFalse(r.accepted);
            StringAssert.Contains("need it myself", r.reason);
        }

        // ================================================================== Bayesian suspicion

        [Test]
        public void BayesianSuspicion_MovesInTheRightDirection()
        {
            var iris = AddNpc("npc_iris", "Lobby");
            var rel = iris.Mind.Relationships;
            foreach (SuspicionEvidence kind in System.Enum.GetValues(typeof(SuspicionEvidence)))
            {
                string target = "npc_target_" + kind;
                world.RegisterCharacter(target, target);
                float before = rel.Suspicion(target);
                rel.AddSuspicionEvidence(target, kind, 1f, "test");
                float lr = trust.GetLikelihoodRatio(kind);
                if (lr > 1f) Assert.Greater(rel.Suspicion(target), before, kind.ToString());
                else if (lr < 1f) Assert.Less(rel.Suspicion(target), before, kind.ToString());
                // Tempered evidence (hearsay with confidence 0.5) moves it less.
                string t2 = target + "_half";
                rel.AddSuspicionEvidence(t2, kind, 0.5f, "test");
                Assert.LessOrEqual(Mathf.Abs(rel.Suspicion(t2) - before), Mathf.Abs(rel.Suspicion(target) - before) + 1e-4f);
            }
        }

        // ================================================================== lying model

        [Test]
        public void Lying_PaysOnlyForLowTruthfulness()
        {
            var lie = new UtilityEffects { goal = 0.6f, honesty = -1.2f };
            var honest = ScriptableObject.CreateInstance<AgentProfile>(); honest.truthfulness = 0.95f;
            var charmer = ScriptableObject.CreateInstance<AgentProfile>(); charmer.truthfulness = 0.4f;
            created.Add(honest); created.Add(charmer);
            Assert.Less(UtilityModel.Score(lie, honest, gt, false), 0f, "Iris-like agents don't lie for a small gain");
            Assert.Greater(UtilityModel.Score(lie, charmer, gt, false), 0f, "Vivian-like agents do");
        }

        // ================================================================== the brain

        [Test]
        public void Brain_SeesNeededItem_FetchesIt()
        {
            world.CompleteRepair(Player, "restore_power", "Power", "Generator");
            var marco = AddNpc("npc_marco", "Storage");
            See(marco);
            var rec = marco.Decide("test", false, null);
            Assert.AreEqual("Fetch the Elevator Fuse", rec.chosenLabel, string.Join(" | ", rec.candidates.Select(c => $"{c.label} {c.utility:0.00}")));
            for (int i = 0; i < 3; i++) marco.Tick();
            Assert.IsTrue(world.HasItem("npc_marco", Fuse));
            StringAssert.Contains("gets the elevator fixed", rec.summary);
        }

        [Test]
        public void Brain_FullRepair_Autonomously()
        {
            world.CompleteRepair(Player, "restore_power", "Power", "Generator");
            var marco = AddNpc("npc_marco", "Storage");
            See(marco);
            for (int i = 0; i < 40 && !world.HasFlag("install_fuse"); i++) { clock += 1.5f; marco.Tick(); } // repair work takes 35 s
            Assert.IsTrue(world.HasFlag("install_fuse"), string.Join("\n", marco.Records.Select(r => r.summary)));
        }

        [Test]
        public void Saboteur_HidesTheFuse_AndAWitnessBecomesSuspicious()
        {
            world.CompleteRepair(Player, "restore_power", "Power", "Generator");
            var kade = AddNpc("npc_kade", "Storage", objective: Objective(ObjectivePredicate.SaboteurDelay), saboteur: true);
            var iris = AddNpc("npc_iris", "Storage");
            Assert.IsTrue(kade.SabotageActive);
            See(kade);
            See(iris);

            for (int i = 0; i < 12 && world.GetItem(Fuse).holderId == null; i++) { clock += 1.5f; kade.Tick(); }
            Assert.AreEqual("npc_kade", world.GetItem(Fuse).holderId, string.Join("\n", kade.Records.Select(r => r.summary)));
            for (int i = 0; i < 12 && world.GetItem(Fuse).holderId != null; i++) { clock += 1.5f; kade.Tick(); }

            var fuse = world.GetItem(Fuse);
            Assert.IsNull(fuse.holderId, "dropped somewhere");
            Assert.AreNotEqual("Storage", fuse.roomId, "hidden in another room");
            Assert.IsTrue(kade.Records.Any(r => r.intent != null && r.intent.StartsWith("sabotage")));

            // Iris saw Kade take it. When she finds it lying elsewhere, Kade looks suspicious.
            float before = iris.Mind.Relationships.Suspicion("npc_kade");
            world.SetCharacterRoom("npc_iris", fuse.roomId);
            See(iris);
            Assert.Greater(iris.Mind.Relationships.Suspicion("npc_kade"), before);
            Assert.IsTrue(iris.Mind.Memory.All.Any(m => m.eventType == WorldEventType.ItemSeen && m.actorId == "npc_kade"));
        }

        [Test]
        public void NpcDeal_TransfersItem_AndDeferredPartIsAPromise()
        {
            world.CompleteRepair(Player, "restore_power", "Power", "Generator");
            var kade = AddNpc("npc_kade", "Storage");
            var marco = AddNpc("npc_marco", "Lobby");
            world.TryPickUpItem("npc_kade", Fuse, out _);
            world.SetCharacterRoom("npc_kade", "Lobby");                       // Marco sees Kade carrying it in
            marco.Mind.Situation.SetItem(Fuse, "npc_kade", null, false, clock, "seen");
            kade.Mind.Relationships.AddEvidence("npc_marco", 4f, 0f, "test");

            var result = marco.Executor.Execute(new AgentActionRequest { tool = AgentTool.RequestItem, targetId = "npc_kade", itemId = Fuse });
            Assert.IsTrue(result.ok, result.reason);
            StringAssert.StartsWith("deal", result.detail);
            Assert.IsTrue(world.HasItem("npc_marco", Fuse));
            bool gift = result.detail.Contains("(gift)");
            Assert.IsTrue(gift || promises.All.Any(p => p.source == PromiseSource.NpcDeal && p.promisorId == "npc_marco" && p.status == PromiseStatus.Active),
                          "anything owed later becomes a monitored promise");
        }

        [Test]
        public void ForcedInvalidAction_IsRejected_ThenReplanned()
        {
            var marco = AddNpc("npc_marco", "Lobby");
            var rec = marco.DebugForceInvalidAction();
            Assert.IsTrue(rec.replanning);
            var forced = marco.Records[marco.Records.Count - 2];
            Assert.IsFalse(forced.steps[0].ok);
            Assert.AreEqual(FailureKind.PreconditionFailed.ToString(), forced.steps[0].failure);
            StringAssert.StartsWith("Replanning after", rec.summary);
        }

        // ================================================================== Phase 5B: selling (scarcity lever)

        private List<Candidate> AllCandidates(AgentBrain b)
        {
            gt.maxCandidates = 100;
            string room = world.GetCharacterRoom(b.Mind.AgentId);
            return CandidateGenerator.Generate(new DecisionContext
            {
                mind = b.Mind, tools = Ctx(), validator = b.Executor.Validator, self = b.Mind.AgentId, room = room,
                peopleHere = world.GetCharactersInRoom(room), now = clock, trigger = "test", rng = new System.Random(1)
            });
        }

        [Test]
        public void Sale_HolderOffersAnItemItCantUseYet_ForAMonitoredVotePromise()
        {
            var kade = AddNpc("npc_kade", "Lobby");
            AddNpc("npc_marco", "Lobby");
            Assert.IsTrue(world.AssignStartingItem(Fuse, "npc_kade"));
            Assert.IsFalse(DealEvaluator.UsableNow(Fuse, Ctx()), "the fuse box needs power first");

            gt.enableSelling = false;
            Assert.IsFalse(AllCandidates(kade).Any(c => c.label.StartsWith("Offer the")), "Low scarcity: no selling");
            gt.enableSelling = true;
            var sell = AllCandidates(kade).FirstOrDefault(c => c.label.StartsWith("Offer the Elevator Fuse to npc_marco"));
            Assert.IsNotNull(sell, "High scarcity: 'Offer the X to Y for their vote'");

            var result = kade.Executor.Execute(sell.plan[0]);
            Assert.IsTrue(result.ok, result.reason);
            StringAssert.StartsWith("deal (sale)", result.detail);
            Assert.IsTrue(world.HasItem("npc_marco", Fuse));
            var vote = promises.All.Single(p => p.promisorId == "npc_marco" && p.promiseeId == "npc_kade");
            Assert.AreEqual(CommitmentType.SUPPORT_VOTE, vote.consequent.type);
            Assert.AreEqual("npc_kade", vote.consequent.targetCharacterId);
            Assert.AreEqual(PromiseStatus.Active, vote.status, "the buyer's vote promise is engine-monitored");
        }

        [Test]
        public void Sale_NeverOffersMyObjectiveItem_OrAnItemICanUseNow()
        {
            gt.enableSelling = true;
            var obj = Objective(ObjectivePredicate.HoldItemAtEnd);
            obj.itemId = Fuse;
            var tomas = AddNpc("npc_tomas", "Lobby", objective: obj);
            AddNpc("npc_marco", "Lobby");
            world.AssignStartingItem(Fuse, "npc_tomas");
            Assert.IsFalse(AllCandidates(tomas).Any(c => c.label.StartsWith("Offer the Elevator Fuse")), "objective item");

            var kade = AddNpc("npc_kade", "Lobby");
            world.TryGiveItem("npc_tomas", "npc_kade", Fuse, out _);
            world.CompleteRepair(Player, "restore_power", "Power", "Generator");
            Assert.IsTrue(DealEvaluator.UsableNow(Fuse, Ctx()));
            Assert.IsFalse(AllCandidates(kade).Any(c => c.label.StartsWith("Offer the Elevator Fuse")), "usable right now: install it instead");
        }

        [Test]
        public void Sale_BuyerUsesNashRule_AndTheValidatorChecksPossession()
        {
            var kade = AddNpc("npc_kade", "Lobby");
            var marco = AddNpc("npc_marco", "Lobby");
            var offer = new DealOffer { proposerId = "npc_kade", responderId = "npc_marco", giveItemId = Fuse, buyerPromisesSupport = true };
            Assert.IsTrue(offer.IsSale);
            var response = DealEvaluator.Respond(marco.Mind, offer, Ctx(), false);
            Assert.IsTrue(response.accepted, response.reason);
            Assert.AreEqual("sale", response.option);
            Assert.Greater(response.nashProduct, 0f);

            var notHeld = kade.Executor.Execute(new AgentActionRequest { tool = AgentTool.OfferDeal, targetId = "npc_marco", deal = offer });
            Assert.IsFalse(notHeld.ok, "can't sell what I don't carry");
            Assert.AreEqual(FailureKind.PreconditionFailed, notHeld.failure);
        }
    }
}

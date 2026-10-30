using System.Linq;
using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Promises;
using LiftPact.Networking;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 7 context gating: AgentContextBuilder sends only what the agent may know (ELR = 0 by construction in C).
    /// An event in another room never appears; a pact verdict appears only for agents informed of it; the session's
    /// condition and framing are passed on; the player is never called "You".
    /// </summary>
    public class LlmContextTests
    {
        private LlmHarness h;

        [SetUp] public void SetUp() => h = new LlmHarness();
        [TearDown] public void TearDown() => h.Dispose();

        private AgentContext Context(string agent, string condition = "C", string framing = "verified")
        {
            var brain = h.brains[agent];
            var legal = brain.Executor.Validator.LegalActions();
            var ids = brain.Mind.Memory.All.Select(m => m.memoryId); // offer EVERYTHING the agent has: the builder must still gate
            return AgentContextBuilder.Build(brain.Mind, h.Ctx(), legal, ids, null,
                                             new LlmSession { sessionId = "t", condition = condition, promiseFraming = framing }, "betrayal news: test");
        }

        [Test]
        public void UnseenEvents_NeverReachTheContext()
        {
            h.AddNpc("npc_marco", "Lobby");
            h.AddNpc("npc_kade", "Storage");
            Assert.IsTrue(h.world.TryPickUpItem("npc_kade", LlmHarness.Fuse, out _));          // in Storage: Marco doesn't see it
            var hidden = h.bus.History.Last(e => e.type == WorldEventType.ItemPickedUp);
            Assert.IsTrue(h.world.TryPickUpItem(LlmHarness.Player, LlmHarness.Key, out _));    // in the Lobby: Marco sees it
            var seen = h.bus.History.Last(e => e.type == WorldEventType.ItemPickedUp);

            var ctx = Context("npc_marco");
            string json = JsonUtility.ToJson(ctx);
            Assert.IsFalse(h.brains["npc_marco"].Mind.Knowledge.CanKnow(hidden.eventId));
            Assert.IsFalse(ctx.memories.Any(m => h.brains["npc_marco"].Mind.Memory.Get(m.id).relatedEventId == hidden.eventId));
            StringAssert.DoesNotContain("npc_kade picked up", json);
            Assert.IsFalse(ctx.beliefs.Any(b => b.subject == "npc_kade" && b.@object == LlmHarness.Fuse), "no belief about the unseen pickup");
            Assert.IsTrue(ctx.memories.Any(m => h.brains["npc_marco"].Mind.Memory.Get(m.id).relatedEventId == seen.eventId), "what it saw is there");
            Assert.IsTrue(ctx.memories.All(m => m.source != "global"));
            Assert.IsFalse(ctx.inventory.Any(i => i.Contains("Fuse")), "inventory is its own");
        }

        [Test]
        public void GlobalGate_MemoriesAreLabelledGlobal_SoTheBackendCanGateThem()
        {
            h.AddNpc("npc_marco", "Lobby", ablations: new AblationProfile { name = "C_M2", perception = new GlobalGate(), trust = new ScalarTrust() });
            h.AddNpc("npc_kade", "Storage");
            Assert.IsTrue(h.world.TryPickUpItem("npc_kade", LlmHarness.Fuse, out _));
            var hidden = h.bus.History.Last(e => e.type == WorldEventType.ItemPickedUp);
            var ctx = Context("npc_marco", "C_M2");
            var mem = ctx.memories.FirstOrDefault(m => h.brains["npc_marco"].Mind.Memory.Get(m.id).relatedEventId == hidden.eventId);
            Assert.IsNotNull(mem, "the C−M2 ablation perceives other rooms");
            Assert.AreEqual("global", mem.source);
            Assert.AreEqual("C_M2", ctx.condition);
        }

        [Test]
        public void PactVerdicts_OnlyForAgentsWhoWereInformed()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            h.AddNpc("npc_iris", "Lobby");
            h.AddNpc("npc_kade", "Storage");
            h.world.AssignStartingItem(LlmHarness.Fuse, "npc_iris");
            // Iris promises Marco the fuse, in front of Marco; later gives it to Kade in the Storage Room.
            var p = h.promises.Propose("npc_iris", "npc_marco", CommitmentTerm.Give(LlmHarness.Fuse, Deadline.BeforeEvent(WorldEventType.ElevatorOperational)),
                                       null, null, PromiseSource.NpcDeal, out var why);
            Assert.IsNotNull(p, why);
            Assert.IsTrue(h.promises.Accept(p.promiseId, "npc_marco", out why), why);
            h.world.SetCharacterRoom("npc_iris", "Storage");
            Assert.IsTrue(h.world.TryGiveItem("npc_iris", "npc_kade", LlmHarness.Fuse, out why), why);
            Assert.AreEqual(PromiseStatus.Broken, p.status);

            var marcoView = Context("npc_marco").promises.Single(x => x.id == p.promiseId);
            Assert.AreEqual("Active", marcoView.status, "Marco wasn't there: to him the pact still looks Active");
            Assert.AreEqual("promisee", marcoView.role);
            Assert.AreEqual("verifiable", marcoView.verifiability);
            var irisView = Context("npc_iris").promises.Single(x => x.id == p.promiseId);
            Assert.AreEqual("Broken", irisView.status, "the promisor always knows");
            Assert.IsEmpty(Context("npc_kade").promises, "Kade never saw the pact being made");
        }

        [Test]
        public void SessionAndLegalActions_ArePassedOn_AndThePlayerIsNeverYou()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            Assert.IsTrue(h.world.TryPickUpItem(LlmHarness.Player, LlmHarness.Key, out _));
            var ctx = Context("npc_marco", "C_M1", "unverifiable");
            Assert.AreEqual("C_M1", ctx.condition);
            Assert.AreEqual("unverifiable", ctx.promiseFraming);
            Assert.AreEqual("npc_marco", ctx.agentId);
            CollectionAssert.AreEqual(marco.Executor.Validator.LegalActions().Select(a => a.legalActionId), ctx.legalActions.Select(a => a.id));
            Assert.AreEqual(ctx.legalActions.Count, ctx.legalActions.Select(a => a.id).Distinct().Count());
            string json = JsonUtility.ToJson(ctx);
            StringAssert.Contains("the player", json);
            StringAssert.DoesNotContain("You ", string.Join(" ", ctx.memories.Select(m => m.text)));
            StringAssert.DoesNotContain("\"You\"", json);
            Assert.IsTrue(ctx.relationships.Any(r => r.characterId == LlmHarness.Player && r.displayName == "the player"));
            StringAssert.Contains("Just now: test", ctx.observation);
        }
    }
}

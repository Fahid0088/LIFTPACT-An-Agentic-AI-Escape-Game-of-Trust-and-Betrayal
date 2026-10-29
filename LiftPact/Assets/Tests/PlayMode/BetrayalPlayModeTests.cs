using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 4 acceptance ("betrayal demo") in the real scene:
    /// promise the fuse to Marco (Iris watching) → Marco leaves → give the fuse to Kade in front of Iris →
    /// Broken; Iris knows, Marco and Kade don't; Kade likes you more → Iris gossips it to Tomas (discounted) →
    /// the fuse gets installed → now it is self-evident to Marco, whose trust in you drops.
    /// </summary>
    public class BetrayalPlayModeTests
    {
        private const string Player = CharacterIdentity.PlayerId;

        [TearDown]
        public void TearDown() => RoundManager.SeedOverride = null;

        private static void Teleport(Component player, Vector3 pos)
        {
            var cc = player.GetComponent<CharacterController>();
            cc.enabled = false;
            player.transform.position = pos;
            cc.enabled = true;
        }

        [UnityTest]
        public IEnumerator BetrayalDemo()
        {
            RoundManager.SeedOverride = 4242;
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return null;

            var round = RoundManager.Instance;
            var world = round.World;
            var npc = AgentController.All.ToDictionary(a => a.AgentId);
            var player = Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).Single(c => c.CharacterId == Player);
            foreach (var a in npc.Values)
            {
                a.GetComponent<NpcRoutine>().Paused = true;
                a.GetComponent<NpcController>().Stop();
                a.GetComponent<NpcGossip>().Paused = true;
            }
            void Put(string id, Vector3 p) => npc[id].GetComponent<NavMeshAgent>().Warp(p);
            var lobbyA = new Vector3(-2f, 0, 0.6f); var lobbyB = new Vector3(2.2f, 0, 0.9f); var lobbyC = new Vector3(1.6f, 0, -0.4f);
            var loungeA = new Vector3(10.4f, 0, -2.6f); var loungeB = new Vector3(11f, 0, -2.2f); var loungeC = new Vector3(9.6f, 0, -3.6f);

            // Get the fuse.
            Put("npc_marco", lobbyA); Put("npc_iris", lobbyB);
            Put("npc_kade", loungeA); Put("npc_tomas", loungeB); Put("npc_vivian", loungeC);
            Teleport(player, new Vector3(-10.5f, 0.05f, -1.8f));
            yield return new WaitForSeconds(0.5f);
            Assert.IsTrue(world.TryPickUpItem(Player, "elevator_fuse", out var r0), r0);

            // 1. The pact, made in the lobby with Iris watching.
            Teleport(player, new Vector3(0f, 0.05f, -2f));
            yield return new WaitForSeconds(0.5f);
            var promises = round.Promises;
            var p = promises.Propose(Player, "npc_marco", CommitmentTerm.Give("elevator_fuse", Deadline.BeforeEvent(WorldEventType.ElevatorOperational)),
                                     null, null, PromiseSource.PlayerUI, out var r1);
            Assert.IsNotNull(p, r1);
            Assert.IsTrue(npc["npc_marco"].Mind.ConsiderPromise(p, out var why), why);
            Assert.IsTrue(promises.Accept(p.promiseId, "npc_marco", out r1), r1);
            CollectionAssert.Contains(p.witnesses, "npc_iris");

            // 2. Marco leaves; Kade comes in; the fuse goes to Kade in front of Iris.
            Put("npc_marco", loungeA); Put("npc_kade", lobbyA);
            yield return new WaitForSeconds(0.5f);
            int kadeBefore = npc["npc_kade"].Relationships.TrustScore(Player);
            int marcoBefore = npc["npc_marco"].Relationships.TrustScore(Player);
            Assert.IsTrue(world.TryGiveItem(Player, "npc_kade", "elevator_fuse", out var r2), r2);

            Assert.AreEqual(PromiseStatus.Broken, p.status);
            Assert.IsTrue(p.informedOfVerdict.Contains("npc_iris"));
            Assert.IsFalse(p.informedOfVerdict.Contains("npc_marco"));
            Assert.IsFalse(p.informedOfVerdict.Contains("npc_kade"));
            Assert.Greater(npc["npc_kade"].Relationships.TrustScore(Player), kadeBefore, "Kade's trust in you rises");
            var irisBelief = npc["npc_iris"].Beliefs.Get(Player, ClaimPredicate.Broke, p.promiseId);
            Assert.IsNotNull(irisBelief);

            // 3. Tomas walks in; Iris gossips the betrayal to him.
            Put("npc_tomas", lobbyC);
            npc["npc_iris"].GetComponent<NpcGossip>().Paused = false;
            Belief tomasBelief = null;
            float end = Time.realtimeSinceStartup + 6f;
            while (tomasBelief == null && Time.realtimeSinceStartup < end)
            {
                tomasBelief = npc["npc_tomas"].Beliefs.Get(Player, ClaimPredicate.Broke, p.promiseId);
                yield return null;
            }
            Assert.IsNotNull(tomasBelief, "Iris should tell Tomas");
            CollectionAssert.AreEqual(new[] { "npc_iris" }, tomasBelief.primaryChain);
            Assert.Less(tomasBelief.Expectation, irisBelief.Expectation, "second-hand: discounted");

            // 4. Kade installs the fuse: now Marco realises.
            Assert.AreEqual(marcoBefore, npc["npc_marco"].Relationships.TrustScore(Player), "Marco still doesn't know");
            Assert.IsTrue(world.TryInstallItem("npc_kade", "elevator_fuse", "install_fuse", "Lobby", out var r3), r3);
            Assert.IsTrue(p.creditorInformed);
            Assert.Less(npc["npc_marco"].Relationships.TrustScore(Player), marcoBefore);

            Debug.Log($"[LIFTPACT TEST] {p.Dsl} → {p.status}; informed: {string.Join(",", p.informedOfVerdict)}; " +
                      $"Iris {irisBelief.opinion}; Tomas {tomasBelief.opinion}; Kade trust {kadeBefore}→{npc["npc_kade"].Relationships.TrustScore(Player)}; " +
                      $"Marco trust {marcoBefore}→{npc["npc_marco"].Relationships.TrustScore(Player)}");
        }
    }
}

using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 3 acceptance ("gossip demo") in the real scene: the player tells Iris (no evidence) that Kade took the
    /// fuse → Iris gossips to Tomas on her own → Tomas's belief has the chain You → Iris with high uncertainty →
    /// the player then shows Iris the real evidence → her confidence jumps.
    /// </summary>
    public class GossipPlayModeTests
    {
        private const string Player = CharacterIdentity.PlayerId;

        [TearDown]
        public void TearDown() => RoundManager.SeedOverride = null;

        private static void Teleport(CharacterIdentity player, Vector3 pos)
        {
            var cc = player.GetComponent<CharacterController>();
            cc.enabled = false;
            player.transform.position = pos;
            cc.enabled = true;
        }

        [UnityTest]
        public IEnumerator GossipDemo_ChainThenProof()
        {
            RoundManager.SeedOverride = 4242;
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return null;

            var round = RoundManager.Instance;
            var world = round.World;
            var agents = AgentController.All.ToDictionary(a => a.AgentId);
            var player = Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).Single(c => c.CharacterId == Player);

            // Stage: freeze routines; Kade + player in storage (fuse is there), Iris + Tomas in the lobby, others in the lounge.
            foreach (var a in agents.Values)
            {
                a.GetComponent<NpcRoutine>().Paused = true;
                a.GetComponent<NpcController>().Stop();
                a.GetComponent<NpcGossip>().Paused = a.AgentId != "npc_iris"; // only Iris gossips in this demo
            }
            agents["npc_kade"].GetComponent<NavMeshAgent>().Warp(new Vector3(-11f, 0, -2.5f));
            agents["npc_iris"].GetComponent<NavMeshAgent>().Warp(new Vector3(-2f, 0, 0.6f));
            agents["npc_tomas"].GetComponent<NavMeshAgent>().Warp(new Vector3(9.6f, 0, -3.6f)); // lounge: out of earshot for now
            agents["npc_marco"].GetComponent<NavMeshAgent>().Warp(new Vector3(10.4f, 0, -2.6f));
            agents["npc_vivian"].GetComponent<NavMeshAgent>().Warp(new Vector3(11f, 0, -2.2f));
            Teleport(player, new Vector3(-10.5f, 0.05f, -1.8f));
            yield return new WaitForSeconds(0.6f);

            Assert.IsTrue(world.TryPickUpItem("npc_kade", "elevator_fuse", out var r1), r1); // the player watches Kade take it
            var pickup = round.Events.History.Last(e => e.type == WorldEventType.ItemPickedUp);

            Teleport(player, new Vector3(0f, 0.05f, -2f));
            yield return new WaitForSeconds(0.6f);
            Assert.AreEqual("Lobby", world.GetCharacterRoom(Player));

            // 1. Rumour: no evidence.
            var rumour = new Claim { subjectId = "npc_kade", predicate = ClaimPredicate.Stole, objectId = "elevator_fuse",
                                     statedConfidence = 0.9f, assertedOpinion = new Opinion(0.9f, 0f, 0.1f, 0.3f) };
            Assert.IsNotNull(round.Exchange.TryShare(Player, "npc_iris", rumour, out var r2), r2);
            var iris = agents["npc_iris"].Beliefs.Get("npc_kade", ClaimPredicate.Stole, "elevator_fuse");
            float irisBefore = iris.Expectation;
            Assert.IsNull(agents["npc_tomas"].Beliefs.Get("npc_kade", ClaimPredicate.Stole, "elevator_fuse"), "Tomas was not there");

            // Tomas walks into the lobby.
            agents["npc_tomas"].GetComponent<NavMeshAgent>().Warp(new Vector3(2.2f, 0, 0.9f));
            yield return new WaitForSeconds(0.4f);
            Assert.AreEqual("Lobby", world.GetCharacterRoom("npc_tomas"));

            // 2. Iris gossips to Tomas by herself (NpcGossip checks every second).
            Belief tomas = null;
            float end = Time.realtimeSinceStartup + 6f;
            while (tomas == null && Time.realtimeSinceStartup < end)
            {
                tomas = agents["npc_tomas"].Beliefs.Get("npc_kade", ClaimPredicate.Stole, "elevator_fuse");
                yield return null;
            }
            Assert.IsNotNull(tomas, "Iris should pass the rumour to Tomas");
            CollectionAssert.AreEqual(new[] { Player, "npc_iris" }, tomas.primaryChain);
            Assert.Greater(tomas.opinion.u, 0.7f, "second-hand rumour: high uncertainty");
            Debug.Log($"[LIFTPACT TEST] Iris {iris.opinion}  Tomas {tomas.opinion}  chain {ClaimText.Chain(tomas.primaryChain, world)}");

            // 3. Proof: the player shows what they saw.
            var proof = new Claim { subjectId = "npc_kade", predicate = ClaimPredicate.Stole, objectId = "elevator_fuse",
                                    statedConfidence = 1f, originEvidenceEventId = pickup.eventId, evidencePresented = true };
            Assert.IsNotNull(round.Exchange.TryShare(Player, "npc_iris", proof, out var r3), r3);
            Assert.Greater(iris.Expectation, 0.85f);
            Assert.Greater(iris.Expectation, irisBefore + 0.3f);
            Debug.Log($"[LIFTPACT TEST] Iris after proof {iris.opinion} (before E {irisBefore:0.00})");
        }
    }
}

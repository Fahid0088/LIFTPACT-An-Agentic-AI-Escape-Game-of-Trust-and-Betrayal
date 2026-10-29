using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Agents.Memory;
using LiftPact.Core;
using LiftPact.DebugTools;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Phase 2 acceptance in the real scene: an item picked up in front of Marco only.</summary>
    public class MemoryPlayModeTests
    {
        [TearDown]
        public void TearDown() => RoundManager.SeedOverride = null;

        [UnityTest]
        public IEnumerator PickupInFrontOfMarcoOnly_OnlyMarcoRemembers()
        {
            RoundManager.SeedOverride = 4242;
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return null;

            Assert.IsNotNull(Object.FindAnyObjectByType<AgentInspector>(), "Agent Inspector must be in the scene");
            var world = RoundManager.Instance.World;
            var agents = AgentController.All.ToList();
            var marco = agents.Single(a => a.AgentId == "npc_marco");
            var iris = agents.Single(a => a.AgentId == "npc_iris");

            // Freeze routines and stage the scene: Marco in the lounge, everyone else in the lobby.
            var lobbySpots = new[] { new Vector3(-2f, 0, 0.6f), new Vector3(2.2f, 0, 0.9f), new Vector3(-1.2f, 0, 3f), new Vector3(1.6f, 0, -0.4f) };
            int s = 0;
            foreach (var a in agents)
            {
                a.GetComponent<NpcRoutine>().Paused = true;
                a.GetComponent<NpcController>().Stop();
                a.GetComponent<NavMeshAgent>().Warp(a == marco ? new Vector3(11f, 0, -2.2f) : lobbySpots[s++]);
            }
            var player = Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).Single(c => c.CharacterId == CharacterIdentity.PlayerId);
            var cc = player.GetComponent<CharacterController>();
            cc.enabled = false;
            player.transform.position = new Vector3(10.4f, 0.05f, -2f);
            cc.enabled = true;

            yield return new WaitForSeconds(0.6f); // RoomLocators report the new rooms
            Assert.AreEqual("Lounge", world.GetCharacterRoom("npc_marco"));
            Assert.AreEqual("Lounge", world.GetCharacterRoom(CharacterIdentity.PlayerId));
            Assert.AreEqual("Lobby", world.GetCharacterRoom("npc_iris"));

            Assert.IsTrue(world.TryPickUpItem(CharacterIdentity.PlayerId, "maintenance_key", out var reason), reason);
            var pickup = RoundManager.Instance.Events.History.Last(e => e.type == WorldEventType.ItemPickedUp);

            Assert.IsTrue(marco.Knowledge.CanKnow(pickup.eventId), "Marco saw it");
            Assert.IsFalse(iris.Knowledge.CanKnow(pickup.eventId), "Iris was in the lobby");

            var result = marco.Retriever.Retrieve(new MemoryQuery { tags = MemoryTags.FromLooseTerms("player, maintenance_key", world) });
            Assert.AreEqual(pickup.eventId, result.items[0].memory.relatedEventId);
            Debug.Log("[LIFTPACT TEST] Marco top memory: " + result.items[0].memory.description);
        }
    }
}

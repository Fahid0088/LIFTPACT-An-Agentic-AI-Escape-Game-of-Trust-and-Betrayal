using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Loads the real hotel scene and checks the Phase 1 acceptance criteria:
    /// NPCs exist and wander, locked doors keep them out, seeding is reproducible, NPCs witness events.
    /// </summary>
    public class NpcPlayModeTests
    {
        private const string SceneName = "Hotel_Greybox";

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            Application.targetFrameRate = -1;
            RoundManager.SeedOverride = null;
        }

        private static IEnumerator LoadRound(int seed)
        {
            RoundManager.SeedOverride = seed;
            SceneManager.LoadScene(SceneName);
            yield return null; // Awake/OnEnable
            yield return null; // Start
        }

        private static WorldState World => RoundManager.Instance.World;

        [UnityTest]
        public IEnumerator FiveNpcs_Wander_ButNeverEnterLockedRooms()
        // Since Phase 5 NPCs may find the key and unlock a door themselves: the rule is "never inside while it is locked".
        {
            yield return LoadRound(4242);
            Assert.AreEqual(5, AgentController.All.Count, "five NPCs expected");
            var spawn = AgentController.All.ToDictionary(a => a.AgentId, a => a.transform.position);

            // Routine choices depend on the frame step (NavMesh arrival / stuck timing). Batch mode runs uncapped
            // (~5000 fps), which no player sees: cap at a normal 60 fps so the check measures behaviour, not timing.
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            Time.timeScale = 4f;
            float end = Time.realtimeSinceStartup + 15f; // ~60 game seconds
            var locked = new HashSet<string> { "Generator", "Security" };
            while (Time.realtimeSinceStartup < end)
            {
                foreach (var npc in AgentController.All)
                {
                    string room = World.GetCharacterRoom(npc.AgentId);
                    string door = room == "Generator" ? "door_generator" : room == "Security" ? "door_security" : null;
                    Assert.IsFalse(door != null && World.IsDoorLocked(door), $"{npc.AgentId} is in {room} while its door is locked");
                }
                yield return null;
            }

            int moved = AgentController.All.Count(a => Vector3.Distance(a.transform.position, spawn[a.AgentId]) > 1f);
            Assert.GreaterOrEqual(moved, 3, "most NPCs should have walked somewhere");
            Application.targetFrameRate = -1;
            int multiStop = AgentController.All.Count(a => a.GetComponent<NpcRoutine>().DestinationHistory.Count >= 2);
            Assert.GreaterOrEqual(multiStop, 3, "most NPCs should have chosen more than one destination");
        }

        [UnityTest]
        public IEnumerator SameSeed_ReplaysSetupAndFirstDestinations()
        {
            var runs = new List<string>();
            for (int run = 0; run < 2; run++)
            {
                yield return LoadRound(777);
                float end = Time.realtimeSinceStartup + 5f;
                while (Time.realtimeSinceStartup < end &&
                       AgentController.All.Any(a => a.GetComponent<NpcRoutine>().DestinationHistory.Count == 0))
                    yield return null;

                var setup = RoundManager.Instance.Setup;
                string firstDestinations = string.Join(",", AgentController.All.OrderBy(a => a.AgentId)
                    .Select(a => a.AgentId + ">" + a.GetComponent<NpcRoutine>().DestinationHistory.FirstOrDefault()));
                string objectives = string.Join(",", setup.agents.Select(a => a.objectiveId));
                runs.Add($"{setup.saboteurId}|{objectives}|{firstDestinations}");
            }
            Debug.Log("[LIFTPACT TEST] run fingerprint: " + runs[0]);
            Assert.AreEqual(runs[0], runs[1]);
            StringAssert.DoesNotContain(">,", runs[0] + ",", "every NPC should have picked a first destination");
        }

        [UnityTest]
        public IEnumerator UnlockingGeneratorDoor_LetsNpcsIn()
        {
            yield return LoadRound(4242);
            Assert.IsTrue(World.TryUnlockDoor(CharacterIdentity.PlayerId, "door_generator", null, out _));

            Time.timeScale = 6f;
            float end = Time.realtimeSinceStartup + 40f; // ~240 game seconds
            bool entered = false;
            while (!entered && Time.realtimeSinceStartup < end)
            {
                entered = AgentController.All.Any(a => World.GetCharacterRoom(a.AgentId) == "Generator");
                yield return null;
            }
            Assert.IsTrue(entered, "an NPC (e.g. Marco, who prefers the generator room) should enter once unlocked");
        }

        [UnityTest]
        public IEnumerator NpcsInLobby_WitnessEvidencePickup()
        {
            yield return LoadRound(4242);
            yield return new WaitForSeconds(0.5f); // RoomLocators report rooms; NPCs are still in the lobby

            World.SetCharacterRoom(CharacterIdentity.PlayerId, "Lobby");
            Assert.IsTrue(World.TryPickUpItem(CharacterIdentity.PlayerId, "torn_guest_note", out var reason), reason);
            var e = RoundManager.Instance.Events.History.Last(x => x.type == WorldEventType.EvidenceDiscovered);
            Assert.IsTrue(e.witnesses.Any(w => w.StartsWith("npc_")), "NPCs in the lobby should be witnesses");
            Debug.Log("[LIFTPACT TEST] witnesses: " + string.Join(",", e.witnesses));
        }
    }
}

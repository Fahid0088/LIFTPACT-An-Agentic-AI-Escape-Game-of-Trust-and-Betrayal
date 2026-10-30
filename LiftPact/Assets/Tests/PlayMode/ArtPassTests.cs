using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.Networking;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Phase 9: the art pass stays decoration. No colliders, a valid NavMesh, a light budget, working state swaps.</summary>
    public class ArtPassTests
    {
        [TearDown]
        public void TearDown()
        {
            RoundManager.SeedOverride = null;
            LlmService.EnabledOverride = null;
        }

        private static IEnumerator Load()
        {
            RoundManager.SeedOverride = 4242;
            LlmService.EnabledOverride = false;
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return new WaitForSeconds(0.3f);
            foreach (var d in UnityEngine.Object.FindObjectsByType<NpcBrainDriver>(FindObjectsSortMode.None)) d.Paused = true;
        }

        [UnityTest]
        public IEnumerator ArtHasNoColliders_AndAllRoomsStayReachable()
        {
            yield return Load();
            var art = GameObject.Find("Art");
            Assert.IsNotNull(art, "The scene should be the art build.");
            Assert.IsEmpty(art.GetComponentsInChildren<Collider>(true).Select(c => c.name), "Art must not add colliders.");

            foreach (var zone in RoomZone.All.Where(z => z.RoomId != "Elevator"))
            {
                Assert.IsTrue(NavMesh.SamplePosition(zone.transform.position, out var hit, 4f, NavMesh.AllAreas), zone.RoomId + " has no NavMesh");
                Assert.Greater(hit.distance, -1f);
            }
        }

        [UnityTest]
        public IEnumerator LightBudget_NeverExceedsEight()
        {
            yield return Load();
            var player = UnityEngine.Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).Single(c => c.CharacterId == CharacterIdentity.PlayerId);
            var cc = player.GetComponent<CharacterController>();
            foreach (var pos in new[] { new Vector3(0f, 0.05f, 0f), new Vector3(-11f, 0.05f, 3f), new Vector3(11f, 0.05f, -3f), new Vector3(0f, 0.05f, 5f) })
            {
                cc.enabled = false;
                player.transform.position = pos;
                cc.enabled = true;
                yield return null;
                yield return null;
                int on = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Count(l => l.enabled);
                Assert.LessOrEqual(on, LightBudget.MaxPointLights + 1 + 1, $"Too many lights at {pos}"); // + flashlight + elevator car
            }
        }

        [UnityTest]
        public IEnumerator PowerOn_SwapsTheBakedLighting()
        {
            yield return Load();
            Assume.That(LightmapSettings.lightmaps.Length, Is.GreaterThan(0), "No bake in this scene.");
            string before = LightmapSettings.lightmaps[0].lightmapColor.name;
            var probesBefore = LightmapSettings.lightProbes.bakedProbes[0];
            RoundManager.Instance.World.CompleteRepair(CharacterIdentity.PlayerId, "restore_power", "Power", "Generator");
            yield return null;
            StringAssert.Contains("Blackout", before);
            StringAssert.Contains("Powered", LightmapSettings.lightmaps[0].lightmapColor.name);
            Assert.AreNotEqual(probesBefore, LightmapSettings.lightProbes.bakedProbes[0]);
        }

        [UnityTest]
        public IEnumerator Audio_HasEveryClip_AndTheMixerRoutes()
        {
            yield return Load();
            var audio = UnityEngine.Object.FindAnyObjectByType<AudioDirector>();
            Assert.IsNotNull(audio);
            Assert.IsTrue(audio.isActiveAndEnabled);
            var sources = audio.GetComponentsInChildren<AudioSource>();
            Assert.GreaterOrEqual(sources.Length, 8);
            Assert.IsTrue(sources.All(s => s.outputAudioMixerGroup != null), "All game audio goes through a mixer group.");
            Assert.AreEqual(3, new[] { "Blackout", "Powered", "Finale" }.Count(n => sources[0].outputAudioMixerGroup.audioMixer.FindSnapshot(n) != null));
        }

        [UnityTest]
        public IEnumerator VfxAndMood_FollowTheWorld()
        {
            yield return Load();
            var world = RoundManager.Instance.World;
            var mood = UnityEngine.Object.FindAnyObjectByType<MoodDirector>();
            Assert.IsTrue(mood.isActiveAndEnabled);
            var volumes = mood.GetComponentsInChildren<UnityEngine.Rendering.Volume>();
            float Weight(string n) => volumes.Single(v => v.name == n).weight;
            Assert.AreEqual(1f, Weight("Mood_Blackout"), 0.01f);
            Assert.AreEqual(0f, Weight("Mood_Tension"), 0.01f);

            world.CompleteRepair(CharacterIdentity.PlayerId, "install_fuse", "Fuse", "Lobby");
            yield return null;
            var fx = UnityEngine.Object.FindAnyObjectByType<VfxDirector>();
            Assert.Greater(fx.GetComponentsInChildren<ParticleSystem>().Single(p => p.name == "Vfx_Sparks").particleCount, 0, "Installing the fuse should spark.");

            world.CompleteRepair(CharacterIdentity.PlayerId, "restore_power", "Power", "Generator");
            yield return new WaitForSeconds(3f);
            Assert.IsTrue(fx.GetComponentsInChildren<ParticleSystem>().Single(p => p.name == "Vfx_GeneratorSmoke").isPlaying, "The generator should smoke.");
            Assert.AreEqual(1f, Weight("Mood_Powered"), 0.01f);
            Assert.AreEqual(0f, Weight("Mood_Blackout"), 0.01f);
        }

        /// <summary>Perf numbers for docs/perf.md. Only with LIFTPACT_PERF set: it logs, it doesn't gate.</summary>
        [UnityTest]
        public IEnumerator MeasurePerf()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LIFTPACT_PERF"))) { Assert.Ignore("Set LIFTPACT_PERF to measure."); yield break; }
            yield return Load();
            var player = UnityEngine.Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).Single(c => c.CharacterId == CharacterIdentity.PlayerId);
            var cam = player.GetComponentInChildren<Camera>();
            var cc = player.GetComponent<CharacterController>();
            var rt = new RenderTexture(1920, 1080, 24);
            var old = cam.targetTexture;
            cam.targetTexture = rt; // the camera renders itself once a frame, at full-HD
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            using var draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            using var batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            using var setPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            using var tris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            foreach (bool powered in new[] { false, true })
            {
                if (powered)
                {
                    RoundManager.Instance.World.CompleteRepair(CharacterIdentity.PlayerId, "restore_power", "Power", "Generator");
                    yield return new WaitForSeconds(1f);
                }
                foreach (var (name, pos, yaw) in new[]
                {
                    ("lobby", new Vector3(0f, 0.05f, -5.2f), 0f), ("reception", new Vector3(1.5f, 0.05f, 0.5f), 215f), ("generator", new Vector3(-8f, 0.05f, 1.2f), 300f),
                    ("storage", new Vector3(-8f, 0.05f, -1.2f), 245f), ("security", new Vector3(8f, 0.05f, 1.2f), 60f), ("lounge", new Vector3(8f, 0.05f, -1.2f), 115f),
                })
                {
                    cc.enabled = false;
                    player.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
                    cc.enabled = true;
                    yield return null;
                    const int frames = 240;
                    long maxDraws = 0, maxBatches = 0, maxSetPass = 0, maxTris = 0;
                    float start = Time.realtimeSinceStartup;
                    for (int i = 0; i < frames; i++)
                    {
                        yield return null;
                        maxDraws = Math.Max(maxDraws, draws.LastValue);
                        maxBatches = Math.Max(maxBatches, batches.LastValue);
                        maxSetPass = Math.Max(maxSetPass, setPass.LastValue);
                        maxTris = Math.Max(maxTris, tris.LastValue);
                    }
                    float ms = (Time.realtimeSinceStartup - start) / frames * 1000f;
                    Debug.Log($"[LIFTPACT PERF] {name}/{(powered ? "on" : "off")}: {ms:0.0} ms ({1000f / ms:0} fps) draws={maxDraws} batches={maxBatches} setpass={maxSetPass} tris={maxTris}");
                }
            }
            cam.targetTexture = old;
            rt.Release();
        }
    }
}

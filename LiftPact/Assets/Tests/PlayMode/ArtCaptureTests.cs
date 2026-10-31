using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.Networking;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Renders every room, blackout and powered, to docs/screenshots/&lt;tag&gt;_&lt;room&gt;_&lt;state&gt;.png.
    /// Runs only when LIFTPACT_SHOT_TAG is set (it writes outside the project's Assets), so normal test runs skip it:
    ///   LIFTPACT_SHOT_TAG=before Unity.exe -batchmode -runTests -testPlatform PlayMode -testFilter ArtCaptureTests ...
    /// </summary>
    public class ArtCaptureTests
    {
        private static readonly (string name, Vector3 pos, float yaw, float pitch)[] Views =
        {
            ("lobby", new Vector3(0f, 0.05f, -5.2f), 0f, 4f),
            ("lobby_reception", new Vector3(1.5f, 0.05f, 0.5f), 215f, 8f),
            ("elevator", new Vector3(0f, 0.05f, 2.2f), 0f, -4f),
            ("generator", new Vector3(-8f, 0.05f, 1.2f), 300f, 6f),
            ("storage", new Vector3(-8f, 0.05f, -1.2f), 245f, 6f),
            ("security", new Vector3(8f, 0.05f, 1.2f), 60f, 6f),
            ("lounge", new Vector3(8f, 0.05f, -1.2f), 115f, 6f),
        };

        [TearDown]
        public void TearDown()
        {
            RoundManager.SeedOverride = null;
            LlmService.EnabledOverride = null;
        }

        private static void Save(Camera cam, string path)
        {
            var rt = new RenderTexture(1280, 720, 24);
            var old = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            cam.targetTexture = old;
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
            rt.Release();
        }

        [UnityTest]
        public IEnumerator CaptureEveryRoom()
        {
            string tag = Environment.GetEnvironmentVariable("LIFTPACT_SHOT_TAG");
            if (string.IsNullOrEmpty(tag)) { Assert.Ignore("Set LIFTPACT_SHOT_TAG to capture screenshots."); yield break; }
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "docs", "screenshots"));
            Directory.CreateDirectory(dir);

            RoundManager.SeedOverride = 4242;
            LlmService.EnabledOverride = false;
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return new WaitForSeconds(0.5f);
            foreach (var d in UnityEngine.Object.FindObjectsByType<NpcBrainDriver>(FindObjectsSortMode.None)) d.Paused = true;

            var player = UnityEngine.Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).Single(c => c.CharacterId == CharacterIdentity.PlayerId);
            var cam = player.GetComponentInChildren<Camera>();
            var cc = player.GetComponent<CharacterController>();
            foreach (bool powered in new[] { false, true })
            {
                if (powered)
                {
                    RoundManager.Instance.World.CompleteRepair(CharacterIdentity.PlayerId, "restore_power", "Power", "Generator");
                    yield return new WaitForSeconds(3f);
                }
                foreach (var v in Views)
                {
                    cc.enabled = false;
                    player.transform.SetPositionAndRotation(v.pos, Quaternion.Euler(0f, v.yaw, 0f));
                    cam.transform.parent.localEulerAngles = new Vector3(v.pitch, 0f, 0f);
                    cc.enabled = true;
                    yield return null;
                    yield return null;
                    Save(cam, Path.Combine(dir, $"{tag}_{v.name}_{(powered ? "powered" : "blackout")}.png"));
                }
            }
            // The dialogue portrait, framed the way DialogueController frames it, for every NPC.
            foreach (var npc in UnityEngine.Object.FindObjectsByType<NpcAnimator>(FindObjectsSortMode.None))
            {
                var head = npc.HeadBone.position + Vector3.up * 0.08f;
                var shot = new GameObject("Portrait").AddComponent<Camera>();
                shot.fieldOfView = 28f;
                shot.nearClipPlane = 0.05f;
                shot.farClipPlane = 12f;
                shot.clearFlags = CameraClearFlags.SolidColor;
                shot.backgroundColor = Color.Lerp(new Color(0.06f, 0.06f, 0.1f), npc.GetComponent<AgentController>().Profile.signatureColor, 0.25f);
                shot.transform.position = head + npc.transform.forward * 1.15f + Vector3.up * 0.05f;
                shot.transform.LookAt(head - Vector3.up * 0.1f);
                yield return null;
                Save(shot, Path.Combine(dir, $"{tag}_portrait_{npc.GetComponent<AgentController>().Profile.displayName.Split(' ').Last()}.png"));
                UnityEngine.Object.Destroy(shot.gameObject);
            }
            Debug.Log($"[LIFTPACT TEST] screenshots '{tag}' in {dir}");
        }
    }
}

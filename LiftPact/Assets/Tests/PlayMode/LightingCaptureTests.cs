using System.Collections;
using System.IO;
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
    /// Renders the player's view at runtime (real lighting, ambient, post-processing) to PNGs and measures
    /// brightness, so "too dark" is checked with numbers instead of guesses. Output: persistentDataPath/captures.
    /// Regression gate: average luminance per view must stay above the readability floor from
    /// MasterPrompts/04_ART_AND_UI_DIRECTION.md (blackout ≥ 0.08, powered ≥ 0.15).
    /// </summary>
    public class LightingCaptureTests
    {
        [TearDown]
        public void TearDown() => RoundManager.SeedOverride = null;

        private static float Capture(Camera cam, string name)
        {
            var rt = new RenderTexture(960, 540, 24);
            var old = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
            tex.Apply();
            cam.targetTexture = old;
            RenderTexture.active = null;

            string dir = Path.Combine(Application.persistentDataPath, "captures");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
            float lum = tex.GetPixels().Average(c => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b);
            Object.Destroy(tex);
            rt.Release();
            Debug.Log($"[LIFTPACT TEST] CAPTURE {name}: mean luminance {lum:0.000}");
            return lum;
        }

        [UnityTest]
        public IEnumerator CaptureRooms_UnpoweredAndPowered() => CaptureRooms("");

        /// <summary>The same gate on the "Web" quality level (cheaper shadows and lights), which the Web build uses by default.</summary>
        [UnityTest]
        public IEnumerator CaptureRooms_WebQuality()
        {
            int web = System.Array.IndexOf(QualitySettings.names, "Web");
            Assert.GreaterOrEqual(web, 0, "No \"Web\" quality level: run LiftPact ▸ Create Web Quality Level.");
            int before = QualitySettings.GetQualityLevel();
            QualitySettings.SetQualityLevel(web, true);
            try { yield return CaptureRooms("web_"); }
            finally { QualitySettings.SetQualityLevel(before, true); }
        }

        private IEnumerator CaptureRooms(string prefix)
        {
            RoundManager.SeedOverride = 4242;
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return new WaitForSeconds(0.5f);
            foreach (var d in Object.FindObjectsByType<NpcBrainDriver>(FindObjectsSortMode.None)) d.Paused = true;

            var player = Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).Single(c => c.CharacterId == CharacterIdentity.PlayerId);
            var cam = player.GetComponentInChildren<Camera>();
            var cc = player.GetComponent<CharacterController>();
            var views = new (string name, Vector3 pos, float yaw)[]
            {
                ("lobby", new Vector3(0, 0.05f, -4.5f), 0), ("storage", new Vector3(-8.5f, 0.05f, -3f), 270),
                ("lounge", new Vector3(8.5f, 0.05f, -3f), 90), ("lobby_side", new Vector3(5f, 0.05f, 4f), 220)
            };

            var results = new System.Collections.Generic.List<string>();
            var tooDark = new System.Collections.Generic.List<string>();
            foreach (bool powered in new[] { false, true })
            {
                if (powered) RoundManager.Instance.World.CompleteRepair(CharacterIdentity.PlayerId, "restore_power", "Power", "Generator");
                yield return null;
                foreach (var v in views)
                {
                    cc.enabled = false;
                    player.transform.SetPositionAndRotation(v.pos, Quaternion.Euler(0, v.yaw, 0));
                    cc.enabled = true;
                    yield return null;
                    yield return null;
                    float lum = Capture(cam, $"{prefix}{v.name}_{(powered ? "powered" : "unpowered")}");
                    results.Add($"{v.name}/{(powered ? "on" : "off")}={lum:0.000}");
                    if (lum < (powered ? 0.15f : 0.08f)) tooDark.Add($"{v.name}/{(powered ? "on" : "off")}={lum:0.000}");
                }
            }
            Debug.Log($"[LIFTPACT TEST] CAPTURE SUMMARY {prefix}" + string.Join(" ", results) + " dir=" + Path.Combine(Application.persistentDataPath, "captures"));
            Assert.IsEmpty(tooDark, "Views below the readability floor: " + string.Join(", ", tooDark));
        }
    }
}

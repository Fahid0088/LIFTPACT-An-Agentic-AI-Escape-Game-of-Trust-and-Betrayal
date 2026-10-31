#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;

namespace LiftPact.Tests
{
    /// <summary>
    /// The silhouette test (04 §3: "the five NPCs must read at a glance"), in numbers: each character is rendered black on
    /// white in its idle pose, and no two masks may overlap too closely. With LIFTPACT_SHOT_TAG set it also writes the
    /// lineup, silhouette and pose sheets to docs/screenshots.
    /// </summary>
    public class CharacterTests
    {
        private static readonly string[] Names = { "Marco", "Iris", "Vivian", "Tomas", "Kade" };
        private const float MaxOverlap = 0.86f;

        private static int sceneNumber;
        private Scene scene;
        private Light sun;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            scene = SceneManager.CreateScene("CharacterTest" + sceneNumber++);
            SceneManager.SetActiveScene(scene);
            // An earlier test may have left the hotel loaded, and it would be in every shot.
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                var other = SceneManager.GetSceneAt(i);
                if (other != scene && other.isLoaded) yield return SceneManager.UnloadSceneAsync(other);
            }
            RenderSettings.fog = false;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.45f);
            var probe = new UnityEngine.Rendering.SphericalHarmonicsL2();
            probe.AddAmbientLight(new Color(0.45f, 0.45f, 0.45f));
            RenderSettings.ambientProbe = probe;
            sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.6f;
            sun.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
            yield return null;
        }

        private static GameObject Spawn(string name, Vector3 at, float yaw = 180f)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Art/Characters/{name}.prefab");
            Assert.IsNotNull(prefab, $"{name}: run LiftPact ▸ Build Character Prefabs");
            return UnityEngine.Object.Instantiate(prefab, at, Quaternion.Euler(0f, yaw, 0f));
        }

        private static Camera MakeCamera(Vector3 at, Vector3 lookAt, Color background, float size)
        {
            var cam = new GameObject("Camera").AddComponent<Camera>();
            cam.transform.position = at;
            cam.transform.LookAt(lookAt);
            cam.orthographic = true;
            cam.orthographicSize = size;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = background;
            cam.enabled = false;
            return cam;
        }

        private static Texture2D Grab(Camera cam, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            cam.targetTexture = null;
            RenderTexture.active = null;
            rt.Release();
            return tex;
        }

        private static void Blacken(GameObject go)
        {
            var black = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            black.SetColor("_BaseColor", Color.black);
            foreach (var r in go.GetComponentsInChildren<Renderer>()) r.sharedMaterial = black;
        }

        [UnityTest]
        public IEnumerator EveryCharacter_IsOneDrawCall_Human_AndHasItsAnimations()
        {
            foreach (string name in Names)
            {
                var go = Spawn(name, Vector3.zero);
                var animator = go.GetComponent<Animator>();
                Assert.IsTrue(animator.isHuman, name);
                Assert.IsNotNull(animator.GetBoneTransform(HumanBodyBones.Head), name);
                Assert.IsFalse(animator.applyRootMotion, name + ": NavMesh moves the characters, not the clips.");
                var smr = go.GetComponentsInChildren<SkinnedMeshRenderer>();
                Assert.AreEqual(1, smr.Length, name);
                Assert.AreEqual(1, smr[0].sharedMesh.subMeshCount, name);
                Assert.AreEqual(1, smr[0].sharedMaterials.Length, name);
                var clips = animator.runtimeAnimatorController.animationClips;
                Assert.Greater(clips.Length, 8, name);
                UnityEngine.Object.Destroy(go);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator Silhouettes_AreDistinct()
        {
            const int W = 200, H = 440;
            var masks = new Dictionary<string, bool[]>();
            var heights = new Dictionary<string, float>();
            foreach (string name in Names)
            {
                var go = Spawn(name, Vector3.zero);
                Blacken(go);
                yield return null;
                yield return new WaitForSeconds(0.3f);
                var cam = MakeCamera(new Vector3(0f, 1.1f, -5f), new Vector3(0f, 1.1f, 0f), Color.white, 1.1f);
                var tex = Grab(cam, W, H);
                var px = tex.GetPixels();
                masks[name] = px.Select(c => c.grayscale < 0.5f).ToArray();
                int top = -1;
                for (int y = H - 1; y >= 0 && top < 0; y--)
                    for (int x = 0; x < W; x++)
                        if (masks[name][y * W + x]) { top = y; break; }
                heights[name] = top / (float)H * 2.2f;
                UnityEngine.Object.Destroy(tex);
                UnityEngine.Object.Destroy(cam.gameObject);
                UnityEngine.Object.Destroy(go);
                yield return null;
            }

            var lines = new List<string>();
            var tooClose = new List<string>();
            for (int a = 0; a < Names.Length; a++)
                for (int b = a + 1; b < Names.Length; b++)
                {
                    int both = 0, either = 0;
                    var ma = masks[Names[a]];
                    var mb = masks[Names[b]];
                    for (int i = 0; i < ma.Length; i++)
                    {
                        if (ma[i] && mb[i]) both++;
                        if (ma[i] || mb[i]) either++;
                    }
                    float iou = both / (float)Mathf.Max(1, either);
                    lines.Add($"{Names[a]}/{Names[b]}={iou:0.00}");
                    if (iou > MaxOverlap) tooClose.Add($"{Names[a]}/{Names[b]}={iou:0.00}");
                }
            Debug.Log("[LIFTPACT TEST] SILHOUETTE overlap " + string.Join(" ", lines) + " | heights " + string.Join(" ", heights.Select(h => $"{h.Key}={h.Value:0.00}")));
            foreach (var kv in heights) Assert.Greater(kv.Value, 1.3f, kv.Key + " looks collapsed: is the rig retargeting?");
            Assert.IsEmpty(tooClose, "Silhouettes too alike");
        }

        /// <summary>Lineup, silhouettes and a pose sheet for a person to judge. Only with LIFTPACT_SHOT_TAG.</summary>
        [UnityTest]
        public IEnumerator CaptureSheets()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LIFTPACT_SHOT_TAG"))) { Assert.Ignore("Set LIFTPACT_SHOT_TAG to capture."); yield break; }
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "docs", "screenshots"));
            Directory.CreateDirectory(dir);
            void Save(Camera c, string file, int w, int h)
            {
                var tex = Grab(c, w, h);
                File.WriteAllBytes(Path.Combine(dir, file), tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
            }

            var row = Names.Select((n, i) => Spawn(n, new Vector3((i - 2) * 1.05f, 0f, 0f))).ToList();
            yield return new WaitForSeconds(0.4f);
            var cam = MakeCamera(new Vector3(0f, 1.05f, -6f), new Vector3(0f, 1.05f, 0f), new Color(0.09f, 0.08f, 0.1f), 1.35f);
            Save(cam, "characters_lineup.png", 1280, 640);
            foreach (var go in row) { go.transform.rotation = Quaternion.identity; }
            yield return null;
            Save(cam, "characters_lineup_back.png", 1280, 640);
            foreach (var go in row) { go.transform.rotation = Quaternion.Euler(0f, 180f, 0f); Blacken(go); }
            cam.backgroundColor = Color.white;
            yield return null;
            Save(cam, "characters_silhouette.png", 1280, 640);
            foreach (var go in row) UnityEngine.Object.Destroy(go);
            UnityEngine.Object.Destroy(cam.gameObject);
            yield return null;

            // One column per pose, two characters.
            var poses = new (string label, Action<Animator> set)[]
            {
                ("idle", a => { }), ("walk", a => a.SetFloat(NpcAnimator.SpeedParam, 1.6f)), ("talk", a => a.SetInteger(NpcAnimator.PoseParam, (int)NpcPose.Talk)),
                ("work", a => a.SetInteger(NpcAnimator.PoseParam, (int)NpcPose.Work)), ("sit", a => a.SetInteger(NpcAnimator.PoseParam, (int)NpcPose.Sit)),
                ("cheer", a => a.SetInteger(NpcAnimator.PoseParam, (int)NpcPose.Cheer)), ("defeated", a => a.SetInteger(NpcAnimator.PoseParam, (int)NpcPose.Defeated)),
                ("point", a => a.SetTrigger(NpcAnimator.PointParam)),
            };
            var sheet = new List<GameObject>();
            for (int i = 0; i < poses.Length; i++)
            {
                var m = Spawn(i % 2 == 0 ? "Marco" : "Vivian", new Vector3((i - 3.5f) * 0.95f, 0f, 0f), 160f);
                poses[i].set(m.GetComponent<Animator>());
                sheet.Add(m);
            }
            yield return new WaitForSeconds(0.55f);
            cam = MakeCamera(new Vector3(0f, 1.05f, -6f), new Vector3(0f, 1.05f, 0f), new Color(0.09f, 0.08f, 0.1f), 1.15f);
            Save(cam, "characters_poses.png", 1600, 480);
            foreach (var go in sheet) UnityEngine.Object.Destroy(go);
            UnityEngine.Object.Destroy(cam.gameObject);
        }
    }
}
#endif

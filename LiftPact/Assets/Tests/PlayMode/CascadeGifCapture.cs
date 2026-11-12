using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Core;
using LiftPact.Experiments;
using LiftPact.Experiments.Personas;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Frames for the itch.io GIF of the betrayal cascade (demo 7), with each NPC's standing per frame. Runs only with LIFTPACT_GIF=1.
    /// analysis/make_cascade_gif.py turns the frames into the GIF. Output: persistentDataPath/cascade_gif.
    /// </summary>
    public class CascadeGifCapture
    {
        [Serializable] private class Row { public string npc; public int trust; public float broke; public string how; }
        [Serializable] private class Frame { public string file; public float t; public string caption; public List<Row> rows = new List<Row>(); }
        [Serializable] private class Frames { public List<Frame> frames = new List<Frame>(); }

        [TearDown]
        public void TearDown()
        {
            Experiment.Current = null;
            Time.timeScale = 1f;
            Time.captureDeltaTime = 0f;
        }

        [UnityTest]
        public IEnumerator CaptureBetrayalCascade()
        {
            if (Environment.GetEnvironmentVariable("LIFTPACT_GIF") != "1") Assert.Ignore("Set LIFTPACT_GIF=1 to capture the GIF frames.");
            var settings = DemoDirector.SettingsFor(ScenarioLibrary.Load("demo7_betrayal_cascade"));
            settings.timeScale = 1f;
            settings.frameStep = 0.02f;
            settings.roundSeconds = 240f;
            Experiment.Current = settings;
            SceneManager.LoadScene(ExperimentBatch.SceneName);
            yield return null;
            yield return null;

            string dir = Path.Combine(Application.persistentDataPath, "cascade_gif");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            var round = RoundManager.Instance;
            var player = UnityEngine.Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).Single(c => c.CharacterId == CharacterIdentity.PlayerId);
            // The player's own eye (the main camera), so name labels face it the right way round.
            var cam = player.GetComponentInChildren<Camera>();
            var rt = new RenderTexture(640, 360, 24);
            var tex = new Texture2D(640, 360, TextureFormat.RGB24, false);
            var output = new Frames();
            float next = 0f, stopAt = float.MaxValue;
            var learnedHow = new Dictionary<string, string>();

            while (round.GameTime < stopAt && round.GameTime < settings.roundSeconds)
            {
                yield return null;
                if (round.GameTime < next) continue;
                next = round.GameTime + 2f;
                var key = round.GetComponent<ExperimentDirector>().Persona?.KeyAct;
                if (key != null && stopAt == float.MaxValue) stopAt = round.GameTime + 60f;

                // From the player's eye toward the people in the room (or straight ahead when alone).
                string room = round.World.GetCharacterRoom(CharacterIdentity.PlayerId);
                var here = AgentController.All.Where(a => round.World.GetCharacterRoom(a.AgentId) == room).Select(a => a.transform.position).ToList();
                Vector3 focus = here.Count > 0 ? here.Aggregate(Vector3.zero, (s, p) => s + p) / here.Count : cam.transform.position + player.transform.forward * 3f;
                // A step behind the player's eye, stopped by walls, so the people in the room are in frame.
                var eyeLocal = cam.transform.localPosition;
                Vector3 eye = cam.transform.position;
                Vector3 away = Vector3.ProjectOnPlane(eye - focus, Vector3.up);
                away = away.sqrMagnitude < 0.01f ? -player.transform.forward : away.normalized;
                Vector3 back = eye + away * 3f + Vector3.up * 0.5f;
                if (Physics.Linecast(eye, back, out var hit, ~0, QueryTriggerInteraction.Ignore)) back = hit.point - away * 0.3f;
                cam.transform.position = back;
                cam.transform.LookAt(focus + Vector3.up * 1.1f);
                foreach (var torch in player.GetComponentsInChildren<Light>()) torch.enabled = false;
                yield return null;   // name labels turn toward the camera in their own update
                var oldTarget = cam.targetTexture;
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 640, 360), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                cam.targetTexture = oldTarget;
                cam.transform.localPosition = eyeLocal;
                string file = $"frame_{output.frames.Count:000}.png";
                File.WriteAllBytes(Path.Combine(dir, file), tex.EncodeToPNG());

                var frame = new Frame { file = file, t = key != null ? round.GameTime - key.gameTime : -1f, caption = ScriptedPersona.Trace.LastOrDefault() ?? "" };
                foreach (var a in AgentController.All.OrderBy(a => a.AgentId, StringComparer.Ordinal))
                {
                    var broke = a.Beliefs.All.Where(b => b.subjectId == CharacterIdentity.PlayerId && b.predicate == ClaimPredicate.Broke).OrderByDescending(b => b.Expectation).FirstOrDefault();
                    float e = broke?.Expectation ?? 0f;
                    if (e >= 0.6f && !learnedHow.ContainsKey(a.AgentId))
                        learnedHow[a.AgentId] = key != null && key.witnesses.Contains(a.AgentId) ? "saw it" : "heard it";
                    frame.rows.Add(new Row { npc = round.World.GetDisplayName(a.AgentId), trust = a.Relationships.TrustScore(CharacterIdentity.PlayerId), broke = e,
                                             how = learnedHow.TryGetValue(a.AgentId, out var h) ? h : "" });
                }
                output.frames.Add(frame);
            }
            File.WriteAllText(Path.Combine(dir, "frames.json"), JsonUtility.ToJson(output, true));
            Debug.Log($"[LIFTPACT GIF] {output.frames.Count} frames → {dir}");
            Assert.Greater(output.frames.Count, 10);
        }
    }
}

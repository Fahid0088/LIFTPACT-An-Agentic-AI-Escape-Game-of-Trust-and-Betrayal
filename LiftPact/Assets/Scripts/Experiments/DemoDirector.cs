using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Core;
using LiftPact.DebugTools;
using LiftPact.Experiments.Personas;
using LiftPact.Finale;
using LiftPact.World;

namespace LiftPact.Experiments
{
    /// <summary>
    /// The seven demo scenarios (PROJECT_CONTEXT §33), Research mode only: Shift+1 to Shift+7 replays the scene as that scenario,
    /// Shift+0 leaves. They are scenario files played by the offline brain, so a demo costs nothing and works with no backend.
    /// The overlay says what to look at and shows each NPC's standing with the player, live.
    /// </summary>
    public class DemoDirector : MonoBehaviour
    {
        public static readonly string[] Demos =
        {
            "demo1_old_promise", "demo2_belief_evidence", "demo3_unreliable_source", "demo4_replanning",
            "demo5_invalid_action", "demo6_vote_changed", "demo7_betrayal_cascade",
        };

        private ScenarioScript active;
        private GUIStyle box, label, small, header;

        private void Awake()
        {
            var id = Experiment.Current?.scenarioId;
            if (id != null && id.StartsWith("demo")) active = ScenarioLibrary.Load(id);
        }

        private void Update()
        {
            if (!ResearchMode.Enabled) return;
            var keys = Keyboard.current;
            if (keys == null || !keys.leftShiftKey.isPressed) return;
            if (keys.digit0Key.wasPressedThisFrame && active != null) Leave();
            var digits = new[] { keys.digit1Key, keys.digit2Key, keys.digit3Key, keys.digit4Key, keys.digit5Key, keys.digit6Key, keys.digit7Key };
            for (int i = 0; i < digits.Length; i++)
                if (digits[i].wasPressedThisFrame) Launch(Demos[i]);
        }

        public static ExperimentSettings SettingsFor(ScenarioScript script) =>
            new ExperimentSettings { runId = "demo", timeScale = 2f, frameStep = 0f, condition = Condition.C }.ForScenario(script, Condition.C, 0);

        public static void Launch(string id)
        {
            var script = ScenarioLibrary.Load(id);
            if (script == null) return;
            Experiment.Current = SettingsFor(script);
            SceneManager.LoadScene(ExperimentBatch.SceneName);
        }

        private static void Leave()
        {
            Experiment.Current = null;
            GameFlow.ToMenu();
        }

        private void OnGUI()
        {
            if (active == null || !ResearchMode.Enabled) return;
            box ??= DebugSkin.Box();
            label ??= DebugSkin.Label(14);
            small ??= DebugSkin.Small(label, 13);
            header ??= DebugSkin.Header(label, 16);

            GUILayout.BeginArea(new Rect(Screen.width - 500f, 12f, 488f, Screen.height - 24f), box);
            GUILayout.Label(active.title, header);
            GUILayout.Label(active.lookFor, label);
            GUILayout.Space(6f);
            GUILayout.Label("NPC   trust in player   heard/saw a broken promise (E)", small);
            foreach (var a in AgentController.All.OrderBy(a => a.AgentId, System.StringComparer.Ordinal))
            {
                float broke = a.Beliefs.All.Where(b => b.subjectId == CharacterIdentity.PlayerId && b.predicate == ClaimPredicate.Broke)
                                       .Select(b => b.Expectation).DefaultIfEmpty(0f).Max();
                GUILayout.Label($"{a.AgentId.Replace("npc_", ""),-8}  {a.Relationships.TrustScore(CharacterIdentity.PlayerId),4}   {broke:0.00}", small);
            }
            GUILayout.Space(6f);
            foreach (var line in ScriptedPersona.Trace.Skip(Mathf.Max(0, ScriptedPersona.Trace.Count - 9)))
                GUILayout.Label(line, small);
            if (ExperimentDirector.LastProbes.Count > 0)
            {
                GUILayout.Space(6f);
                foreach (var p in ExperimentDirector.LastProbes.Skip(Mathf.Max(0, ExperimentDirector.LastProbes.Count - 5)))
                    GUILayout.Label($"{p.agentId.Replace("npc_", "")}: {p.question}  answer {p.offlineAnswer}, truth {p.truth}", small);
            }
            var finale = FinaleEngine.Last;
            if (finale != null && finale.votes.Count > 0 && finale.seed == Experiment.Current?.seed)
            {
                GUILayout.Space(6f);
                foreach (var v in finale.votes)
                    GUILayout.Label($"{v.voterName}: {(v.support ? "Support" : "Reject")}. {v.reasons.FirstOrDefault()}", small);
            }
            GUILayout.FlexibleSpace();
            GUILayout.Label("Shift+1..7 another demo, Shift+0 leave. F2 opens the Inspector.", small);
            GUILayout.EndArea();
        }
    }
}

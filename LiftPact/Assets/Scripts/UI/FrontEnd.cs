using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.Player;

namespace LiftPact.UI
{
    /// <summary>
    /// Everything before the clock starts. The hotel is loaded but frozen (timeScale 0, so the round's time doesn't run and no
    /// brain ticks, which also means no LLM calls), the characters idle on unscaled time, and the camera drifts. The menu then
    /// reloads the scene with the chosen seed and mode; the intro is at most 30 seconds and can be skipped.
    /// </summary>
    [DefaultExecutionOrder(-39)]
    public class FrontEnd : MonoBehaviour
    {
        public const float PaSeconds = 6.5f, CardSeconds = 3.6f, FadeSeconds = 0.6f;
        /// <summary>The whole intro with all five name cards (the prompt's limit is 30 s).</summary>
        public static float IntroSeconds => PaSeconds + 5 * CardSeconds + 2f * FadeSeconds;

        public const string PaLine = "PA:  \"Attention. Power has failed on this floor. One elevator can be repaired.\n\nThree passengers. Twelve minutes.\"";

        /// <summary>One line per stranger, from their archetype: what you'd notice in the first minute, no secrets.</summary>
        public static string Hook(AgentArchetype a) => a switch
        {
            AgentArchetype.Mechanic => "Can fix anything, and knows it.",
            AgentArchetype.Analyst => "Notices everything. Writes it down.",
            AgentArchetype.Charmer => "Knows the staff by name, and their secrets.",
            AgentArchetype.Protector => "Promised to get Iris home. Everyone else comes second.",
            AgentArchetype.Opportunist => "Already looking for the nearest exit.",
            _ => "",
        };

        private GameUi ui;
        private Transform cam;
        private Vector3 camLocalPos;
        private Quaternion camLocalRot;
        private bool skip, active;
        private Animator[] animators = new Animator[0];

        private void Awake()
        {
            if (!GameFlow.InFrontEnd)
            {
                enabled = false;
                return;
            }
            active = true;
            Time.timeScale = 0f;
        }

        private void Start()
        {
            if (!active) return;
            ui = GameUi.Instance;
            if (ui == null || Camera.main == null) { Finish(); return; }
            cam = Camera.main.transform;
            camLocalPos = cam.localPosition;
            camLocalRot = cam.localRotation;
            animators = FindObjectsByType<NpcAnimator>(FindObjectsSortMode.None).Select(n => n.GetComponentInChildren<Animator>()).Where(a => a != null).ToArray();
            foreach (var a in animators)
            {
                a.updateMode = AnimatorUpdateMode.UnscaledTime;
                a.Update(0.02f); // into the idle pose now: nobody should open on a T-pose
            }
            FirstPersonController.InputBlocked = true;

            if (GameFlow.InMenu) ShowMenu();
            else StartCoroutine(RunIntro());
        }

        // ================================================================== menu

        private void ShowMenu()
        {
            FirstPersonController.SetCursorLocked(false);
            var m = ui.Menu;
            m.root.gameObject.SetActive(true);
            m.play.onClick.AddListener(() => GameFlow.Play(ParseSeed(m.seedInput.text)));
            m.mode.onClick.AddListener(() => { GameFlow.CalmMode = !GameFlow.CalmMode; MenuLabels(); });
            m.settings.onClick.AddListener(() => ui.OpenOverlay(ui.Settings));
            m.howTo.onClick.AddListener(() => ui.OpenOverlay(ui.HowTo));
            m.credits.onClick.AddListener(() => ui.OpenOverlay(ui.Credits));
            m.research.onClick.AddListener(() =>
            {
                ResearchMode.Enabled = !ResearchMode.Enabled;
                if (!ResearchMode.Enabled) GameFlow.PlayCondition = Condition.C;
                MenuLabels();
            });
            m.condition.onClick.AddListener(() =>
            {
                var all = (Condition[])Enum.GetValues(typeof(Condition));
                GameFlow.PlayCondition = all[(Array.IndexOf(all, GameFlow.PlayCondition) + 1) % all.Length];
                MenuLabels();
            });
            m.quit.onClick.AddListener(Application.Quit);
            m.quit.gameObject.SetActive(Application.platform != RuntimePlatform.WebGLPlayer);
            MenuLabels();
        }

        private void MenuLabels()
        {
            var m = ui.Menu;
            UiKit.SetLabel(m.mode, GameFlow.CalmMode ? "Mode: Calm (no saboteur)" : "Mode: Story (saboteur on)");
            UiKit.SetLabel(m.research, $"Research mode: {(ResearchMode.Enabled ? "on" : "off")}");
            UiKit.SetLabel(m.condition, $"Condition: {GameFlow.PlayCondition}");
            m.condition.gameObject.SetActive(ResearchMode.Enabled);
            m.researchNote.gameObject.SetActive(ResearchMode.Enabled);
        }

        public static int? ParseSeed(string text) => int.TryParse(text, out int seed) && seed > 0 ? seed : (int?)null;

        private void Update()
        {
            if (!active || ui == null) return;
            if (GameFlow.InMenu)
            {
                if (InputReader.PausePressed) ui.CloseOverlay();
                // A slow drift across the lobby, or a still shot with Reduce motion.
                float s = GameSettings.ReduceMotion ? 0.5f : Mathf.PingPong(Time.unscaledTime * 0.012f, 1f);
                cam.position = Vector3.Lerp(new Vector3(-1.5f, 1.65f, -4.6f), new Vector3(3.5f, 1.65f, -4.6f), s);
                cam.rotation = Quaternion.LookRotation(new Vector3(1f, 1.6f, 4f) - cam.position);
                return;
            }
            if (InputReader.SkipPressed || InputReader.PausePressed) skip = true;
        }

        // ================================================================== intro

        private IEnumerator RunIntro()
        {
            var view = ui.Intro;
            view.root.gameObject.SetActive(true);
            view.skip.onClick.AddListener(() => skip = true);
            FirstPersonController.SetCursorLocked(false);
            view.SetCurtain(1f);
            view.SetCard(null, Color.white, null);

            view.SetPa(PaLine);
            yield return Hold(PaSeconds);
            view.SetPa(null);

            foreach (var npc in ui.Npcs())
            {
                if (skip) break;
                Vector3 head = DialogueController.HeadOf(npc);
                FaceFree(npc, head);
                view.SetCard(npc.Profile.displayName, npc.Profile.signatureColor, Hook(npc.Profile.archetype));
                float t = 0f;
                while (t < CardSeconds && !skip)
                {
                    t += Time.unscaledDeltaTime;
                    float drift = GameSettings.ReduceMotion ? 0f : Mathf.Lerp(-0.14f, 0.14f, t / CardSeconds);
                    cam.position = head + npc.transform.forward * 1.4f + npc.transform.right * drift + Vector3.down * 0.03f;
                    cam.rotation = Quaternion.LookRotation(head + Vector3.down * 0.12f - cam.position);
                    view.SetCurtain(Mathf.Clamp01(Mathf.Min(t, CardSeconds - t) < FadeSeconds / 2f ? 1f - Mathf.Min(t, CardSeconds - t) / (FadeSeconds / 2f) : 0f));
                    yield return null;
                }
            }
            view.SetCard(null, Color.white, null);
            view.SetCurtain(1f);
            cam.localPosition = camLocalPos;
            cam.localRotation = camLocalRot;
            view.root.gameObject.SetActive(false);
            Finish();
        }

        /// <summary>Turns the NPC toward the open side of the room, so the shot isn't taken from inside a wall.</summary>
        private static void FaceFree(AgentController npc, Vector3 head)
        {
            float bestClear = -1f;
            Vector3 best = npc.transform.forward;
            for (int i = 0; i < 8; i++)
            {
                var dir = Quaternion.Euler(0f, i * 45f, 0f) * npc.transform.forward;
                float clear = Physics.Raycast(head, dir, out var hit, 2.2f, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : 2.2f;
                if (clear > bestClear + 0.01f) { bestClear = clear; best = dir; }
            }
            npc.transform.rotation = Quaternion.LookRotation(new Vector3(best.x, 0f, best.z));
        }

        private IEnumerator Hold(float seconds)
        {
            float t = 0f;
            while (t < seconds && !skip)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        private void Finish()
        {
            GameFlow.IntroDone();
            foreach (var a in animators) if (a != null) a.updateMode = AnimatorUpdateMode.Normal;
            Time.timeScale = 1f;
            active = false;
            ui?.BeginPlay();
        }

        // ================================================================== tests

        /// <summary>Tests: end the intro now, as Space would.</summary>
        public void Skip() => skip = true;
    }
}

using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Core;
using LiftPact.Interaction;
using LiftPact.Player;
using LiftPact.Tasks;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// Foundation HUD drawn with IMGUI (no scene setup needed, works in Web builds):
    /// crosshair, interaction prompt, objectives, inventory, current room, event toasts and pause menu.
    /// Everything shown is read from WorldState, so the HUD can never disagree with the game truth.
    /// Will be replaced by a styled uGUI HUD during the polish phase.
    /// </summary>
    public class HudOverlay : MonoBehaviour
    {
        [SerializeField] private PlayerInteractor interactor;
        [SerializeField] private RoomLocator playerRoom;

        private readonly List<(string text, float time)> toasts = new List<(string, float)>();
        private RepairStation[] stations;
        private bool paused;
        private GUIStyle box, label, center, title;

        public void Configure(PlayerInteractor playerInteractor, RoomLocator locator)
        {
            interactor = playerInteractor; playerRoom = locator;
        }

        private void Start()
        {
            stations = FindObjectsByType<RepairStation>(FindObjectsSortMode.None).OrderBy(s => s.Order).ToArray();
            RoundManager.Instance.Events.OnEvent += HandleEvent;
            LiftPact.Agents.NpcSpeech.Said += HandleSpeech;
        }

        /// <summary>Subtitles: you hear what is said in your room.</summary>
        private void HandleSpeech(string speakerId, string text)
        {
            var world = RoundManager.Instance.World;
            string room = world.GetCharacterRoom(CharacterIdentity.PlayerId);
            if (speakerId == CharacterIdentity.PlayerId || room == null || world.GetCharacterRoom(speakerId) != room) return;
            if (DialogueController.IsOpen && DialogueController.Instance.PartnerId == speakerId) return; // already in the dialogue log
            toasts.Add(($"<b>{world.GetDisplayName(speakerId)}:</b> \"{text}\"", Time.unscaledTime));
            if (toasts.Count > 5) toasts.RemoveAt(0);
        }

        private void OnDestroy()
        {
            LiftPact.Agents.NpcSpeech.Said -= HandleSpeech;
            if (RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= HandleEvent;
            Time.timeScale = 1f;
        }

        private void HandleEvent(WorldEvent e)
        {
            // The player only hears about public events and events they personally witnessed.
            bool relevant = e.isPublic || e.witnesses.Contains(CharacterIdentity.PlayerId);
            if (!relevant || e.type == WorldEventType.RoomEntered || e.type == WorldEventType.RoundStarted) return;
            if (e.type == WorldEventType.DoorUnlockFailed) return; // already shown as interaction feedback
            toasts.Add((e.description, Time.unscaledTime));
            if (toasts.Count > 5) toasts.RemoveAt(0);
        }

        private void Update()
        {
            // Esc in a dialogue leaves the dialogue; it doesn't also open the pause menu.
            if (InputReader.PausePressed && !DialogueController.IsOpen && DialogueController.LastClosedFrame != Time.frameCount) SetPaused(!paused);
            if (InputReader.ResearchTogglePressed)
            {
                ResearchMode.Enabled = !ResearchMode.Enabled;
                toasts.Add(($"Research mode {(ResearchMode.Enabled ? "ON (P = template pacts)" : "OFF")}", Time.unscaledTime));
            }
        }

        private void SetPaused(bool value)
        {
            paused = value;
            Time.timeScale = paused ? 0f : 1f;
            FirstPersonController.InputBlocked = paused;
            FirstPersonController.SetCursorLocked(!paused);
        }

        private void BuildStyles()
        {
            if (box != null) return;
            var bg = new Texture2D(1, 1);
            bg.SetPixel(0, 0, new Color(0.05f, 0.04f, 0.06f, 0.72f));
            bg.Apply();
            box = new GUIStyle(GUI.skin.box) { normal = { background = bg }, padding = new RectOffset(12, 12, 8, 8) };
            label = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = true, wordWrap = true, normal = { textColor = new Color(0.93f, 0.9f, 0.84f) } };
            center = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, fontSize = 17 };
            title = new GUIStyle(center) { fontSize = 34, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.78f, 0.45f) } };
        }

        private void OnGUI()
        {
            if (RoundManager.Instance == null) return;
            BuildStyles();
            var world = RoundManager.Instance.World;

            // Crosshair
            GUI.Label(new Rect(Screen.width / 2f - 10, Screen.height / 2f - 12, 20, 24), "+", center);

            // Interaction prompt
            if (interactor != null && interactor.CurrentPrompt != null)
                GUI.Label(new Rect(Screen.width / 2f - 300, Screen.height / 2f + 30, 600, 30),
                          $"<b>[E]</b> {interactor.CurrentPrompt}", center);

            // Feedback message from the last interaction
            if (interactor != null && Time.unscaledTime - interactor.LastFeedbackTime < 3.5f)
                GUI.Label(new Rect(Screen.width / 2f - 350, Screen.height - 140, 700, 50), interactor.LastFeedback, center);

            DrawObjectives(world);
            DrawInventory(world);
            DrawToasts();

            if (Cursor.lockState != CursorLockMode.Locked && !paused)
                GUI.Label(new Rect(0, Screen.height - 60, Screen.width, 30), "Click to look around", center);

            if (paused) DrawPauseMenu();
        }

        private void DrawObjectives(WorldState world)
        {
            string room = playerRoom != null && playerRoom.CurrentRoomId != null
                ? RoomZone.DisplayNameOf(playerRoom.CurrentRoomId) : "...";
            var lines = new List<string> { $"<b>{room.ToUpper()}</b>", "", "<b>Restore the elevator</b>" };
            if (stations != null)
                foreach (var s in stations)
                    lines.Add(s.IsComplete ? $"<color=#7CFF9A>[x] {s.DisplayName}</color>" : $"[  ] {s.DisplayName}");
            if (world.HasFlag(WorldFlags.ElevatorOperational))
                lines.Add("\n<color=#FFC873><b>The elevator is running. Three seats.</b></color>");

            string text = string.Join("\n", lines);
            float h = label.CalcHeight(new GUIContent(text), 260) + 16;
            GUI.Box(new Rect(16, 16, 284, h), GUIContent.none, box);
            GUI.Label(new Rect(28, 24, 260, h), text, label);
        }

        private void DrawInventory(WorldState world)
        {
            var held = world.GetItemsHeldBy(CharacterIdentity.PlayerId);
            string text = "<b>INVENTORY</b>\n" + (held.Count == 0 ? "<i>empty</i>"
                : string.Join("\n", held.Select(i => i.isEvidence ? $"{i.displayName} <color=#9AD0FF>[evidence]</color>" : i.displayName)));
            float h = label.CalcHeight(new GUIContent(text), 240) + 16;
            GUI.Box(new Rect(Screen.width - 280, 16, 264, h), GUIContent.none, box);
            GUI.Label(new Rect(Screen.width - 268, 24, 240, h), text, label);
        }

        private void DrawToasts()
        {
            float y = Screen.height - 200;
            for (int i = toasts.Count - 1; i >= 0; i--)
            {
                float age = Time.unscaledTime - toasts[i].time;
                if (age > 6f) continue;
                GUI.color = new Color(1, 1, 1, Mathf.Clamp01(6f - age));
                GUI.Label(new Rect(Screen.width - 420, y, 400, 26), toasts[i].text, label);
                y -= 26;
            }
            GUI.color = Color.white;
        }

        private void DrawPauseMenu()
        {
            GUI.Box(new Rect(0, 0, Screen.width, Screen.height), GUIContent.none, box);
            float cx = Screen.width / 2f, cy = Screen.height / 2f;
            GUI.Label(new Rect(cx - 300, cy - 140, 600, 50), "LIFTPACT", title);
            GUI.Label(new Rect(cx - 300, cy - 90, 600, 30), "Five AI strangers. Three escape seats. Every promise matters.", center);
            GUI.Label(new Rect(cx - 300, cy - 60, 600, 30), $"Round seed: {RoundManager.Instance.Seed}", center);
            if (GUI.Button(new Rect(cx - 100, cy - 10, 200, 40), "Resume")) SetPaused(false);
            if (GUI.Button(new Rect(cx - 100, cy + 40, 200, 40), "Restart Round"))
            {
                SetPaused(false);
                UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
            }
            GUI.Label(new Rect(cx - 300, cy + 100, 600, 60), "WASD move · Mouse look · Shift faster · F flashlight · E interact · P make a pact · L pact ledger · F1 world debug · F2 agent inspector · F3 tell (debug) · Esc pause", center);
        }
    }
}

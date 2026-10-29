using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Core;
using LiftPact.Player;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// E on an NPC: give them one of your items, or ask for one of theirs. The NPC decides with its own game-theory
    /// brain (Nash bargaining / Trust Game) and may counter-offer — e.g. "I'll lend it, bring it back in 2 minutes" or
    /// "if you promise to back me for a seat". Accepted deferred parts become engine-monitored promises.
    /// Temporary UI: dialogue replaces it in Phase 7.
    /// </summary>
    public class NpcActionMenu : MonoBehaviour
    {
        private AgentController npc;
        private DealResponse pending;
        private string message;
        private GUIStyle label, header, button, box;

        public void Open(AgentController target)
        {
            npc = target;
            pending = null;
            message = null;
            FirstPersonController.InputBlocked = true;
            FirstPersonController.SetCursorLocked(false);
        }

        private void Close()
        {
            npc = null;
            pending = null;
            FirstPersonController.InputBlocked = false;
            FirstPersonController.SetCursorLocked(true);
        }

        private void Update()
        {
            if (npc != null && (InputReader.PausePressed || InputReader.InteractPressed && pending == null && message != null)) Close();
        }

        private void OnGUI()
        {
            if (npc == null || RoundManager.Instance == null) return;
            if (label == null)
            {
                var bg = new Texture2D(1, 1);
                bg.SetPixel(0, 0, new Color(0.07f, 0.05f, 0.04f, 0.94f));
                bg.Apply();
                box = new GUIStyle(GUI.skin.box) { normal = { background = bg } };
                label = new GUIStyle(GUI.skin.label) { fontSize = 17, richText = true, wordWrap = true, normal = { textColor = new Color(0.95f, 0.9f, 0.82f) } };
                header = new GUIStyle(label) { fontSize = 22, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.78f, 0.42f) } };
                button = new GUIStyle(GUI.skin.button) { fontSize = 15 };
            }

            var round = RoundManager.Instance;
            var world = round.World;
            string me = CharacterIdentity.PlayerId;
            var rect = new Rect(Screen.width / 2f - 280, Screen.height / 2f - 220, 560, 440);
            GUI.Box(rect, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(rect.x + 14, rect.y + 10, rect.width - 28, rect.height - 20));
            GUILayout.Label(npc.Profile.displayName.ToUpper(), header);

            if (pending != null)
            {
                GUILayout.Label($"{npc.Profile.displayName} offers: <b>{pending.terms.Describe(world)}</b>", label);
                if (pending.terms.lend) GUILayout.Label("<i>You must give it back within 2 minutes — the hotel will know if you don't.</i>", label);
                if (pending.terms.supportVotePromise) GUILayout.Label("<i>You promise to back them in the final vote. It will be checked.</i>", label);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Accept", button, GUILayout.Height(36)))
                {
                    var ctx = npc.GetComponent<NpcBrainDriver>()?.Context;
                    var result = ctx != null ? AgentActionExecutor.ExecuteDeal(ctx, pending) : ToolResult.Fail(FailureKind.InvalidAction, "No brain.");
                    message = result.ok ? "Deal done." : result.reason;
                    pending = null;
                }
                if (GUILayout.Button("Decline", button, GUILayout.Height(36))) { pending = null; message = "You walk away from the deal."; }
                GUILayout.EndHorizontal();
            }
            else
            {
                var mine = world.GetItemsHeldBy(me);
                GUILayout.Label("<b>Give</b>", label);
                if (mine.Count == 0) GUILayout.Label("<i>You carry nothing.</i>", label);
                foreach (var item in mine)
                    if (GUILayout.Button($"Give the {item.displayName}", button))
                        message = world.TryGiveItem(me, npc.AgentId, item.itemId, out var why) ? $"You gave the {item.displayName}." : why;

                var theirs = world.GetItemsHeldBy(npc.AgentId);
                GUILayout.Label("<b>Ask for</b>", label);
                if (theirs.Count == 0) GUILayout.Label("<i>They carry nothing.</i>", label);
                foreach (var item in theirs)
                    if (GUILayout.Button($"Ask for the {item.displayName}", button)) Ask(item.itemId);
            }

            if (message != null) GUILayout.Label(message, label);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close (Esc)", button)) Close();
            GUILayout.EndArea();
        }

        private void Ask(string itemId)
        {
            if (npc.Brain == null) { message = "They ignore you."; return; }
            var response = npc.Brain.RespondToDeal(new DealOffer { proposerId = CharacterIdentity.PlayerId, responderId = npc.AgentId, wantItemId = itemId });
            if (!response.accepted) { message = $"{npc.Profile.displayName}: \"No — {response.reason}.\""; return; }
            pending = response;
        }
    }
}

using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.Player;
using LiftPact.World;

namespace LiftPact.DebugTools
{
    /// <summary>
    /// F1: shows the authoritative WorldState and the latest WorldEvents (with witnesses).
    /// This is the engine-truth view; the Agent Inspector will later sit next to it and show
    /// what each NPC *believes*, which is the contrast the course demo needs.
    /// </summary>
    public class WorldDebugPanel : MonoBehaviour
    {
        [SerializeField] private bool visible;
        [SerializeField] private int eventsShown = 14;

        private GUIStyle style, box;
        private Vector2 scroll;

        private void Update()
        {
            if (InputReader.DebugTogglePressed) visible = !visible;
        }

        private void OnGUI()
        {
            if (!visible || RoundManager.Instance == null) return;
            if (style == null)
            {
                var bg = new Texture2D(1, 1);
                bg.SetPixel(0, 0, new Color(0f, 0.02f, 0.04f, 0.85f));
                bg.Apply();
                box = new GUIStyle(GUI.skin.box) { normal = { background = bg } };
                style = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true, wordWrap = true,
                                                       normal = { textColor = new Color(0.75f, 1f, 0.85f) } };
            }

            var round = RoundManager.Instance;
            var recent = round.Events.History.Where(e => e.type != WorldEventType.RoomEntered)
                                             .Reverse().Take(eventsShown);
            string text = $"<b>WORLD STATE (engine truth)</b>   seed {round.Seed}   t={round.GameTime:0.0}s\n\n" +
                          round.World.BuildDebugReport() +
                          BuildNpcReport(round) +
                          "\n<b>RECENT EVENTS</b>\n" + string.Join("\n", recent.Select(e => e.ToString()));

            var area = new Rect(16, Screen.height * 0.32f, Mathf.Min(760, Screen.width - 32), Screen.height * 0.64f);
            GUI.Box(area, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(area.x + 10, area.y + 8, area.width - 20, area.height - 16));
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.Label(text, style);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        /// <summary>Debug-only: NPC room, goal, plan, private objective and the hidden saboteur role.</summary>
        private static string BuildNpcReport(RoundManager round)
        {
            var sb = new System.Text.StringBuilder("<b>NPCS</b>  (saboteur: ");
            sb.Append(string.IsNullOrEmpty(round.Setup?.saboteurId) ? "none" : round.Setup.saboteurId).AppendLine(")");
            foreach (var npc in AgentController.All.OrderBy(a => a.AgentId))
            {
                var st = npc.State;
                if (st == null) continue;
                string room = round.World.GetCharacterRoom(npc.AgentId) ?? "?";
                string plan = st.CurrentPlan.Count > 0 ? st.CurrentPlan[0].description : "-";
                sb.AppendLine($"  {npc.Profile.displayName}{(st.IsSaboteur ? " <color=#FF6060>[SABOTEUR]</color>" : "")} @ {room} | " +
                              $"goal {st.CurrentGoal} | {plan}");
                sb.AppendLine($"     objective: {st.PrivateObjective?.objectiveId ?? "-"}");
            }
            return sb.ToString();
        }
    }
}

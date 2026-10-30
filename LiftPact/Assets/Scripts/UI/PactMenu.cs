using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Player;
using LiftPact.Tasks;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// P — "Make a pact" with the NPC you are looking at. RESEARCH MODE ONLY (F10): normal play seals pacts in dialogue
    /// (Phase 7, DialogueController); this template menu stays for controlled demos.
    /// Builds a Commitment-DSL promise from a template, the NPC accepts or refuses by its own rule, and a
    /// "PACT SEALED" stamp confirms it. The engine (PromiseSystem) monitors it from then on.
    /// </summary>
    public class PactMenu : MonoBehaviour
    {
        private static readonly string[] Templates =
        {
            "I will give you the {item}",
            "I won't give the {item} to anyone else",
            "I'll back you for a seat",
            "I'll do a repair: {task}",
            "I'll meet you in the {room}",
            "If you give me the {item2}, I'll give you the {item}",
        };
        private static readonly string[] Deadlines = { "before the elevator is fixed", "within 2 minutes", "no deadline" };

        [SerializeField] private float reach = 3.5f;

        private bool visible;
        private AgentController target;
        private int template, item, item2 = 1, task, room, deadline;
        private string stamp;
        private Color stampColor;
        private float stampUntil;
        private string toast;
        private float toastUntil;
        private GUIStyle label, small, header, button, box, stampStyle;

        private void Update()
        {
            if (!InputReader.PactMenuPressed || (!ResearchMode.Enabled && !visible) || DialogueController.IsOpen) return;
            if (visible) { Close(); return; }

            target = FindTarget();
            if (target == null) { Toast("Look at someone nearby to make a pact."); return; }
            visible = true;
            FirstPersonController.InputBlocked = true;
            FirstPersonController.SetCursorLocked(false);
        }

        private AgentController FindTarget()
        {
            var cam = Camera.main;
            if (cam != null && Physics.Raycast(cam.transform.position, cam.transform.forward, out var hit, reach))
            {
                var hitAgent = hit.collider.GetComponentInParent<AgentController>();
                if (hitAgent != null) return hitAgent;
            }
            // Fallback: the closest NPC within 2.5 m.
            var me = cam != null ? cam.transform.position : Vector3.zero;
            return AgentController.All.Where(a => Vector3.Distance(a.transform.position, me) < 2.5f)
                                      .OrderBy(a => Vector3.Distance(a.transform.position, me)).FirstOrDefault();
        }

        private void Close()
        {
            visible = false;
            FirstPersonController.InputBlocked = false;
            FirstPersonController.SetCursorLocked(true);
        }

        private void Toast(string message)
        {
            toast = message;
            toastUntil = Time.unscaledTime + 3f;
        }

        private void BuildStyles()
        {
            if (label != null) return;
            var bg = new Texture2D(1, 1);
            bg.SetPixel(0, 0, new Color(0.08f, 0.05f, 0.03f, 0.94f));
            bg.Apply();
            box = new GUIStyle(GUI.skin.box) { normal = { background = bg } };
            label = new GUIStyle(GUI.skin.label) { fontSize = 17, richText = true, wordWrap = true, normal = { textColor = new Color(0.96f, 0.91f, 0.82f) } };
            small = new GUIStyle(label) { fontSize = 14, normal = { textColor = new Color(0.72f, 0.68f, 0.6f) } };
            header = new GUIStyle(label) { fontSize = 24, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(1f, 0.78f, 0.42f) } };
            button = new GUIStyle(GUI.skin.button) { fontSize = 15, wordWrap = true };
            stampStyle = new GUIStyle(label) { fontSize = 54, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        }

        private void OnGUI()
        {
            if (RoundManager.Instance == null) return;
            BuildStyles();

            if (Time.unscaledTime < stampUntil)
            {
                var old = GUI.color;
                GUI.color = new Color(stampColor.r, stampColor.g, stampColor.b, Mathf.Clamp01(stampUntil - Time.unscaledTime));
                var m = GUIUtility.ScreenToGUIPoint(new Vector2(Screen.width / 2f, Screen.height * 0.28f));
                GUIUtility.RotateAroundPivot(-6f, m);
                GUI.Label(new Rect(0, Screen.height * 0.22f, Screen.width, 90), stamp, stampStyle);
                GUI.matrix = Matrix4x4.identity;
                GUI.color = old;
            }
            if (Time.unscaledTime < toastUntil)
                GUI.Label(new Rect(0, Screen.height * 0.62f, Screen.width, 30), $"<b>{toast}</b>", new GUIStyle(label) { alignment = TextAnchor.MiddleCenter });

            if (!visible || target == null) return;
            DrawMenu();
        }

        private void DrawMenu()
        {
            var round = RoundManager.Instance;
            var world = round.World;
            var items = world.AllItems.OrderBy(i => i.itemId).ToList();
            var tasks = FindObjectsByType<RepairStation>(FindObjectsSortMode.None).OrderBy(s => s.Order).ToList();
            var rooms = RoomZone.All.OrderBy(z => z.RoomId).ToList();

            var rect = new Rect(Screen.width / 2f - 330, 40, 660, Screen.height - 80);
            GUI.Box(rect, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(rect.x + 16, rect.y + 10, rect.width - 32, rect.height - 20));
            GUILayout.Label($"MAKE A PACT WITH {target.Profile.displayName.ToUpper()}", header);
            GUILayout.Label("Every pact is checked by the hotel itself. Keep it — or be found out.", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter });
            GUILayout.Space(8);

            template = GUILayout.SelectionGrid(template, Templates.Select(t => t.Replace("{item}", "…").Replace("{item2}", "…")
                .Replace("{task}", "…").Replace("{room}", "…")).ToArray(), 2, button);
            GUILayout.Space(6);

            if (template == 0 || template == 1 || template == 5)
            {
                GUILayout.Label("<b>Item</b>", label);
                item = GUILayout.SelectionGrid(Mathf.Clamp(item, 0, items.Count - 1), items.Select(i => i.displayName).ToArray(), 2, button);
            }
            if (template == 5)
            {
                GUILayout.Label("<b>In exchange for</b>", label);
                item2 = GUILayout.SelectionGrid(Mathf.Clamp(item2, 0, items.Count - 1), items.Select(i => i.displayName).ToArray(), 2, button);
            }
            if (template == 3 && tasks.Count > 0)
            {
                GUILayout.Label("<b>Repair</b>", label);
                task = GUILayout.SelectionGrid(Mathf.Clamp(task, 0, tasks.Count - 1), tasks.Select(t => t.DisplayName).ToArray(), 1, button);
            }
            if (template == 4)
            {
                GUILayout.Label("<b>Room</b>", label);
                room = GUILayout.SelectionGrid(Mathf.Clamp(room, 0, rooms.Count - 1), rooms.Select(z => z.DisplayName).ToArray(), 3, button);
            }
            if (template != 2)
            {
                GUILayout.Label("<b>Deadline</b>", label);
                deadline = GUILayout.Toolbar(deadline, Deadlines, button);
            }

            var (consequent, antecedent) = Build(items.Select(i => i.itemId).ToArray(), tasks.Select(t => t.TaskId).ToArray(),
                                                 rooms.Select(z => z.RoomId).ToArray(), round.GameTime);
            GUILayout.Space(8);
            GUILayout.Label($"<b>You promise:</b> {consequent.ToPlain(target.AgentId, world)}" +
                            (antecedent != null ? $"\n<b>…if they</b> {antecedent.ToPlain(CharacterIdentity.PlayerId, world)} first" : ""), label);
            GUILayout.Label("DSL: " + (antecedent != null ? $"IF {antecedent.ToDsl(CharacterIdentity.PlayerId)} THEN " : "") + consequent.ToDsl(target.AgentId), small);
            GUILayout.Space(8);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Propose", button, GUILayout.Height(40))) Propose(consequent, antecedent);
            if (GUILayout.Button("Cancel", button, GUILayout.Height(40))) Close();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private (CommitmentTerm, CommitmentTerm) Build(string[] items, string[] tasks, string[] rooms, float now)
        {
            Deadline d = deadline switch
            {
                0 => Deadline.BeforeEvent(WorldEventType.ElevatorOperational),
                1 => Deadline.AtTime(now + 120f),
                _ => Deadline.None()
            };
            string it = items.Length > 0 ? items[Mathf.Clamp(item, 0, items.Length - 1)] : null;
            switch (template)
            {
                case 0: return (CommitmentTerm.Give(it, d), null);
                case 1: return (CommitmentTerm.NotGive(it, null, d), null);
                case 2: return (CommitmentTerm.SupportVote(target.AgentId), null);
                case 3: return (CommitmentTerm.DoTask(tasks.Length > 0 ? tasks[Mathf.Clamp(task, 0, tasks.Length - 1)] : null, d), null);
                case 4: return (CommitmentTerm.Meet(rooms.Length > 0 ? rooms[Mathf.Clamp(room, 0, rooms.Length - 1)] : null, d), null);
                default:
                    string it2 = items.Length > 0 ? items[Mathf.Clamp(item2, 0, items.Length - 1)] : null;
                    return (CommitmentTerm.Give(it, d), CommitmentTerm.Give(it2, d));
            }
        }

        private void Propose(CommitmentTerm consequent, CommitmentTerm antecedent)
        {
            var promises = RoundManager.Instance.Promises;
            var p = promises.Propose(CharacterIdentity.PlayerId, target.AgentId, consequent, antecedent, null, PromiseSource.PlayerUI, out var reason);
            if (p == null) { Toast(reason); return; }

            // The NPC decides with its own state (trust + suspicion), not the UI.
            if (target.Mind.ConsiderPromise(p, out var why) && promises.Accept(p.promiseId, target.AgentId, out reason))
                Stamp("PACT SEALED", new Color(1f, 0.78f, 0.35f));
            else
            {
                promises.Reject(p.promiseId, target.AgentId, why);
                Stamp($"{target.Profile.displayName.Split(' ')[0].ToUpper()} REFUSES", new Color(1f, 0.35f, 0.3f));
                Toast($"{target.Profile.displayName} {why}.");
            }
            Close();
        }

        private void Stamp(string text, Color color)
        {
            stamp = text;
            stampColor = color;
            stampUntil = Time.unscaledTime + 2.5f;
        }
    }
}

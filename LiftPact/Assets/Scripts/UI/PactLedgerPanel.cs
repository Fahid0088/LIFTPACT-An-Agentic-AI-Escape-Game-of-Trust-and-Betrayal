using System.Linq;
using UnityEngine;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Player;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// L — the player's Pact Ledger. Player-facing: it shows a verdict only if the PLAYER has learned it
    /// (same observability rule as the NPCs). A promise someone made to you may already be broken without
    /// you knowing — it then still reads "active".
    /// </summary>
    public class PactLedgerPanel : MonoBehaviour
    {
        private bool visible;
        private Vector2 scroll;
        private GUIStyle label, small, header, box;

        private void Update()
        {
            if (InputReader.LedgerPressed) visible = !visible;
        }

        private void OnGUI()
        {
            if (!visible || RoundManager.Instance == null) return;
            if (label == null)
            {
                var bg = new Texture2D(1, 1);
                bg.SetPixel(0, 0, new Color(0.06f, 0.04f, 0.03f, 0.9f));
                bg.Apply();
                box = new GUIStyle(GUI.skin.box) { normal = { background = bg } };
                label = new GUIStyle(GUI.skin.label) { fontSize = 17, richText = true, wordWrap = true, normal = { textColor = new Color(0.95f, 0.9f, 0.82f) } };
                small = new GUIStyle(label) { fontSize = 14, normal = { textColor = new Color(0.7f, 0.66f, 0.6f) } };
                header = new GUIStyle(label) { fontSize = 22, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.78f, 0.42f) } };
            }

            var round = RoundManager.Instance;
            var world = round.World;
            string me = CharacterIdentity.PlayerId;
            var mine = round.Promises.All.Where(p => (p.promisorId == me || p.promiseeId == me) && p.status != PromiseStatus.Proposed).ToList();

            var rect = new Rect(16, 120, Mathf.Min(560, Screen.width * 0.42f), Screen.height - 160);
            GUI.Box(rect, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(rect.x + 12, rect.y + 8, rect.width - 24, rect.height - 16));
            GUILayout.Label("PACT LEDGER  <size=14>(L to close)</size>", header);
            scroll = GUILayout.BeginScrollView(scroll);
            if (mine.Count == 0) GUILayout.Label("<i>No pacts yet. Look at someone and press P.</i>", small);

            foreach (var p in mine.AsEnumerable().Reverse())
            {
                bool known = p.IsOpen || p.status == PromiseStatus.Rejected || p.informedOfVerdict.Contains(me);
                var shown = known ? p.status : PromiseStatus.Active;
                string who = p.promisorId == me ? $"You → {ClaimText.Name(p.promiseeId, world)}" : $"{ClaimText.Name(p.promisorId, world)} → You";
                GUILayout.Label($"{Badge(shown, p)}  <b>{who}</b>", label);
                GUILayout.Label($"   {round.Promises.Plain(p)}", label);
                if (p.verifiability == Verifiability.Unverifiable)
                    GUILayout.Label("   <i>can't be checked: it's their word against yours</i>", small);
                GUILayout.Space(6);
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private static string Badge(PromiseStatus s, PromiseRecord p) => s switch
        {
            PromiseStatus.Active when p.waitingForAntecedent => "<color=#B0BEC5>[WAITING]</color>",
            PromiseStatus.Active => "<color=#FFD54F>[ACTIVE]</color>",
            PromiseStatus.Fulfilled => "<color=#81C784>[KEPT]</color>",
            PromiseStatus.Broken => "<color=#E57373>[BROKEN]</color>",
            PromiseStatus.Impossible => "<color=#90A4AE>[IMPOSSIBLE]</color>",
            PromiseStatus.Expired => "<color=#FF8A65>[EXPIRED]</color>",
            PromiseStatus.Cancelled => "<color=#90A4AE>[CALLED OFF]</color>",
            PromiseStatus.Rejected => "<color=#9E9E9E>[REFUSED]</color>",
            _ => $"[{s}]"
        };
    }
}

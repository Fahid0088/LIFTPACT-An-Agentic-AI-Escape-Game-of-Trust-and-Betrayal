using System;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Finale;

namespace LiftPact.UI
{
    /// <summary>
    /// The shareable ending: a 1200×630 art-deco certificate (title, seats, your pacts, the top reason per NPC, the seed).
    /// It lives on its own canvas, only for the moment of the shot. Every word comes from the RoundResult.
    /// </summary>
    public class ShareCardView : MonoBehaviour
    {
        public const int Width = 1200, Height = 630;
        private const int MaxPacts = 4;
        private const int ReasonLength = 74;

        public UITheme theme;
        public TextMeshProUGUI title, seats, pacts, reasons, seed;

        public void Fill(RoundResult r, Func<string, string> name)
        {
            title.text = FinaleView.TitleOf(r);
            title.color = r.playerEscaped ? theme.emerald : theme.oxblood;
            seats.text = SeatsText(r, name);
            pacts.text = PactsText(r, name);
            reasons.text = ReasonsText(r);
            seed.text = $"LIFTPACT  ·  seed {r.seed}  ·  can you do better on this seed?";
        }

        public static string SeatsText(RoundResult r, Func<string, string> name)
        {
            if (r.endReason == "sealed") return "The elevator never ran. Nobody left.";
            return $"Seats: {(r.seated.Count > 0 ? string.Join(", ", r.seated.Select(name)) : "nobody")}\nThe vote: {r.supportVotes} of {r.voters}, needed {r.quota}";
        }

        public static string PactsText(RoundResult r, Func<string, string> name)
        {
            var mine = r.pacts.Where(p => p.promisorId == FinaleEngine.Player).ToList();
            if (mine.Count == 0) return "You promised nobody anything.";
            var s = new StringBuilder();
            foreach (var p in mine.Take(MaxPacts))
                s.Append(p.verifiable ? FinaleView.Stamp(p.status) : "UNCHECKED").Append("  to ").Append(name(p.promiseeId)).Append('\n');
            if (mine.Count > MaxPacts) s.Append($"and {mine.Count - MaxPacts} more\n");
            return s.ToString().TrimEnd();
        }

        public static string ReasonsText(RoundResult r)
        {
            if (r.votes.Count == 0) return "No vote was held.";
            var s = new StringBuilder();
            foreach (var v in r.votes)
            {
                string reason = v.reasons.FirstOrDefault() ?? "No single reason stood out.";
                if (reason.Length > ReasonLength) reason = reason.Substring(0, ReasonLength - 1).TrimEnd() + "…";
                s.Append($"<b>{v.voterName}: {(v.support ? "SUPPORT" : "REJECT")}</b>\n<size=90%>{reason}</size>\n");
            }
            return s.ToString().TrimEnd();
        }

        /// <summary>The finished PNG's pixels (readable, 1200×630).</summary>
        public Texture2D Render(RoundResult r, Func<string, string> name)
        {
            Fill(r, name);
            gameObject.SetActive(true);
            var tex = UiCapture.Grab(gameObject, Width, Height, theme.midnight);
            gameObject.SetActive(false);
            return tex;
        }

        public static ShareCardView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("ShareCard", 0);
            go.AddComponent<CaptureSize>().width = Width;
            go.GetComponent<GraphicRaycaster>().enabled = false;
            Destroy2(go.GetComponent<TextScaler>()); // a fixed picture: it ignores the Text size setting
            var v = go.AddComponent<ShareCardView>();
            v.theme = t;

            var paper = UiKit.Rect("Certificate", go.transform);
            UiKit.Stretch(paper, 16f, 16f);
            UiKit.Paper(paper, t);
            var col = UiKit.Column(paper, 6f);
            col.padding = new RectOffset(46, 46, 28, 22);
            UiKit.Frame(paper, t);

            v.title = UiKit.Text(paper, "ESCAPED", t.titleFont, 66f, t.emerald, t);
            v.title.alignment = TextAlignmentOptions.Center;
            v.title.textWrappingMode = TextWrappingModes.NoWrap;

            var columns = UiKit.Rect("Columns", paper);
            columns.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var row = UiKit.Row(columns, 34f, TextAnchor.UpperLeft);
            row.childForceExpandHeight = true;

            var left = UiKit.Rect("Left", columns);
            left.gameObject.AddComponent<LayoutElement>().preferredWidth = 400f;
            UiKit.Column(left, 8f);
            v.seats = UiKit.Text(left, "", t.bodyFont, 25f, t.ink, t);
            var pactsHead = UiKit.Text(left, "YOUR PACTS", t.labelFont, 24f, t.oxblood, t);
            pactsHead.margin = new Vector4(0f, 14f, 0f, 0f);
            v.pacts = UiKit.Text(left, "", t.bodyFont, 25f, t.ink, t);

            var right = UiKit.Rect("Right", columns);
            right.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            UiKit.Column(right, 4f);
            UiKit.Text(right, "WHY THEY VOTED THAT WAY", t.labelFont, 24f, t.oxblood, t);
            v.reasons = UiKit.Text(right, "", t.bodyFont, 22f, t.ink, t);

            v.seed = UiKit.Text(paper, "", t.labelFont, 20f, t.mutedInk, t);
            v.seed.alignment = TextAlignmentOptions.Center;
            go.SetActive(false);
            return v;
        }

        private static void Destroy2(UnityEngine.Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}

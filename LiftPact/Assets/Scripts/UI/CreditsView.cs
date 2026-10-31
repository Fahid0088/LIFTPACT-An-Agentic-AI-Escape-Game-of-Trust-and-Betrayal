using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LiftPact.UI
{
    /// <summary>Credits and licences, read from the same LICENSES.md table the repository keeps, so the two can't drift apart.</summary>
    public class CreditsView : ScreenView
    {
        public RectTransform list;
        public Button back;

        private bool filled;

        public override void Open()
        {
            base.Open();
            if (filled) return;
            filled = true;
            UiKit.Text(list, "The interface art was drawn in code for this game. Everything else comes from these people, with thanks:", theme.bodyFont, theme.bodySize, theme.ink, theme);
            foreach (var (asset, author, source, licence) in Parse(theme.licences != null ? theme.licences.text : ""))
            {
                var text = UiKit.Text(list, $"<b>{asset}</b>\n<size=90%>{author}  ·  {licence}  ·  {source}</size>", theme.bodyFont, theme.smallSize, theme.ink, theme);
                text.margin = new Vector4(0f, 4f, 0f, 0f);
            }
            Rescale();
        }

        /// <summary>The table's rows as (asset, author, source, licence), one row per asset name.</summary>
        public static List<(string asset, string author, string source, string licence)> Parse(string markdown)
        {
            var rows = new List<(string, string, string, string)>();
            var seen = new HashSet<string>();
            foreach (var line in markdown.Split('\n'))
            {
                if (!line.StartsWith("|") || line.StartsWith("|---") || line.StartsWith("| Asset")) continue;
                var cells = line.Split('|').Select(c => c.Trim()).ToArray();
                if (cells.Length < 7 || !seen.Add(cells[1])) continue;
                rows.Add((cells[1], cells[3], cells[4], cells[5]));
            }
            return rows;
        }

        public static CreditsView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("CreditsUI", 95);
            var v = go.AddComponent<CreditsView>();
            v.theme = t;
            v.root = Curtain(go.transform, t, 0.72f);
            var panel = UiKit.Panel(v.root, t, "CREDITS & LICENCES", new Vector2(1240f, 920f));
            var body = UiKit.Body(panel);
            UiKit.Column(body, 14f);
            v.list = UiKit.ScrollColumn(body, 8f);
            v.back = UiKit.BrassPlaque(body, t, "Back");
            v.root.gameObject.SetActive(false);
            return v;
        }
    }
}

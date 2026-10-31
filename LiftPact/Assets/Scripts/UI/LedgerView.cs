using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// L: the Pact Ledger, a leather notebook opened in hand. Pacts in ink down the ruled pages, each with a rubber stamp.
    /// It shows a verdict only if the PLAYER has learned it (the same observability rule as the NPCs): a promise someone made
    /// you may already be broken without you knowing, and then it still reads ACTIVE. The clock keeps running.
    /// </summary>
    public class LedgerView : ScreenView
    {
        public struct Entry
        {
            public string promiseId, who, terms;
            public PromiseStatus shown;
            public bool waiting, mine, unverifiable;
        }

        public RectTransform leftColumn, rightColumn;
        public Button closeButton;

        /// <summary>Newest first. What the player knows, not what is true.</summary>
        public static List<Entry> Entries(PromiseSystem promises, WorldState world, string me)
        {
            var list = new List<Entry>();
            foreach (var p in promises.All.Where(p => (p.promisorId == me || p.promiseeId == me) && p.status != PromiseStatus.Proposed).Reverse())
            {
                bool known = p.IsOpen || p.status == PromiseStatus.Rejected || p.informedOfVerdict.Contains(me);
                list.Add(new Entry
                {
                    promiseId = p.promiseId,
                    mine = p.promisorId == me,
                    who = ClaimText.Name(p.promisorId == me ? p.promiseeId : p.promisorId, world),
                    terms = promises.Plain(p),
                    shown = known ? p.status : PromiseStatus.Active,
                    waiting = p.waitingForAntecedent,
                    unverifiable = p.verifiability == Verifiability.Unverifiable,
                });
            }
            return list;
        }

        public static (string word, Sprite icon, Color color) Verdict(UITheme t, PromiseStatus s, bool waiting) => s switch
        {
            PromiseStatus.Active when waiting => ("WAITING", t.iconWaiting, t.mutedInk),
            PromiseStatus.Active => ("ACTIVE", t.iconActive, t.penInk),
            PromiseStatus.Fulfilled => ("KEPT", t.iconCheck, t.emerald),
            PromiseStatus.Broken => ("BROKEN", t.iconCross, t.oxblood),
            PromiseStatus.Expired => ("EXPIRED", t.iconHourglass, t.amberInk),
            PromiseStatus.Impossible => ("IMPOSSIBLE", t.iconCross, t.mutedInk),
            PromiseStatus.Cancelled => ("CALLED OFF", t.iconActive, t.mutedInk),
            PromiseStatus.Rejected => ("REFUSED", t.iconCross, t.mutedInk),
            _ => (s.ToString().ToUpperInvariant(), t.iconActive, t.mutedInk),
        };

        public void Refresh(PromiseSystem promises, WorldState world, string me)
        {
            Clear(leftColumn);
            Clear(rightColumn);
            var entries = Entries(promises, world, me);
            Fill(leftColumn, entries.Where(e => e.mine).ToList(), "No pacts yet. Talk to someone and make a promise.", "To ");
            Fill(rightColumn, entries.Where(e => !e.mine).ToList(), "Nobody has promised you anything. Yet.", "From ");
            Rescale();
        }

        private void Fill(RectTransform column, List<Entry> entries, string empty, string prefix)
        {
            if (entries.Count == 0)
            {
                UiKit.Text(column, empty, theme.bodyFont, theme.bodySize, theme.mutedInk, theme).fontStyle = FontStyles.Italic;
                return;
            }
            foreach (var e in entries)
            {
                var row = UiKit.Rect("Entry", column);
                UiKit.Column(row, 4f).padding = new RectOffset(0, 0, 4, 10);
                var head = UiKit.Rect("Head", row);
                UiKit.Row(head, 10f);
                var name = UiKit.Text(head, prefix + e.who, theme.labelFont, theme.labelSize, theme.penInk, theme);
                name.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                var (word, icon, color) = Verdict(theme, e.shown, e.waiting);
                UiKit.Stamp(head, theme, word, icon, color, 40f);
                var terms = UiKit.Text(row, e.terms, theme.bodyFont, theme.bodySize, theme.penInk, theme);
                terms.fontStyle = FontStyles.Italic;
                if (e.unverifiable)
                    UiKit.Text(row, "Can't be checked: it's their word against yours.", theme.bodyFont, theme.smallSize, theme.mutedInk, theme);
            }
        }

        public static LedgerView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("LedgerUI", 70);
            var v = go.AddComponent<LedgerView>();
            v.theme = t;
            v.root = Curtain(go.transform, t, 0.72f);

            var book = UiKit.Rect("Book", v.root);
            book.anchorMin = book.anchorMax = new Vector2(0.5f, 0.5f);
            book.sizeDelta = new Vector2(1560f, 940f);
            UiKit.Leather(book, t);
            UiKit.Frame(book, t, -6f);

            v.leftColumn = Page(book, t, "Promises you made", new Vector2(0f, 0f), new Vector2(0.5f, 1f));
            v.rightColumn = Page(book, t, "Promises made to you", new Vector2(0.5f, 0f), new Vector2(1f, 1f));

            var spine = UiKit.Rect("Spine", book);
            spine.anchorMin = new Vector2(0.5f, 0f);
            spine.anchorMax = new Vector2(0.5f, 1f);
            spine.sizeDelta = new Vector2(10f, -96f);
            spine.anchoredPosition = new Vector2(0f, 12f);
            UiKit.Fill(spine, t.leather);

            v.closeButton = UiKit.Plaque(book, t, "Close  (L)", t.brass, t.midnight, t.labelSize, 46f);
            var cr = (RectTransform)v.closeButton.transform;
            cr.anchorMin = cr.anchorMax = cr.pivot = new Vector2(0.5f, 0f);
            cr.sizeDelta = new Vector2(220f, 46f);
            cr.anchoredPosition = new Vector2(0f, 14f);
            v.root.gameObject.SetActive(false);
            return v;
        }

        private static RectTransform Page(RectTransform book, UITheme t, string title, Vector2 min, Vector2 max)
        {
            var page = UiKit.Rect("Page", book);
            page.anchorMin = min;
            page.anchorMax = max;
            bool left = min.x < 0.25f;
            page.offsetMin = new Vector2(left ? 34f : 6f, 74f);
            page.offsetMax = new Vector2(left ? -6f : -34f, -34f);
            UiKit.Paper(page, t);
            var lines = UiKit.Rect("Lines", page);
            UiKit.Stretch(lines, 0f, 0f);
            UiKit.Fill(lines, Color.white, t.ruled, Image.Type.Tiled);
            var body = UiKit.Rect("Body", page);
            UiKit.Stretch(body, 30f, 20f);
            UiKit.Column(body, 12f);
            var head = UiKit.Text(body, title, t.subtitleFont, t.subtitleSize + 4f, t.oxblood, t);
            head.fontStyle = FontStyles.Bold;
            return UiKit.ScrollColumn(body, 14f);
        }
    }
}

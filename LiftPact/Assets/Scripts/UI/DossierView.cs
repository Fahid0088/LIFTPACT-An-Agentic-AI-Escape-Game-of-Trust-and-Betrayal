using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Agents;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// J: the dossier. For each stranger a polaroid, what YOU know they want, your pacts with them, what others told you about
    /// them and who told you. Everything comes from PlayerKnowledge and the ledger's rule: no private objective, no belief, no
    /// trust number.
    /// </summary>
    public class DossierView : ScreenView
    {
        public RectTransform tabs, page;
        public RawImage photo;
        public TextMeshProUGUI nameText, roleText, seenText;
        public Button closeButton;

        private string selected;

        public string SelectedId => selected;
        /// <summary>Everything on the page as plain text (tests: nothing private may be in it).</summary>
        public string PageText => string.Join("\n", root.GetComponentsInChildren<TextMeshProUGUI>(true).Select(t => t.text));

        public void Refresh(IList<AgentController> npcs, RoundManager round, PlayerKnowledge knowledge, PortraitStudio studio)
        {
            Clear(tabs);
            foreach (var a in npcs)
            {
                var agent = a;
                var b = UiKit.Plaque(tabs, theme, agent.Profile.displayName, theme.cream, theme.ink, theme.labelSize - 2f, 92f, TextAlignmentOptions.MidlineLeft);
                var label = b.GetComponentInChildren<TextMeshProUGUI>(true);
                label.margin = new Vector4(84f, 0f, 0f, 0f);
                var thumb = UiKit.Rect("Thumb", b.transform);
                thumb.anchorMin = thumb.anchorMax = thumb.pivot = new Vector2(0f, 0.5f);
                thumb.anchoredPosition = new Vector2(10f, 0f);
                thumb.sizeDelta = new Vector2(72f, 72f);
                thumb.gameObject.AddComponent<RawImage>().texture = studio.Take(agent);
                b.onClick.AddListener(() => Show(agent, round, knowledge, studio));
            }
            var current = npcs.FirstOrDefault(n => n.AgentId == selected) ?? npcs.FirstOrDefault();
            if (current != null) Show(current, round, knowledge, studio);
        }

        public void Show(AgentController a, RoundManager round, PlayerKnowledge knowledge, PortraitStudio studio)
        {
            selected = a.AgentId;
            string me = CharacterIdentity.PlayerId;
            photo.texture = studio.Last(a.AgentId) ?? studio.Take(a);
            nameText.text = a.Profile.displayName.ToUpperInvariant();
            roleText.text = string.IsNullOrEmpty(a.Profile.shortBio) ? a.Profile.archetype.ToString() : a.Profile.shortBio;
            seenText.text = knowledge.Sightings.TryGetValue(a.AgentId, out var s)
                ? $"Last seen in the {RoomZone.DisplayNameOf(s.room) ?? s.room} at {(int)s.gameTime / 60}:{(int)s.gameTime % 60:00}. Seemed {s.mood}."
                : "You haven't crossed paths yet.";

            Clear(page);
            Section("WHAT THEY WANT, AS FAR AS YOU KNOW");
            var wants = knowledge.Wants.TryGetValue(a.AgentId, out var w) ? w : new List<string>();
            if (wants.Count == 0) Line("Nothing you've learned yet. Ask them.", true);
            foreach (var want in wants) Line(char.ToUpperInvariant(want[0]) + want.Substring(1) + ".");

            Section("YOUR PACTS WITH THEM");
            var pacts = LedgerView.Entries(round.Promises, round.World, me).Where(e => e.who == a.Profile.displayName).ToList();
            if (pacts.Count == 0) Line("None.", true);
            foreach (var e in pacts)
            {
                var row = UiKit.Rect("Pact", page);
                UiKit.Row(row, 10f);
                var (word, icon, color) = LedgerView.Verdict(theme, e.shown, e.waiting);
                UiKit.Stamp(row, theme, word, icon, color, 36f, 0f);
                var t = UiKit.Text(row, (e.mine ? "You: " : "They: ") + e.terms, theme.bodyFont, theme.smallSize, theme.ink, theme);
                t.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            }

            Section("WHAT YOU'VE BEEN TOLD ABOUT THEM, AND WHO TOLD YOU");
            var rumours = knowledge.Rumours(a.AgentId).ToList();
            if (rumours.Count == 0) Line("Nobody has said anything about them to you.", true);
            foreach (var t in rumours) Line($"{t.text}.  <color=#4A4436>({WhoTold(t, round.World)})</color>");

            Section("WHAT THEY'VE TOLD YOU");
            var told = knowledge.ToldBy(a.AgentId).ToList();
            if (told.Count == 0) Line("Nothing worth writing down.", true);
            foreach (var t in told) Line(t.text + (t.shownProof ? ".  <color=#4A4436>(they showed proof)</color>" : "."));
            Rescale();
        }

        public static string WhoTold(PlayerKnowledge.Told t, WorldState world)
        {
            string who = world.GetDisplayName(t.speakerId) ?? t.speakerId;
            if (t.shownProof) return $"{who} showed you proof";
            return t.heardVia != null ? $"{who} told you, who heard it from {t.heardVia}" : $"{who} told you";
        }

        private void Section(string title)
        {
            var t = UiKit.Text(page, title, theme.labelFont, theme.smallSize, theme.oxblood, theme);
            t.margin = new Vector4(0f, 8f, 0f, 0f);
        }

        private void Line(string text, bool muted = false)
        {
            var t = UiKit.Text(page, text, theme.bodyFont, theme.bodySize - 1f, muted ? theme.mutedInk : theme.ink, theme);
            if (muted) t.fontStyle = FontStyles.Italic;
        }

        public static DossierView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("DossierUI", 70);
            var v = go.AddComponent<DossierView>();
            v.theme = t;
            v.root = Curtain(go.transform, t, 0.72f);

            var board = UiKit.Rect("Board", v.root);
            board.anchorMin = board.anchorMax = new Vector2(0.5f, 0.5f);
            board.sizeDelta = new Vector2(1620f, 960f);
            UiKit.Cork(board, t);
            UiKit.Frame(board, t, -4f);

            v.tabs = UiKit.Rect("Tabs", board);
            v.tabs.anchorMin = new Vector2(0f, 0f);
            v.tabs.anchorMax = new Vector2(0f, 1f);
            v.tabs.pivot = new Vector2(0f, 0.5f);
            v.tabs.sizeDelta = new Vector2(340f, -60f);
            v.tabs.anchoredPosition = new Vector2(30f, 0f);
            UiKit.Column(v.tabs, 12f);

            var sheet = UiKit.Rect("Sheet", board);
            sheet.anchorMin = Vector2.zero;
            sheet.anchorMax = Vector2.one;
            sheet.offsetMin = new Vector2(390f, 84f);
            sheet.offsetMax = new Vector2(-30f, -30f);
            UiKit.Paper(sheet, t);
            var col = UiKit.Column(sheet, 12f);
            col.padding = new RectOffset(26, 26, 22, 18);

            var head = UiKit.Rect("Head", sheet);
            UiKit.Height(head, 212f);
            UiKit.Row(head, 22f);
            var frame = UiKit.Rect("Polaroid", head);
            var fe = frame.gameObject.AddComponent<LayoutElement>();
            fe.preferredWidth = fe.minWidth = 188f;
            fe.preferredHeight = fe.minHeight = 208f;
            UiKit.Fill(frame, Color.white, t.polaroid, Image.Type.Sliced);
            var photo = UiKit.Rect("Photo", frame);
            photo.anchorMin = photo.anchorMax = new Vector2(0.5f, 1f);
            photo.pivot = new Vector2(0.5f, 1f);
            photo.anchoredPosition = new Vector2(0f, -10f);
            photo.sizeDelta = new Vector2(166f, 166f);
            v.photo = photo.gameObject.AddComponent<RawImage>();
            var info = UiKit.Rect("Info", head);
            info.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            UiKit.Column(info, 6f);
            v.nameText = UiKit.Text(info, "NAME", t.titleFont, t.titleSize + 4f, t.oxblood, t);
            v.roleText = UiKit.Text(info, "", t.bodyFont, t.bodySize, t.ink, t);
            v.seenText = UiKit.Text(info, "", t.bodyFont, t.smallSize, t.mutedInk, t);
            v.seenText.fontStyle = FontStyles.Italic;

            v.page = UiKit.ScrollColumn(sheet, 8f);

            v.closeButton = UiKit.Plaque(board, t, "Close  (J)", t.brass, t.midnight, t.labelSize, 46f);
            var cr = (RectTransform)v.closeButton.transform;
            cr.anchorMin = cr.anchorMax = new Vector2(1f, 0f);
            cr.pivot = new Vector2(1f, 0f);
            cr.sizeDelta = new Vector2(220f, 46f);
            cr.anchoredPosition = new Vector2(-30f, 22f);
            v.root.gameObject.SetActive(false);
            return v;
        }
    }
}

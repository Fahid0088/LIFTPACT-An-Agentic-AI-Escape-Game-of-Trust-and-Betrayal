using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>What ended up pinned, for the tests and the note under the board.</summary>
    public struct BoardCounts
    {
        public int notes, strings;
    }

    /// <summary>
    /// The cork board's contents: a polaroid of each stranger across the top, under them what you saw and what you were told,
    /// with red string from each note to the person it is about and between a claim and the evidence for it. The B screen and
    /// the physical board in the lobby draw the same thing.
    /// </summary>
    public static class BoardContent
    {
        public const int MaxNotes = 12;
        public const float Width = 1760f, Height = 880f;
        private const float BandHeight = 216f, NoteW = 400f, NoteH = 176f;

        private class Note
        {
            public string text, tag, subject, other, key;
            public Sprite icon;
            public bool seen;
            public float time;
        }

        public static BoardCounts Populate(RectTransform area, UITheme t, IList<AgentController> npcs, PlayerKnowledge k, PortraitStudio studio, WorldState world, bool retake)
        {
            var counts = new BoardCounts();
            var notes = Notes(k, t, world);
            counts.notes = notes.Count;

            float halfW = Width / 2f, halfH = Height / 2f;
            var pinOf = new Dictionary<string, Vector2>();
            for (int i = 0; i < npcs.Count; i++)
                pinOf[npcs[i].AgentId] = new Vector2(-halfW + Width * (i + 0.5f) / npcs.Count, halfH - 14f);

            int columns = 4;
            float cellW = Width / columns, cellH = (Height - BandHeight) / 3f;
            var notePins = new Vector2[notes.Count];
            for (int i = 0; i < notes.Count; i++)
                notePins[i] = new Vector2(-halfW + cellW * (i % columns + 0.5f), halfH - BandHeight - cellH * (i / columns) - 14f);

            // String first, so it runs behind the notes and shows between them.
            foreach (var (from, to) in Links(notes, notePins, pinOf))
            {
                UiKit.Line(area, from, to, t.redString, 3f);
                counts.strings++;
            }

            for (int i = 0; i < npcs.Count; i++) Polaroid(area, t, npcs[i], pinOf[npcs[i].AgentId], studio, retake);
            for (int i = 0; i < notes.Count; i++) DrawNote(area, t, notes[i], notePins[i], i);
            foreach (var p in pinOf.Values.Concat(notePins)) Pin(area, t, p);

            if (notes.Count == 0)
            {
                var backing = UiKit.Rect("Empty", area);
                backing.anchorMin = backing.anchorMax = new Vector2(0.5f, 0.5f);
                backing.sizeDelta = new Vector2(1160f, 96f);
                backing.anchoredPosition = new Vector2(0f, -BandHeight / 2f);
                UiKit.Paper(backing, t);
                var empty = UiKit.Text(backing, "Nothing pinned yet. What you see, and what you're told, ends up here.", t.bodyFont, t.bodySize + 2f, t.ink, t);
                UiKit.Stretch(empty.rectTransform, 16f, 6f);
                empty.alignment = TextAlignmentOptions.Center;
            }
            return counts;
        }

        private static List<Note> Notes(PlayerKnowledge k, UITheme t, WorldState world)
        {
            var all = new List<Note>();
            foreach (var s in k.Witnessed)
                all.Add(new Note
                {
                    text = s.text, tag = $"YOU SAW IT, {(int)s.gameTime / 60}:{(int)s.gameTime % 60:00}", subject = s.actorId, other = s.targetId, key = $"{s.actorId}|{s.itemId}",
                    icon = t.iconEvidence, seen = true, time = s.gameTime,
                });
            foreach (var c in k.TellMe)
                all.Add(new Note
                {
                    text = c.text, tag = DossierView.WhoTold(c, world).ToUpperInvariant(), subject = c.subjectId, key = $"{c.subjectId}|{c.objectId}",
                    icon = c.shownProof ? t.iconEvidence : t.iconTalk, time = c.gameTime,
                });
            return all.OrderByDescending(n => n.time).Take(MaxNotes).OrderBy(n => n.time).ToList();
        }

        private static IEnumerable<(Vector2, Vector2)> Links(List<Note> notes, Vector2[] notePins, Dictionary<string, Vector2> people)
        {
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                if (n.subject != null && people.TryGetValue(n.subject, out var a)) yield return (notePins[i], a);
                if (n.other != null && n.other != n.subject && people.TryGetValue(n.other, out var b)) yield return (notePins[i], b);
                // A claim and the evidence behind it.
                for (int j = i + 1; j < notes.Count; j++)
                    if (notes[j].seen != n.seen && notes[j].key == n.key) yield return (notePins[i], notePins[j]);
            }
        }

        private static void Polaroid(RectTransform area, UITheme t, AgentController a, Vector2 pin, PortraitStudio studio, bool retake)
        {
            var r = UiKit.Rect("Polaroid", area);
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 1f);
            r.sizeDelta = new Vector2(166f, 196f);
            r.anchoredPosition = pin + new Vector2(0f, 8f);
            r.localRotation = Quaternion.Euler(0f, 0f, Tilt(a.AgentId));
            UiKit.Fill(r, Color.white, t.polaroid, Image.Type.Sliced);
            var photo = UiKit.Rect("Photo", r);
            photo.anchorMin = photo.anchorMax = new Vector2(0.5f, 1f);
            photo.pivot = new Vector2(0.5f, 1f);
            photo.anchoredPosition = new Vector2(0f, -9f);
            photo.sizeDelta = new Vector2(148f, 148f);
            var raw = photo.gameObject.AddComponent<RawImage>();
            raw.texture = retake ? studio.Take(a) : studio.Last(a.AgentId) ?? studio.Take(a);
            raw.raycastTarget = false;
            string first = a.Profile.displayName.Split(' ').FirstOrDefault(w => !w.EndsWith(".")) ?? a.Profile.displayName;
            var name = UiKit.Text(r, first, t.labelFont, t.smallSize, t.ink, t);
            var nr = name.rectTransform;
            nr.anchorMin = new Vector2(0f, 0f);
            nr.anchorMax = new Vector2(1f, 0f);
            nr.pivot = new Vector2(0.5f, 0f);
            nr.sizeDelta = new Vector2(0f, 34f);
            nr.anchoredPosition = new Vector2(0f, 3f);
            name.alignment = TextAlignmentOptions.Center;
        }

        private static void DrawNote(RectTransform area, UITheme t, Note n, Vector2 pin, int index)
        {
            var r = UiKit.Rect(n.seen ? "SeenNote" : "ToldNote", area);
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 1f);
            r.sizeDelta = new Vector2(NoteW, NoteH);
            r.anchoredPosition = pin + new Vector2(0f, 8f);
            r.localRotation = Quaternion.Euler(0f, 0f, ((index * 37) % 5 - 2) * 0.6f);
            if (n.seen) UiKit.Fill(r, Color.white, t.polaroid, Image.Type.Sliced);
            else UiKit.Paper(r, t);
            var col = UiKit.Column(r, 4f);
            col.padding = new RectOffset(14, 14, 16, 8);
            var head = UiKit.Rect("Head", r);
            UiKit.Row(head, 6f);
            UiKit.Icon(head, n.icon, 24f, t.oxblood);
            var tag = UiKit.Text(head, n.tag, t.labelFont, 18f, t.oxblood, t);
            tag.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            UiKit.Text(r, n.text, t.bodyFont, t.smallSize, t.ink, t).overflowMode = TextOverflowModes.Ellipsis;
        }

        private static void Pin(RectTransform area, UITheme t, Vector2 at)
        {
            var r = UiKit.Rect("Pin", area);
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(26f, 26f);
            r.anchoredPosition = at;
            UiKit.Fill(r, Color.white, t.pin);
        }

        private static float Tilt(string id)
        {
            int sum = 0;
            foreach (char c in id) sum += c;
            return (sum % 5 - 2) * 1.2f;
        }
    }

    /// <summary>B: the evidence board, filling the screen. The clock keeps running.</summary>
    public class BoardView : ScreenView
    {
        public RectTransform area;
        public Button closeButton;
        public TextMeshProUGUI footer;

        public BoardCounts Counts { get; private set; }

        public void Refresh(IList<AgentController> npcs, PlayerKnowledge knowledge, PortraitStudio studio, WorldState world)
        {
            Clear(area);
            Counts = BoardContent.Populate(area, theme, npcs, knowledge, studio, world, true);
            footer.text = "Red string runs from each note to the person it's about, and between a claim and the evidence for it.";
            Rescale();
        }

        public static BoardView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("BoardUI", 70);
            var v = go.AddComponent<BoardView>();
            v.theme = t;
            v.root = Curtain(go.transform, t, 0.72f);

            var board = UiKit.Rect("Board", v.root);
            board.anchorMin = board.anchorMax = new Vector2(0.5f, 0.5f);
            board.sizeDelta = new Vector2(1840f, 1020f);
            UiKit.Cork(board, t);
            UiKit.Frame(board, t, -4f);

            v.area = UiKit.Rect("Area", board);
            v.area.anchorMin = v.area.anchorMax = new Vector2(0.5f, 0.5f);
            v.area.sizeDelta = new Vector2(BoardContent.Width, BoardContent.Height);
            v.area.anchoredPosition = new Vector2(0f, 38f);

            var strip = UiKit.Rect("Footer", board);
            strip.anchorMin = new Vector2(0f, 0f);
            strip.anchorMax = new Vector2(1f, 0f);
            strip.pivot = new Vector2(0.5f, 0f);
            strip.sizeDelta = new Vector2(-340f, 52f);
            strip.anchoredPosition = new Vector2(-140f, 20f);
            UiKit.Fill(strip, t.cream);
            v.footer = UiKit.Text(strip, "", t.bodyFont, t.smallSize, t.ink, t);
            UiKit.Stretch(v.footer.rectTransform, 14f, 4f);
            v.footer.alignment = TextAlignmentOptions.MidlineLeft;

            v.closeButton = UiKit.Plaque(board, t, "Close  (B)", t.brass, t.midnight, t.labelSize, 46f);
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

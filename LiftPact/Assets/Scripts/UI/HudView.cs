using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Core;

namespace LiftPact.UI
{
    /// <summary>
    /// The minimal HUD (uGUI + TMP): crosshair, interaction plaque, room placard with the repair checklist, inventory strip,
    /// notification feed, subtitles, one-time hints, verdict stamps. Pure view: GameUi feeds it from WorldState, so it can
    /// never disagree with the game truth. Text is only replaced when it changes, to keep the canvas from rebuilding.
    /// </summary>
    public class HudView : MonoBehaviour
    {
        private const float FeedSeconds = 6f;
        private const int FeedMax = 4;
        private const float SubtitleSeconds = 5f;

        public UITheme theme;
        public RectTransform promptPlaque, feedbackPlaque, subtitlePlaque, cursorPlaque, researchPlaque, placard, checklist, inventoryRow, feed, hintPlaque, stamp;
        public TextMeshProUGUI promptText, feedbackText, subtitleText, roomText, elevatorText, researchText, hintText, stampWord;
        public Image hintIcon, stampIcon, stampRing;

        private readonly List<(GameObject go, CanvasGroup group, float expires)> feedRows = new List<(GameObject, CanvasGroup, float)>();
        private string checklistKey, inventoryKey;
        private float subtitleUntil, hintUntil;
        private Coroutine stampRoutine;

        public bool HintVisible => hintPlaque.gameObject.activeSelf;
        public string HintText => hintText.text;
        public string PromptText => promptPlaque.gameObject.activeSelf ? promptText.text : null;
        public string StampWord => stamp.gameObject.activeSelf ? stampWord.text : null;
        public int FeedCount => feedRows.Count;
        public string SubtitleText => subtitlePlaque.gameObject.activeSelf ? subtitleText.text : null;

        // ------------------------------------------------------------------ content

        private static void Set(TextMeshProUGUI t, string value)
        {
            if (t.text != value) t.text = value;
        }

        private static void Show(RectTransform r, bool on)
        {
            if (r.gameObject.activeSelf != on) r.gameObject.SetActive(on);
        }

        public void SetPrompt(string text)
        {
            Show(promptPlaque, text != null);
            if (text != null) Set(promptText, $"<color=#C9A227>[E]</color>  {text}");
        }

        public void SetFeedback(string text)
        {
            Show(feedbackPlaque, !string.IsNullOrEmpty(text));
            if (!string.IsNullOrEmpty(text)) Set(feedbackText, text);
        }

        public void SetCursorHint(bool on) => Show(cursorPlaque, on);

        public void SetResearch(string text)
        {
            Show(researchPlaque, text != null);
            if (text != null) Set(researchText, text);
        }

        public void SetRoom(string room) => Set(roomText, room);

        public void SetChecklist(IList<(string name, bool done)> rows, bool elevatorRunning)
        {
            var key = new System.Text.StringBuilder();
            foreach (var (name, done) in rows) key.Append(name).Append(done ? '1' : '0');
            key.Append(elevatorRunning);
            if (key.ToString() == checklistKey) return;
            checklistKey = key.ToString();

            Clear(checklist);
            foreach (var (name, done) in rows)
            {
                var row = UiKit.Rect("Row", checklist);
                UiKit.Row(row, 8f);
                // The icon's shape and the word carry the state, not the colour.
                UiKit.Icon(row, done ? theme.iconCheck : theme.iconActive, 24f, done ? theme.emerald : theme.mutedInk);
                var t = UiKit.Text(row, done ? $"<s>{name}</s>  <size=85%>DONE</size>" : name, theme.bodyFont, theme.smallSize, done ? theme.emerald : theme.ink, theme);
                t.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            }
            elevatorText.gameObject.SetActive(elevatorRunning);
            Rescale();
        }

        public void SetInventory(IList<(string name, bool evidence)> items)
        {
            var key = new System.Text.StringBuilder();
            foreach (var (name, evidence) in items) key.Append(name).Append(evidence ? '!' : '.');
            if (key.ToString() == inventoryKey) return;
            inventoryKey = key.ToString();

            Clear(inventoryRow);
            foreach (var (name, evidence) in items)
            {
                var chip = UiKit.Rect("Item", inventoryRow);
                UiKit.Fill(chip, theme.midnight);
                DialogueView.Outline(chip.gameObject, theme.brass, 1.5f);
                var row = UiKit.Row(chip, 8f);
                row.padding = new RectOffset(10, 12, 6, 6);
                UiKit.Icon(chip, evidence ? theme.iconEvidence : theme.iconKey, 26f, theme.brass);
                UiKit.Text(chip, evidence ? $"{name}  <size=80%>EVIDENCE</size>" : name, theme.labelFont, theme.smallSize, theme.cream, theme).textWrappingMode = TextWrappingModes.NoWrap;
            }
            Rescale();
        }

        public void Notify(string text)
        {
            var r = UiKit.Rect("Note", feed);
            UiKit.Fill(r, new Color(theme.midnight.r, theme.midnight.g, theme.midnight.b, 0.94f));
            var col = UiKit.Column(r);
            col.padding = new RectOffset(12, 12, 8, 8);
            UiKit.Text(r, text, theme.bodyFont, theme.smallSize, theme.cream, theme);
            feedRows.Add((r.gameObject, r.gameObject.AddComponent<CanvasGroup>(), Time.unscaledTime + FeedSeconds));
            while (feedRows.Count > FeedMax)
            {
                Destroy(feedRows[0].go);
                feedRows.RemoveAt(0);
            }
            Rescale();
        }

        public void Subtitle(string speaker, string text)
        {
            if (!GameSettings.Subtitles) return;
            Set(subtitleText, $"<color=#C9A227>{speaker}:</color>  {text}");
            subtitleUntil = Time.unscaledTime + SubtitleSeconds;
            Show(subtitlePlaque, true);
        }

        public void ShowHint(Sprite icon, string text, float seconds)
        {
            hintIcon.sprite = icon;
            Set(hintText, text);
            hintUntil = Time.unscaledTime + seconds;
            Show(hintPlaque, true);
            UiAudio.Play(theme.attention, theme.volume * 0.6f);
        }

        /// <summary>The big rubber stamp. Always a word and an icon, never colour alone.</summary>
        public void Stamp(string word, Sprite icon, Color color, bool good)
        {
            if (stampRoutine != null) StopCoroutine(stampRoutine);
            stampWord.text = word;
            stampWord.color = color;
            stampIcon.sprite = icon;
            stampIcon.color = color;
            stampRing.color = color;
            stamp.gameObject.SetActive(true);
            LayoutRebuilder.ForceRebuildLayoutImmediate(stamp);
            UiAudio.Play(good ? theme.stamp : theme.refuse, theme.volume);
            stampRoutine = StartCoroutine(StampRoutine());
        }

        private IEnumerator StampRoutine()
        {
            var group = stamp.GetComponent<CanvasGroup>();
            float t = 0f;
            while (t < 2.4f)
            {
                t += Time.unscaledDeltaTime;
                float punch = GameSettings.ReduceMotion ? 1f : Mathf.Lerp(1.6f, 1f, Mathf.Clamp01(t / 0.18f));
                stamp.localScale = Vector3.one * punch;
                group.alpha = t < 1.8f ? 1f : Mathf.Clamp01((2.4f - t) / 0.6f);
                yield return null;
            }
            stamp.gameObject.SetActive(false);
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            for (int i = feedRows.Count - 1; i >= 0; i--)
            {
                var row = feedRows[i];
                row.group.alpha = Mathf.Clamp01(row.expires - now);
                if (now < row.expires) continue;
                Destroy(row.go);
                feedRows.RemoveAt(i);
            }
            if (now > subtitleUntil) Show(subtitlePlaque, false);
            if (now > hintUntil) Show(hintPlaque, false);
        }

        private void Rescale() => GetComponent<TextScaler>()?.Refresh();

        private static void Clear(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
        }

        // ================================================================== construction

        private static RectTransform Plaque(string name, Transform parent, UITheme t, Vector2 anchor, Vector2 at, out TextMeshProUGUI text, TMP_FontAsset font, float size, float maxWidth = 0f)
        {
            var r = UiKit.Rect(name, parent);
            r.anchorMin = r.anchorMax = r.pivot = anchor;
            r.anchoredPosition = at;
            UiKit.Fill(r, t.midnight);
            DialogueView.Outline(r.gameObject, t.brass, 1.5f);
            var row = UiKit.Row(r);
            row.padding = new RectOffset(16, 16, 8, 8);
            text = UiKit.Text(r, "", font, size, t.cream, t);
            text.alignment = TextAlignmentOptions.Center;
            var fit = r.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (maxWidth > 0f) text.gameObject.AddComponent<LayoutElement>().preferredWidth = maxWidth;
            r.gameObject.SetActive(false);
            return r;
        }

        public static HudView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("HudUI", 40);
            var v = go.AddComponent<HudView>();
            v.theme = t;
            float m = t.safeMargin;

            var cross = UiKit.Rect("Crosshair", go.transform);
            cross.anchorMin = cross.anchorMax = new Vector2(0.5f, 0.5f);
            cross.sizeDelta = new Vector2(14f, 14f);
            UiKit.Fill(cross, Color.white, t.crosshair);

            v.promptPlaque = Plaque("Prompt", go.transform, t, new Vector2(0.5f, 0f), new Vector2(0f, 190f), out v.promptText, t.labelFont, t.labelSize + 2f);
            v.feedbackPlaque = Plaque("Feedback", go.transform, t, new Vector2(0.5f, 0f), new Vector2(0f, 250f), out v.feedbackText, t.bodyFont, t.bodySize, 760f);
            v.subtitlePlaque = Plaque("Subtitle", go.transform, t, new Vector2(0.5f, 0f), new Vector2(0f, 82f), out v.subtitleText, t.bodyFont, t.bodySize + 2f, 1100f);
            v.cursorPlaque = Plaque("CursorHint", go.transform, t, new Vector2(0.5f, 0f), new Vector2(0f, 310f), out var cursorText, t.labelFont, t.labelSize);
            cursorText.text = "Click to look around";
            v.researchPlaque = Plaque("Research", go.transform, t, new Vector2(0f, 0f), new Vector2(m, 76f + m), out v.researchText, t.labelFont, t.smallSize);

            // The hotel placard: room name on the oxblood strip, the repairs on paper.
            var card = v.placard = UiKit.Rect("Placard", go.transform);
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0f, 1f);
            card.anchoredPosition = new Vector2(m, -m);
            card.sizeDelta = new Vector2(340f, 0f);
            UiKit.Paper(card, t);
            UiKit.Column(card, 6f).padding = new RectOffset(0, 0, 0, 12);
            card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var strip = UiKit.Rect("Strip", card);
            UiKit.Fill(strip, t.oxblood);
            UiKit.Height(strip, 46f);
            v.roomText = UiKit.Text(strip, "LOBBY", t.labelFont, t.labelSize + 2f, t.cream, t);
            UiKit.Stretch(v.roomText.rectTransform, 20f, 2f);
            v.roomText.alignment = TextAlignmentOptions.MidlineLeft;
            var goal = UiKit.Text(card, "Restore the elevator", t.labelFont, t.smallSize, t.ink, t);
            goal.margin = new Vector4(14f, 4f, 14f, 0f);
            v.checklist = UiKit.Rect("Checklist", card);
            UiKit.Column(v.checklist, 4f).padding = new RectOffset(14, 14, 0, 0);
            v.elevatorText = UiKit.Text(card, "The elevator is running. Three seats.", t.labelFont, t.smallSize, t.oxblood, t);
            v.elevatorText.margin = new Vector4(14f, 4f, 14f, 0f);
            v.elevatorText.gameObject.SetActive(false);
            UiKit.Frame(card, t);

            v.inventoryRow = UiKit.Rect("Inventory", go.transform);
            v.inventoryRow.anchorMin = v.inventoryRow.anchorMax = v.inventoryRow.pivot = new Vector2(0f, 0f);
            v.inventoryRow.anchoredPosition = new Vector2(m, m);
            UiKit.Row(v.inventoryRow, 8f);
            var invFit = v.inventoryRow.gameObject.AddComponent<ContentSizeFitter>();
            invFit.horizontalFit = invFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // What the other keys are: the screens are on demand, so they have to be discoverable.
            var keys = UiKit.Rect("Keys", go.transform);
            keys.anchorMin = keys.anchorMax = keys.pivot = new Vector2(1f, 0f);
            keys.anchoredPosition = new Vector2(-m, m);
            UiKit.Row(keys, 8f);
            var keysFit = keys.gameObject.AddComponent<ContentSizeFitter>();
            keysFit.horizontalFit = keysFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            foreach (var (key, label, icon) in new[] { ("L", "Ledger", t.iconLedger), ("J", "Dossier", t.iconDossier), ("B", "Board", t.iconBoard), ("F", "Torch", t.iconTorch) })
            {
                var chip = UiKit.Rect("Key", keys);
                UiKit.Fill(chip, new Color(t.midnight.r, t.midnight.g, t.midnight.b, 0.94f));
                var row = UiKit.Row(chip, 6f);
                row.padding = new RectOffset(8, 10, 5, 5);
                UiKit.Icon(chip, icon, 24f, t.brass);
                UiKit.Text(chip, $"<color=#C9A227>{key}</color> {label}", t.labelFont, t.smallSize, t.cream, t).textWrappingMode = TextWrappingModes.NoWrap;
            }

            v.feed = UiKit.Rect("Feed", go.transform);
            v.feed.anchorMin = v.feed.anchorMax = v.feed.pivot = new Vector2(1f, 1f);
            v.feed.anchoredPosition = new Vector2(-m, -m);
            v.feed.sizeDelta = new Vector2(460f, 0f);
            UiKit.Column(v.feed, 6f);
            v.feed.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var hint = v.hintPlaque = UiKit.Rect("Hint", go.transform);
            hint.anchorMin = hint.anchorMax = hint.pivot = new Vector2(0f, 0.5f);
            hint.anchoredPosition = new Vector2(m, -40f);
            hint.sizeDelta = new Vector2(500f, 0f);
            UiKit.Paper(hint, t);
            var hr = UiKit.Row(hint, 12f);
            hr.padding = new RectOffset(16, 18, 14, 14);
            hint.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            v.hintIcon = UiKit.Icon(hint, t.iconPact, 44f, t.oxblood);
            v.hintText = UiKit.Text(hint, "", t.bodyFont, t.bodySize, t.ink, t);
            v.hintText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            UiKit.Frame(hint, t);
            hint.gameObject.SetActive(false);

            v.stamp = UiKit.Stamp(go.transform, t, "PACT", t.iconPact, t.brass, 110f, 6f);
            v.stamp.anchorMin = v.stamp.anchorMax = v.stamp.pivot = new Vector2(0.5f, 0.68f);
            v.stamp.gameObject.AddComponent<CanvasGroup>();
            var backing = UiKit.Rect("Backing", v.stamp);
            backing.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            UiKit.Stretch(backing, 6f, 6f);
            UiKit.Fill(backing, t.midnight);
            backing.SetAsFirstSibling();
            v.stampRing = v.stamp.GetComponent<Image>();
            v.stampIcon = v.stamp.Find("Icon").GetComponent<Image>();
            v.stampWord = v.stamp.Find("Word").GetComponent<TextMeshProUGUI>();
            v.stampWord.font = t.Font(t.titleFont);
            v.stamp.gameObject.SetActive(false);
            return v;
        }
    }
}

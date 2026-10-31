using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Core;
using LiftPact.UI;

namespace LiftPact.Finale
{
    /// <summary>
    /// The finale's themed screens (uGUI + TMP, built from the UITheme): the elevator-dial countdown (shown all round), the PA
    /// banner, choice lists (accuse, endorse), five vote cards that flip one by one, and the art-deco results certificate.
    /// Pure view: FinaleDirector drives it.
    /// </summary>
    public class FinaleView : MonoBehaviour
    {
        public UITheme theme;
        private RectTransform dial, needle, banner, choice, choiceList, cardRow, certificate;
        private TextMeshProUGUI dialText, bannerText, choiceTitle, certTitle, certBody, shareStatus;
        private Button choiceDone;
        private AudioSource audioSource;
        private readonly List<RectTransform> cards = new List<RectTransform>();

        public Button PlayAgain { get; private set; }
        public Button ReplaySeed { get; private set; }
        public Button CopySeed { get; private set; }
        public Button ShareCard { get; private set; }
        public Button ToMenu { get; private set; }
        public bool ResultsVisible => certificate != null && certificate.gameObject.activeSelf;
        public string CertificateText => certBody != null ? certBody.text : "";
        public string CertificateTitle => certTitle != null ? certTitle.text : "";

        // ------------------------------------------------------------------ countdown

        /// <summary>The old elevator floor dial, shown all round: the needle sweeps from one end to the seal.</summary>
        public void SetCountdown(float secondsLeft, float total)
        {
            bool show = secondsLeft >= 0f;
            dial.gameObject.SetActive(show);
            if (!show) return;
            int s = Mathf.CeilToInt(secondsLeft);
            // The last minute says so in words: the colour never carries it alone.
            dialText.SetText(s <= 60 ? "LAST MINUTE  {0}:{1:00}" : "{0}:{1:00}", s / 60, s % 60);
            dialText.color = s <= 60 ? theme.emergencyRed : theme.cream;
            needle.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(-80f, 80f, Mathf.Clamp01(secondsLeft / Mathf.Max(1f, total))));
        }

        public void HideCountdown() => dial.gameObject.SetActive(false);

        // ------------------------------------------------------------------ banner

        public void Banner(string text)
        {
            banner.gameObject.SetActive(!string.IsNullOrEmpty(text));
            bannerText.text = text ?? "";
        }

        // ------------------------------------------------------------------ choices

        /// <summary>A list of buttons; multi = toggles with a Done button, otherwise the first click decides.</summary>
        public void ShowChoices(string title, IList<(string id, string label)> options, int maxPicks, Action<List<string>> done)
        {
            choiceTitle.text = title;
            foreach (Transform child in choiceList) Destroy(child.gameObject);
            var picked = new List<string>();
            foreach (var (id, label) in options)
            {
                string optionId = id, optionLabel = label;
                var b = DialogueView.MakeButton(choiceList, label, theme.cream, theme.ink, theme.labelSize, 48f, TextAlignmentOptions.Center, theme);
                var text = b.GetComponentInChildren<TextMeshProUGUI>();
                var image = b.GetComponent<Image>();
                b.onClick.AddListener(() =>
                {
                    Play(theme.click);
                    if (picked.Contains(optionId))
                    {
                        picked.Remove(optionId);
                        image.color = theme.cream;
                        text.text = optionLabel;
                    }
                    else if (picked.Count < maxPicks)
                    {
                        picked.Add(optionId);
                        image.color = theme.brass;
                        text.text = "[chosen]  " + optionLabel;
                    }
                });
            }
            choiceDone.onClick.RemoveAllListeners();
            choiceDone.onClick.AddListener(() =>
            {
                Play(theme.confirm);
                HideChoices();
                done?.Invoke(picked);
            });
            choice.gameObject.SetActive(true);
        }

        public void HideChoices() => choice.gameObject.SetActive(false);
        public void ConfirmChoices() => choiceDone.onClick.Invoke();
        public bool ChoicesOpen => choice.gameObject.activeSelf;

        // ------------------------------------------------------------------ vote cards

        public void PrepareCards(int count)
        {
            foreach (var c in cards) if (c != null) Destroy(c.gameObject); // the spotlight stays
            cards.Clear();
            cardRow.gameObject.SetActive(count > 0);
        }

        /// <summary>One card flips over under the spotlight: the name, the word (never colour alone) and the top reason.</summary>
        public IEnumerator RevealCard(string voter, Color signature, bool support, bool pivotal, string reason, float seconds)
        {
            var r = DialogueView.Rect("VoteCard", cardRow);
            var le = r.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = 300; le.preferredHeight = 330;
            UiKit.Paper(r, theme);
            if (pivotal) UiKit.Frame(r, theme, 4f);
            else DialogueView.Outline(r.gameObject, theme.mutedInk, 1.5f);
            var col = r.gameObject.AddComponent<VerticalLayoutGroup>();
            col.padding = new RectOffset(14, 14, 14, 14);
            col.spacing = 8;
            col.childControlHeight = col.childControlWidth = true;
            col.childForceExpandHeight = false;
            var name = DialogueView.MakeText(r, voter, theme.labelFont, theme.labelSize, Color.Lerp(signature, theme.ink, 0.45f), theme);
            name.alignment = TextAlignmentOptions.Center;
            var word = DialogueView.MakeText(r, support ? "SUPPORT" : "REJECT", theme.subtitleFont, theme.subtitleSize, support ? theme.emerald : theme.oxblood, theme);
            word.alignment = TextAlignmentOptions.Center;
            word.fontStyle = FontStyles.Bold;
            if (pivotal)
            {
                var p = DialogueView.MakeText(r, "PIVOTAL", theme.labelFont, theme.smallSize, theme.ink, theme);
                p.alignment = TextAlignmentOptions.Center;
            }
            DialogueView.MakeText(r, reason ?? "", theme.bodyFont, theme.smallSize, theme.ink, theme);
            cards.Add(r);
            Play(support ? theme.confirm : theme.refuse);

            // First the card's brass back turning away, then its face turning in.
            var back = DialogueView.Rect("Back", r);
            back.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            DialogueView.Stretch(back, 0f, 0f);
            UiKit.Fill(back, theme.brass, theme.plaque, Image.Type.Sliced);
            float t = 0f;
            while (t < 0.36f && !GameSettings.ReduceMotion)
            {
                t += Time.unscaledDeltaTime;
                back.gameObject.SetActive(t < 0.18f);
                r.localScale = new Vector3(Mathf.Abs(Mathf.Cos(Mathf.Clamp01(t / 0.36f) * Mathf.PI)), 1f, 1f);
                yield return null;
            }
            Destroy(back.gameObject);
            r.localScale = Vector3.one;
            float wait = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < wait) yield return null;
        }

        public void HideCards() => cardRow.gameObject.SetActive(false);

        // ------------------------------------------------------------------ results

        public void ShowResults(RoundResult r, Func<string, string> name)
        {
            HideCards();
            HideChoices();
            HideCountdown();
            Banner(null);
            certTitle.text = TitleOf(r);
            certTitle.color = r.playerEscaped ? theme.emerald : theme.oxblood;
            certBody.text = Compose(r, name);
            certificate.gameObject.SetActive(true);
            Play(r.playerEscaped ? theme.stamp : theme.refuse);
        }

        public void HideResults() => certificate.gameObject.SetActive(false);

        public static string TitleOf(RoundResult r) => r.endReason == "sealed" ? "THE FLOOR SEALED" : r.playerEscaped ? "ESCAPED" : "LEFT BEHIND";

        public void SetShareStatus(string text) => shareStatus.text = text ?? "";

        /// <summary>The certificate text. Every number and reason comes from the RoundResult.</summary>
        public static string Compose(RoundResult r, Func<string, string> name)
        {
            var s = new StringBuilder();
            void Head(string h) => s.Append("\n<b><size=115%>").Append(h).Append("</size></b>\n");

            if (r.endReason == "sealed")
            {
                s.Append("The elevator never ran, and the floor sealed with everyone inside.\n");
                if (r.repairsMissing.Count > 0) s.Append("Still broken: ").Append(string.Join(", ", r.repairsMissing)).Append(".\n");
                if (!string.IsNullOrEmpty(r.saboteurId)) s.Append(name(r.saboteurId)).Append(" was the saboteur, and got what they wanted.\n");
            }
            else
            {
                s.Append($"The vote: <b>{r.supportVotes} of {r.voters}</b> backed you (you needed {r.quota}).\n");
                s.Append("Seats: <b>").Append(r.seated.Count > 0 ? string.Join(", ", r.seated.Select(name)) : "nobody").Append("</b>\n");
                if (!string.IsNullOrEmpty(r.saboteurId))
                    s.Append($"The saboteur was <b>{name(r.saboteurId)}</b>: ")
                     .Append(r.saboteurBarred ? "named by the majority and barred from the elevator.\n" : r.saboteurEscaped ? "never exposed, and took a seat.\n" : "not exposed, but left behind anyway.\n");

                Head("WHY THEY VOTED THAT WAY");
                foreach (var v in r.votes)
                {
                    s.Append($"<b>{v.voterName}: {(v.support ? "SUPPORT" : "REJECT")}</b>{(v.pivotal ? " (pivotal)" : "")}\n");
                    if (v.reasons.Count == 0) s.Append("   No single reason stood out.\n");
                    foreach (var reason in v.reasons) s.Append("   ").Append(reason).Append('\n');
                }
            }

            var mine = r.pacts.Where(p => p.promisorId == FinaleEngine.Player).ToList();
            var theirs = r.pacts.Where(p => p.promiseeId == FinaleEngine.Player).ToList();
            if (mine.Count + theirs.Count > 0) Head("PACTS");
            foreach (var p in mine.Take(12))
            {
                string state = !p.verifiable ? "UNVERIFIABLE" : Stamp(p.status);
                string knew = p.whoKnew.Count > 0 ? "  known to: " + string.Join(", ", p.whoKnew.Select(name)) : "";
                s.Append($"{state}: you to {name(p.promiseeId)}: {p.terms}{knew}\n");
            }
            if (mine.Count > 12) s.Append($"… and {mine.Count - 12} more of yours\n");
            foreach (var p in theirs.Take(6)) s.Append($"{Stamp(p.status)}: {name(p.promisorId)} to you: {p.terms}\n");

            if (r.standings.Count > 0)
            {
                Head("SEAT STANDINGS");
                foreach (var st in r.standings)
                    s.Append($"{name(st.characterId)}: {st.standing:+0.00;-0.00}{(st.seated ? " [seated]" : "")}{(st.barred ? " [barred]" : "")}{(st.endorsed ? " [you endorsed]" : "")}\n");
                foreach (var line in r.stability) s.Append(line).Append('\n');
            }
            if (r.keyMoments.Count > 0)
            {
                Head("KEY MOMENTS");
                foreach (var m in r.keyMoments) s.Append($"{(int)m.gameTime / 60}:{(int)m.gameTime % 60:00}  {m.sentence}\n");
            }
            Head("STATS");
            s.Append($"Round: {(int)r.gameSeconds / 60}:{(int)r.gameSeconds % 60:00} · seed {r.seed}");
            if (!float.IsNaN(r.cefVow)) s.Append($" · reasons that really moved the vote: {r.cefVow:P0}");
            s.Append('\n');
            return s.ToString();
        }

        public static string Stamp(string status) => status switch
        {
            "Fulfilled" => "KEPT",
            "Broken" => "BROKEN",
            "Expired" => "EXPIRED",
            "Impossible" => "IMPOSSIBLE",
            "Cancelled" => "CALLED OFF",
            _ => status.ToUpperInvariant()
        };

        private void Play(AudioClip clip)
        {
            if (clip != null && audioSource != null) audioSource.PlayOneShot(clip, theme.volume);
        }

        // ================================================================== construction

        public static FinaleView Build(UITheme theme)
        {
            var root = new GameObject("FinaleUI", typeof(RectTransform));
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
            root.AddComponent<TextScaler>();
            var v = root.AddComponent<FinaleView>();
            v.theme = theme;
            v.audioSource = root.AddComponent<AudioSource>();
            v.audioSource.playOnAwake = false;

            // Countdown: an old elevator floor dial (top centre).
            v.dial = DialogueView.Rect("Dial", root.transform);
            v.dial.anchorMin = v.dial.anchorMax = new Vector2(0.5f, 1f);
            v.dial.pivot = new Vector2(0.5f, 1f);
            v.dial.sizeDelta = new Vector2(256, 140);
            v.dial.anchoredPosition = new Vector2(0, -theme.safeMargin);
            UiKit.Fill(v.dial, theme.dialFace != null ? Color.white : theme.midnight, theme.dialFace);
            v.needle = DialogueView.Rect("Needle", v.dial);
            v.needle.anchorMin = v.needle.anchorMax = new Vector2(0.5f, 16f / 140f);
            v.needle.pivot = new Vector2(0.5f, 0f);
            v.needle.sizeDelta = new Vector2(10, 100);
            UiKit.Fill(v.needle, theme.needle != null ? Color.white : theme.brass, theme.needle);
            var clock = DialogueView.Rect("Clock", v.dial);
            clock.anchorMin = clock.anchorMax = new Vector2(0.5f, 0f);
            clock.pivot = new Vector2(0.5f, 1f);
            clock.anchoredPosition = new Vector2(0, -2);
            var clockRow = UiKit.Row(clock, 0f, TextAnchor.MiddleCenter);
            clockRow.padding = new RectOffset(16, 16, 2, 2);
            var clockFit = clock.gameObject.AddComponent<ContentSizeFitter>();
            clockFit.horizontalFit = clockFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            UiKit.Fill(clock, theme.midnight);
            v.dialText = DialogueView.MakeText(clock, "12:00", theme.labelFont, theme.labelSize + 2f, theme.cream, theme);
            v.dialText.textWrappingMode = TextWrappingModes.NoWrap;
            v.dial.gameObject.SetActive(false);

            // PA banner.
            v.banner = DialogueView.Rect("Banner", root.transform);
            v.banner.anchorMin = v.banner.anchorMax = new Vector2(0.5f, 1f);
            v.banner.pivot = new Vector2(0.5f, 1f);
            v.banner.sizeDelta = new Vector2(1100, 86);
            v.banner.anchoredPosition = new Vector2(0, -(theme.safeMargin + 190));
            DialogueView.Fill(v.banner, theme.midnight);
            DialogueView.Outline(v.banner.gameObject, theme.brass, 2f);
            v.bannerText = DialogueView.MakeText(v.banner, "", theme.labelFont, theme.labelSize, theme.cream, theme);
            DialogueView.Stretch(v.bannerText.rectTransform, 16, 6);
            v.bannerText.alignment = TextAlignmentOptions.Center;
            v.banner.gameObject.SetActive(false);

            // Choices (centre).
            v.choice = DialogueView.Rect("Choices", root.transform);
            v.choice.anchorMin = v.choice.anchorMax = new Vector2(0.5f, 0.5f);
            v.choice.sizeDelta = new Vector2(640, 560);
            UiKit.Paper(v.choice, theme);
            UiKit.Frame(v.choice, theme);
            var cl = v.choice.gameObject.AddComponent<VerticalLayoutGroup>();
            cl.padding = new RectOffset(20, 20, 20, 20);
            cl.spacing = 12;
            cl.childControlHeight = cl.childControlWidth = true;
            cl.childForceExpandHeight = false;
            v.choiceTitle = DialogueView.MakeText(v.choice, "", theme.subtitleFont, theme.subtitleSize, theme.oxblood, theme);
            v.choiceTitle.alignment = TextAlignmentOptions.Center;
            v.choiceList = DialogueView.Rect("List", v.choice);
            var ll = v.choiceList.gameObject.AddComponent<VerticalLayoutGroup>();
            ll.spacing = 8;
            ll.childControlHeight = ll.childControlWidth = true;
            ll.childForceExpandHeight = false;
            v.choiceList.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1;
            v.choiceDone = DialogueView.MakeButton(v.choice, "Done", theme.emerald, theme.cream, theme.labelSize, 52f, TextAlignmentOptions.Center, theme);
            v.choice.gameObject.SetActive(false);

            // Vote cards.
            v.cardRow = DialogueView.Rect("Cards", root.transform);
            var spot = DialogueView.Rect("Spotlight", v.cardRow);
            spot.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            spot.anchorMin = spot.anchorMax = new Vector2(0.5f, 0.5f);
            spot.sizeDelta = new Vector2(4000f, 4000f);
            UiKit.Fill(spot, new Color(0f, 0f, 0f, 0.62f));
            v.cardRow.anchorMin = new Vector2(0f, 0.5f);
            v.cardRow.anchorMax = new Vector2(1f, 0.5f);
            v.cardRow.sizeDelta = new Vector2(-2 * theme.safeMargin, 340);
            var row = v.cardRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 14;
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childControlHeight = row.childControlWidth = true;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = false;
            v.cardRow.gameObject.SetActive(false);

            // Results: an art-deco certificate over a midnight curtain.
            var curtain = v.certificate = DialogueView.Rect("Results", root.transform);
            DialogueView.Stretch(curtain, 0, 0);
            DialogueView.Fill(curtain, new Color(theme.midnight.r, theme.midnight.g, theme.midnight.b, 0.96f));
            var paper = DialogueView.Rect("Certificate", curtain);
            paper.anchorMin = paper.anchorMax = new Vector2(0.5f, 0.5f);
            paper.sizeDelta = new Vector2(1240, 1000);
            UiKit.Paper(paper, theme);
            var paperFrame = UiKit.Frame(paper, theme);
            var pl = paper.gameObject.AddComponent<VerticalLayoutGroup>();
            pl.padding = new RectOffset(32, 32, 24, 24);
            pl.spacing = 12;
            pl.childControlHeight = pl.childControlWidth = true;
            pl.childForceExpandHeight = false;
            v.certTitle = DialogueView.MakeText(paper, "ESCAPED", theme.titleFont, 72, theme.emerald, theme);
            v.certTitle.alignment = TextAlignmentOptions.Center;
            DialogueView.Layout(v.certTitle.rectTransform, 96);

            var scrollGo = new GameObject("Scroll", typeof(RectTransform));
            scrollGo.transform.SetParent(paper, false);
            scrollGo.AddComponent<LayoutElement>().flexibleHeight = 1;
            var scroll = scrollGo.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            var viewport = DialogueView.Rect("Viewport", scrollGo.transform);
            DialogueView.Stretch(viewport, 0, 0);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = DialogueView.Rect("Content", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.sizeDelta = Vector2.zero;
            var contentLayout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            contentLayout.childControlHeight = contentLayout.childControlWidth = true;
            contentLayout.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;
            v.certBody = DialogueView.MakeText(content, "", theme.bodyFont, theme.bodySize - 2, theme.ink, theme);

            var buttons = DialogueView.Rect("Buttons", paper);
            DialogueView.Layout(buttons, 56);
            var bl = buttons.gameObject.AddComponent<HorizontalLayoutGroup>();
            bl.spacing = 12;
            bl.childControlHeight = bl.childControlWidth = true;
            bl.childForceExpandWidth = true;
            v.PlayAgain = DialogueView.MakeButton(buttons, "Play again", theme.brass, theme.midnight, theme.labelSize, 56f, TextAlignmentOptions.Center, theme);
            v.ReplaySeed = DialogueView.MakeButton(buttons, "Replay seed", theme.brass, theme.midnight, theme.labelSize, 56f, TextAlignmentOptions.Center, theme);
            v.CopySeed = DialogueView.MakeButton(buttons, "Copy seed", theme.brass, theme.midnight, theme.labelSize, 56f, TextAlignmentOptions.Center, theme);
            v.ShareCard = DialogueView.MakeButton(buttons, "Save result card", theme.emerald, theme.cream, theme.labelSize, 56f, TextAlignmentOptions.Center, theme);
            v.ToMenu = DialogueView.MakeButton(buttons, "Menu", theme.oxblood, theme.cream, theme.labelSize, 56f, TextAlignmentOptions.Center, theme);
            v.shareStatus = DialogueView.MakeText(paper, "", theme.bodyFont, theme.smallSize, theme.mutedInk, theme);
            v.shareStatus.alignment = TextAlignmentOptions.Center;
            paperFrame.SetAsLastSibling();
            curtain.gameObject.SetActive(false);
            return v;
        }
    }
}

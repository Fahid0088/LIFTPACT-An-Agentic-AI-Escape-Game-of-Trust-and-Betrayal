using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LiftPact.UI
{
    /// <summary>The intro's words: the blackout curtain, the PA line, one name card per stranger. FrontEnd runs the timeline.</summary>
    public class IntroView : ScreenView
    {
        public Image curtain;
        public TextMeshProUGUI paText, cardName, cardHook;
        public RectTransform card;
        public Button skip;

        public void SetCurtain(float alpha) => curtain.color = new Color(0f, 0f, 0f, alpha);

        public void SetPa(string text)
        {
            paText.gameObject.SetActive(!string.IsNullOrEmpty(text));
            paText.text = text ?? "";
        }

        public void SetCard(string name, Color signature, string hook)
        {
            card.gameObject.SetActive(name != null);
            if (name == null) return;
            cardName.text = name.ToUpperInvariant();
            cardName.color = Color.Lerp(signature, Color.white, 0.5f);
            cardHook.text = hook;
        }

        public static IntroView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("IntroUI", 100);
            var v = go.AddComponent<IntroView>();
            v.theme = t;
            var root = v.root = UiKit.Rect("Root", go.transform);
            UiKit.Stretch(root);

            var black = UiKit.Rect("Curtain", root);
            UiKit.Stretch(black);
            v.curtain = UiKit.Fill(black, Color.black);

            v.paText = UiKit.Text(black, "", t.labelFont, t.subtitleSize, t.cream, t);
            var pr = v.paText.rectTransform;
            pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.5f);
            pr.sizeDelta = new Vector2(1240f, 400f);
            v.paText.alignment = TextAlignmentOptions.Center;

            v.card = UiKit.Rect("Card", root);
            v.card.anchorMin = v.card.anchorMax = v.card.pivot = new Vector2(0.5f, 0f);
            v.card.anchoredPosition = new Vector2(0f, 110f);
            v.card.sizeDelta = new Vector2(1000f, 170f);
            UiKit.Fill(v.card, new Color(t.midnight.r, t.midnight.g, t.midnight.b, 0.95f));
            UiKit.Column(v.card, 6f).padding = new RectOffset(30, 30, 26, 20);
            UiKit.Frame(v.card, t);
            v.cardName = UiKit.Text(v.card, "", t.titleFont, t.titleSize + 4f, t.cream, t);
            v.cardName.alignment = TextAlignmentOptions.Center;
            v.cardHook = UiKit.Text(v.card, "", t.bodyFont, t.bodySize + 4f, t.cream, t);
            v.cardHook.alignment = TextAlignmentOptions.Center;
            v.card.gameObject.SetActive(false);

            v.skip = UiKit.Plaque(root, t, "Skip  (Space)", t.oxblood, t.cream, t.labelSize, 46f);
            var sr = (RectTransform)v.skip.transform;
            sr.anchorMin = sr.anchorMax = sr.pivot = new Vector2(1f, 0f);
            sr.sizeDelta = new Vector2(220f, 46f);
            sr.anchoredPosition = new Vector2(-t.safeMargin - 8f, t.safeMargin + 8f);
            root.gameObject.SetActive(false);
            return v;
        }
    }
}

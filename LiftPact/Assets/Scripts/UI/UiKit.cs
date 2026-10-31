using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LiftPact.UI
{
    /// <summary>
    /// The art-deco kit every screen is built from: canvases (1920×1080, match 0.5), brass-framed paper panels with an oxblood
    /// strip, plaques, stamps, sliders, scroll lists. Reads the UITheme; with a bare runtime theme (no sprites) it falls back
    /// to flat colour. Plaques and panels come from the kit prefabs when the theme has them.
    /// </summary>
    public static class UiKit
    {
        public const int ReferenceWidth = 1920, ReferenceHeight = 1080;
        private const float StripHeight = 64f;

        public static GameObject NewCanvas(string name, int order)
        {
            var root = new GameObject(name, typeof(RectTransform));
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
            root.AddComponent<TextScaler>();
            return root;
        }

        public static RectTransform Rect(string name, Transform parent) => DialogueView.Rect(name, parent);
        public static void Stretch(RectTransform r, float x = 0f, float y = 0f) => DialogueView.Stretch(r, x, y);
        public static void Height(RectTransform r, float height) => DialogueView.Layout(r, height);

        public static TextMeshProUGUI Text(Transform parent, string text, TMP_FontAsset font, float size, Color color, UITheme t) =>
            DialogueView.MakeText(parent, text, font, size, color, t);

        public static Image Fill(RectTransform r, Color c, Sprite sprite = null, Image.Type type = Image.Type.Simple)
        {
            if (!r.gameObject.TryGetComponent<Image>(out var img)) img = r.gameObject.AddComponent<Image>();
            img.color = c;
            img.sprite = sprite;
            img.type = sprite != null ? type : Image.Type.Simple;
            img.raycastTarget = false;
            return img;
        }

        public static Image Paper(RectTransform r, UITheme t) => Fill(r, t.cream, t.paper, Image.Type.Tiled);
        public static Image Leather(RectTransform r, UITheme t) => Fill(r, t.leather, t.leatherGrain, Image.Type.Tiled);
        public static Image Cork(RectTransform r, UITheme t) => Fill(r, t.cork, t.corkGrain, Image.Type.Tiled);

        /// <summary>A brass frame laid over a rect, outside any layout group.</summary>
        public static RectTransform Frame(RectTransform r, UITheme t, float outset = 0f)
        {
            var frame = Rect("Frame", r);
            frame.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            Stretch(frame, -outset, -outset);
            var img = Fill(frame, Color.white, t.brassFrame, Image.Type.Sliced);
            img.fillCenter = false;
            if (t.brassFrame == null) img.enabled = false;
            if (t.brassFrame == null) DialogueView.Outline(r.gameObject, t.brass, 3f);
            return frame;
        }

        public static RectTransform BuildPanelPrefab(Transform parent, UITheme t)
        {
            var r = Rect("Panel", parent);
            Paper(r, t);
            var strip = Rect("Strip", r);
            strip.anchorMin = new Vector2(0f, 1f);
            strip.anchorMax = new Vector2(1f, 1f);
            strip.pivot = new Vector2(0.5f, 1f);
            strip.sizeDelta = new Vector2(0f, StripHeight);
            Fill(strip, t.oxblood);
            var title = Text(strip, "", t.subtitleFont, t.subtitleSize + 4, t.cream, t);
            title.name = "Title";
            Stretch(title.rectTransform, 24f, 4f);
            title.alignment = TextAlignmentOptions.Center;
            title.fontStyle = FontStyles.Bold;
            var body = Rect("Body", r);
            Stretch(body, 28f, 22f);
            Frame(r, t);
            return r;
        }

        /// <summary>A centred paper panel; an empty title drops the strip. Put the content in Body().</summary>
        public static RectTransform Panel(Transform parent, UITheme t, string title, Vector2 size)
        {
            var r = t.panelPrefab != null ? (RectTransform)UnityEngine.Object.Instantiate(t.panelPrefab, parent).transform : BuildPanelPrefab(parent, t);
            r.name = "Panel";
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = size;
            r.anchoredPosition = Vector2.zero;
            var strip = (RectTransform)r.Find("Strip");
            var body = (RectTransform)r.Find("Body");
            bool hasTitle = !string.IsNullOrEmpty(title);
            strip.gameObject.SetActive(hasTitle);
            if (hasTitle) strip.GetComponentInChildren<TextMeshProUGUI>(true).text = title;
            body.offsetMax = new Vector2(-28f, -(hasTitle ? StripHeight + 18f : 22f));
            return r;
        }

        public static RectTransform Body(RectTransform panel) => (RectTransform)panel.Find("Body");

        public static RectTransform BuildPlaquePrefab(Transform parent, UITheme t)
        {
            var r = Rect("Plaque", parent);
            var img = Fill(r, Color.white, t.plaque, Image.Type.Sliced);
            img.raycastTarget = true;
            var b = r.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var colors = b.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.18f, 1.18f, 1.18f);
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.78f, 0.78f, 0.78f);
            colors.disabledColor = new Color(0.62f, 0.62f, 0.62f, 0.7f);
            colors.colorMultiplier = 1.2f;
            b.colors = colors;
            r.gameObject.AddComponent<UiButtonFeel>().theme = t;
            var label = Text(r, "", t.labelFont, t.labelSize, Color.white, t);
            label.name = "Label";
            Stretch(label.rectTransform, 12f, 2f);
            label.alignment = TextAlignmentOptions.Center;
            return r;
        }

        /// <summary>A plaque in a layout group (height) or placed by hand.</summary>
        public static Button Plaque(Transform parent, UITheme t, string label, Color bg, Color fg, float size, float height, TextAlignmentOptions align = TextAlignmentOptions.Center)
        {
            var r = t.plaquePrefab != null ? (RectTransform)UnityEngine.Object.Instantiate(t.plaquePrefab, parent).transform : BuildPlaquePrefab(parent, t);
            r.name = "Plaque";
            Height(r, height);
            r.GetComponent<Image>().color = bg;
            r.GetComponent<UiButtonFeel>().theme = t;
            var text = r.GetComponentInChildren<TextMeshProUGUI>(true);
            text.text = label;
            text.color = fg;
            text.fontSize = size;
            text.alignment = align;
            return r.GetComponent<Button>();
        }

        public static Button BrassPlaque(Transform parent, UITheme t, string label, float height = 54f) =>
            Plaque(parent, t, label, t.brass, t.midnight, t.labelSize, height);

        public static void SetLabel(Button b, string text) => b.GetComponentInChildren<TextMeshProUGUI>(true).text = text;

        public static Image Icon(Transform parent, Sprite sprite, float size, Color color)
        {
            var r = Rect("Icon", parent);
            r.sizeDelta = new Vector2(size, size);
            var le = r.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = le.minWidth = size;
            le.preferredHeight = le.minHeight = size;
            var img = Fill(r, color, sprite);
            img.preserveAspect = true;
            return img;
        }

        /// <summary>A rubber stamp: ring, icon and word, so a verdict never rests on colour alone.</summary>
        public static RectTransform Stamp(Transform parent, UITheme t, string word, Sprite icon, Color color, float height, float tilt = -4f)
        {
            var r = Rect("Stamp", parent);
            var img = Fill(r, color, t.stampRing, Image.Type.Sliced);
            img.fillCenter = false;
            r.localRotation = Quaternion.Euler(0f, 0f, tilt);
            var row = r.gameObject.AddComponent<HorizontalLayoutGroup>();
            int pad = Mathf.RoundToInt(height * 0.26f);
            row.padding = new RectOffset(pad + 6, pad + 8, pad, pad);
            row.spacing = height * 0.16f;
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            Icon(r, icon, height * 0.6f, color);
            var text = Text(r, word, t.labelFont, Mathf.Max(18f, height * 0.56f), color, t);
            text.name = "Word";
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.alignment = TextAlignmentOptions.Midline;
            var fit = r.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return r;
        }

        /// <summary>A scrolling column; add rows to the returned content.</summary>
        public static RectTransform ScrollColumn(Transform parent, float spacing = 10f)
        {
            var go = new GameObject("Scroll", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var hit = go.AddComponent<Image>();
            hit.color = Color.clear;
            var scroll = go.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            var viewport = Rect("Viewport", go.transform);
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Rect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            var col = content.gameObject.AddComponent<VerticalLayoutGroup>();
            col.spacing = spacing;
            col.childControlHeight = col.childControlWidth = true;
            col.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;
            return content;
        }

        public static VerticalLayoutGroup Column(RectTransform r, float spacing = 10f, int pad = 0)
        {
            var col = r.gameObject.AddComponent<VerticalLayoutGroup>();
            col.spacing = spacing;
            col.padding = new RectOffset(pad, pad, pad, pad);
            col.childControlHeight = col.childControlWidth = true;
            col.childForceExpandHeight = false;
            col.childForceExpandWidth = true;
            return col;
        }

        public static HorizontalLayoutGroup Row(RectTransform r, float spacing = 10f, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var row = r.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.spacing = spacing;
            row.childAlignment = align;
            row.childControlHeight = row.childControlWidth = true;
            row.childForceExpandHeight = false;
            row.childForceExpandWidth = false;
            return row;
        }

        public static Slider Slider(Transform parent, UITheme t, float min, float max)
        {
            var r = Rect("Slider", parent);
            Height(r, 36f);
            r.gameObject.GetComponent<LayoutElement>().flexibleWidth = 1f;
            var track = Rect("Track", r);
            track.anchorMin = new Vector2(0f, 0.5f);
            track.anchorMax = new Vector2(1f, 0.5f);
            track.sizeDelta = new Vector2(0f, 8f);
            Fill(track, t.mutedInk);
            var fillArea = Rect("FillArea", r);
            fillArea.anchorMin = new Vector2(0f, 0.5f);
            fillArea.anchorMax = new Vector2(1f, 0.5f);
            fillArea.sizeDelta = new Vector2(0f, 8f);
            var fill = Rect("Fill", fillArea);
            fill.sizeDelta = Vector2.zero;
            Fill(fill, t.oxblood);
            var handleArea = Rect("HandleArea", r);
            Stretch(handleArea, 12f, 0f);
            var handle = Rect("Handle", handleArea);
            handle.sizeDelta = new Vector2(24f, 0f);
            var knob = Fill(handle, t.brass, t.plaque, Image.Type.Sliced);
            knob.raycastTarget = true;
            var s = r.gameObject.AddComponent<Slider>();
            s.fillRect = fill;
            s.handleRect = handle;
            s.targetGraphic = knob;
            s.minValue = min;
            s.maxValue = max;
            return s;
        }

        /// <summary>A straight line between two local points of a parent (the board's red string).</summary>
        public static RectTransform Line(RectTransform parent, Vector2 a, Vector2 b, Color color, float width)
        {
            var r = Rect("String", parent);
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = a;
            r.sizeDelta = new Vector2(Vector2.Distance(a, b), width);
            r.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg);
            Fill(r, color);
            return r;
        }
    }

    /// <summary>Hover and click sounds through one 2D source that survives nothing: it lives with the current scene.</summary>
    public static class UiAudio
    {
        private static AudioSource source;

        public static void Play(AudioClip clip, float volume = 0.6f)
        {
            if (clip == null) return;
            if (source == null)
            {
                var go = new GameObject("UiAudio");
                source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.ignoreListenerPause = true;
            }
            source.PlayOneShot(clip, volume * LiftPact.Core.GameSettings.SfxVolume);
        }
    }
}

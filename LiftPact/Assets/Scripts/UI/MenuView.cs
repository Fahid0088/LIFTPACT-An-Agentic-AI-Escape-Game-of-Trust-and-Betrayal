using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LiftPact.UI
{
    /// <summary>
    /// The main menu: a dark column of brass plaques over the hotel, title in Limelight. Play, Seed, Mode (Story / Calm), Settings,
    /// How to play, Credits, the Research toggle with its condition selector, and the privacy note. FrontEnd wires it.
    /// </summary>
    public class MenuView : ScreenView
    {
        public const string Tagline = "Five strangers. Three seats. Every promise matters.";
        public const string PrivacyNote = "No account, no tracking: each round gets a random id. What you type to the characters may go to an AI service, so don't type anything private.";

        public Button play, mode, settings, howTo, credits, research, condition, quit;
        public TMP_InputField seedInput;
        public TextMeshProUGUI researchNote, privacy;

        /// <summary>The note is set from the constant at start, so a prefab built before the wording changed still shows the current one.</summary>
        private void Awake()
        {
            if (privacy == null)
                privacy = GetComponentsInChildren<TextMeshProUGUI>(true).FirstOrDefault(t => t.text.StartsWith("Your typed messages") || t.text.StartsWith("No account"));
            if (privacy != null) privacy.text = PrivacyNote;
        }

        public static MenuView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("MenuUI", 90);
            var v = go.AddComponent<MenuView>();
            v.theme = t;
            var root = v.root = UiKit.Rect("Root", go.transform);
            UiKit.Stretch(root);

            var column = UiKit.Rect("Column", root);
            column.anchorMin = new Vector2(0f, 0f);
            column.anchorMax = new Vector2(0f, 1f);
            column.pivot = new Vector2(0f, 0.5f);
            column.sizeDelta = new Vector2(620f, -2f * t.safeMargin);
            column.anchoredPosition = new Vector2(t.safeMargin + 24f, 0f);
            UiKit.Fill(column, new Color(t.midnight.r, t.midnight.g, t.midnight.b, 0.95f));
            var col = UiKit.Column(column, 9f);
            col.padding = new RectOffset(42, 42, 34, 28);
            UiKit.Frame(column, t);

            var title = UiKit.Text(column, "LIFTPACT", t.titleFont, 92f, t.brass, t);
            title.alignment = TextAlignmentOptions.Center;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            var tag = UiKit.Text(column, Tagline, t.subtitleFont, 32f, t.cream, t);
            tag.alignment = TextAlignmentOptions.Center;
            tag.margin = new Vector4(0f, 0f, 0f, 12f);

            v.play = UiKit.Plaque(column, t, "Play", t.brass, t.midnight, t.labelSize + 8f, 66f);

            var seedRow = UiKit.Rect("SeedRow", column);
            UiKit.Height(seedRow, 52f);
            UiKit.Row(seedRow, 10f);
            var seedLabel = UiKit.Text(seedRow, "Seed", t.labelFont, t.labelSize, t.cream, t);
            seedLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 74f;
            v.seedInput = SeedField(seedRow, t);

            v.mode = Secondary(column, t, "Mode: Story");
            v.settings = Secondary(column, t, "Settings");
            v.howTo = Secondary(column, t, "How to play");
            v.credits = Secondary(column, t, "Credits & licences");
            v.research = UiKit.Plaque(column, t, "Research mode: off", t.emerald, t.cream, t.labelSize, 48f);
            v.condition = UiKit.Plaque(column, t, "Condition: C", t.emerald, t.cream, t.labelSize, 48f);
            v.researchNote = UiKit.Text(column, "F1 world · F2 inspector · F3 tell · P template pacts · overlay on the HUD", t.bodyFont, t.smallSize, t.cream, t);
            v.quit = Secondary(column, t, "Quit");

            var spacer = UiKit.Rect("Spacer", column);
            spacer.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            v.privacy = UiKit.Text(column, PrivacyNote, t.bodyFont, t.smallSize, t.cream, t);
            v.privacy.alignment = TextAlignmentOptions.Center;
            return v;
        }

        private static Button Secondary(Transform parent, UITheme t, string label) => UiKit.Plaque(parent, t, label, t.oxblood, t.cream, t.labelSize, 48f);

        private static TMP_InputField SeedField(Transform parent, UITheme t)
        {
            var r = UiKit.Rect("SeedInput", parent);
            UiKit.Height(r, 48f);
            r.GetComponent<LayoutElement>().flexibleWidth = 1f;
            var bg = UiKit.Fill(r, t.cream);
            bg.raycastTarget = true;
            var area = UiKit.Rect("Text Area", r);
            UiKit.Stretch(area, 12f, 6f);
            area.gameObject.AddComponent<RectMask2D>();
            var placeholder = UiKit.Text(area, "new every round", t.bodyFont, t.bodySize, t.mutedInk, t);
            placeholder.fontStyle = FontStyles.Italic;
            placeholder.textWrappingMode = TextWrappingModes.NoWrap;
            UiKit.Stretch(placeholder.rectTransform);
            placeholder.alignment = TextAlignmentOptions.MidlineLeft;
            var text = UiKit.Text(area, "", t.bodyFont, t.bodySize, t.ink, t);
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.richText = false;
            UiKit.Stretch(text.rectTransform);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            var field = r.gameObject.AddComponent<TMP_InputField>();
            field.targetGraphic = bg;
            field.textViewport = area;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.characterLimit = 10;
            field.contentType = TMP_InputField.ContentType.IntegerNumber;
            field.fontAsset = t.Font(t.bodyFont);
            field.pointSize = t.bodySize;
            return field;
        }
    }
}

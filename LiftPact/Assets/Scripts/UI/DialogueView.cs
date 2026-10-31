using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Core;

namespace LiftPact.UI
{
    public enum DialogueChip { AskAbout, OfferDeal, MakePromise, ShowEvidence, AskForItem, GiveItem, Accuse, Goodbye }

    /// <summary>
    /// The themed dialogue panel (uGUI + TextMeshPro), a Disco-Elysium-like right-hand column: oxblood header with the
    /// NPC's name in its signature colour and the perceived mood, a live portrait, the scrolling conversation log on
    /// cream paper, a thinking indicator, quick-action chips, a 200-character input, plus overlays for choices,
    /// cards ("Seal the pact?") and the PACT SEALED stamp. Pure view: DialogueController drives it.
    /// Built from a UITheme by Build() (the Editor saves it as Assets/Prefabs/UI/DialogueUI.prefab).
    /// </summary>
    public class DialogueView : MonoBehaviour
    {
        public static readonly string[] ChipLabels = { "Ask about…", "Offer a deal", "Make a promise", "Show evidence", "Ask for an item", "Give an item", "Accuse", "Goodbye" };
        public const int MaxInput = 200;

        public UITheme theme;
        public RectTransform panel;
        public Image signatureBar;
        public TextMeshProUGUI nameText, moodText, roleText, turnsText, thinkingText, hintText;
        public RawImage portrait;
        public ScrollRect logScroll;
        public RectTransform logContent;
        public TMP_InputField input;
        public Button sendButton, toneButton;
        public TextMeshProUGUI toneLabel;
        public List<Button> chips = new List<Button>();
        public RectTransform choicePanel, choiceList;
        public TextMeshProUGUI choiceTitle;
        public Button choiceBack;
        public RectTransform card;
        public TextMeshProUGUI cardTitle, cardBody, cardDsl, cardNote;
        public Button cardConfirm, cardCancel;
        public TextMeshProUGUI cardConfirmLabel, cardCancelLabel;
        public TextMeshProUGUI stampText;
        public Image stampRing;
        public RectTransform stampPlate;
        public RectTransform initiative;
        public TextMeshProUGUI initiativeText;
        public AudioSource audioSource;

        public event Action<string> Submitted;
        public event Action<DialogueChip> ChipPressed;

        private readonly List<Action> choiceActions = new List<Action>();
        private Action cardYes, cardNo;
        private TextMeshProUGUI typing;
        private Coroutine typewriter, stampRoutine;

        public bool ChoicesOpen => choicePanel != null && choicePanel.gameObject.activeSelf;
        public bool CardOpen => card != null && card.gameObject.activeSelf;
        public int ChoiceCount => choiceActions.Count;

        private void Awake() => Wire();

        private bool wired;

        /// <summary>Hooks up button events (runtime only; prefab references survive, listeners don't).</summary>
        public void Wire()
        {
            if (wired || panel == null) return;
            wired = true;
            for (int i = 0; i < chips.Count; i++)
            {
                var chip = (DialogueChip)i;
                chips[i].onClick.AddListener(() => { Click(); ChipPressed?.Invoke(chip); });
            }
            sendButton.onClick.AddListener(Submit);
            input.onSubmit.AddListener(_ => Submit());
            input.characterLimit = MaxInput;
            choiceBack.onClick.AddListener(() => { Click(); HideChoices(); });
            cardConfirm.onClick.AddListener(() => { var a = cardYes; HideCard(); a?.Invoke(); });
            cardCancel.onClick.AddListener(() => { var a = cardNo; HideCard(); a?.Invoke(); });
        }

        private void Submit()
        {
            string text = input.text?.Trim();
            if (typing != null) { SkipTypewriter(); if (string.IsNullOrEmpty(text)) return; }
            if (string.IsNullOrEmpty(text)) return;
            input.text = "";
            Submitted?.Invoke(text.Length > MaxInput ? text.Substring(0, MaxInput) : text);
            input.ActivateInputField();
        }

        // ------------------------------------------------------------------ content

        public void Show(string displayName, Color signature, string role, Texture portraitTexture)
        {
            Wire();
            gameObject.SetActive(true);
            panel.gameObject.SetActive(true);
            foreach (Transform child in logContent) Destroy(child.gameObject);
            nameText.text = displayName.ToUpperInvariant();
            nameText.color = Color.Lerp(signature, Color.white, 0.35f);
            signatureBar.color = signature;
            roleText.text = role;
            portrait.texture = portraitTexture;
            portrait.color = portraitTexture != null ? Color.white : theme.midnight;
            HideChoices();
            HideCard();
            SetThinking(null);
            input.text = "";
            Play(theme.open);
        }

        public void Hide()
        {
            SkipTypewriter();
            HideChoices();
            HideCard();
            panel.gameObject.SetActive(false);
            Play(theme.close);
        }

        public void SetMood(string mood) => moodText.text = mood;
        public void SetTurns(int left, int max) => turnsText.text = left > 0 ? $"{left} of {max} turns left" : "Last word";
        public void SetTone(string tone) => toneLabel.text = "Tone: " + tone;

        public void SetThinking(string who)
        {
            thinkingText.gameObject.SetActive(who != null);
            if (who != null) thinkingText.text = who + " is thinking…";
        }

        public void SetInputEnabled(bool on)
        {
            input.interactable = on;
            sendButton.interactable = on;
            foreach (var c in chips) c.interactable = on;
        }

        public void FocusInput()
        {
            if (input.interactable) { input.Select(); input.ActivateInputField(); }
        }

        /// <summary>Adds a line to the log. NPC lines are typed out (skip: Enter or click Send).</summary>
        public void AddLine(string speaker, Color speakerColor, string text, bool typewriterEffect = false, bool system = false)
        {
            var go = new GameObject("Line", typeof(RectTransform));
            go.transform.SetParent(logContent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = theme.Font(theme.bodyFont);
            t.fontSize = system ? theme.smallSize : theme.bodySize;
            t.color = system ? theme.mutedInk : theme.ink;
            t.richText = true;
            t.textWrappingMode = TextWrappingModes.Normal;
            string who = string.IsNullOrEmpty(speaker) ? "" : $"<b><color=#{ColorUtility.ToHtmlStringRGB(speakerColor)}>{Escape(speaker).ToUpperInvariant()}</color></b>  ";
            t.text = system ? $"<i>{Escape(text)}</i>" : who + Escape(text);
            if (typewriterEffect && !system)
            {
                SkipTypewriter();
                typing = t;
                typewriter = StartCoroutine(Typewriter(t, who.Length));
            }
            GetComponent<TextScaler>()?.Refresh();
            StartCoroutine(ScrollToBottom());
        }

        private IEnumerator Typewriter(TextMeshProUGUI t, int startVisible)
        {
            t.ForceMeshUpdate();
            int total = t.textInfo.characterCount;
            float shown = Mathf.Min(total, CountVisible(t, startVisible));
            while (shown < total)
            {
                float cps = GameSettings.TextCps;
                shown = float.IsInfinity(cps) ? total : shown + Time.unscaledDeltaTime * cps;
                t.maxVisibleCharacters = Mathf.Min(total, (int)shown);
                yield return null;
            }
            t.maxVisibleCharacters = 99999;
            typing = null;
        }

        private static int CountVisible(TextMeshProUGUI t, int markupLength) => Mathf.Max(0, t.GetParsedText().IndexOf("  ", StringComparison.Ordinal) + 2);

        public void SkipTypewriter()
        {
            if (typewriter != null) StopCoroutine(typewriter);
            if (typing != null) typing.maxVisibleCharacters = 99999;
            typewriter = null;
            typing = null;
        }

        private IEnumerator ScrollToBottom()
        {
            yield return null;
            Canvas.ForceUpdateCanvases();
            logScroll.verticalNormalizedPosition = 0f;
        }

        // ------------------------------------------------------------------ choices

        public void ShowChoices(string title, IList<(string label, Action action)> options)
        {
            HideCard();
            choiceTitle.text = title;
            foreach (Transform child in choiceList) Destroy(child.gameObject);
            choiceActions.Clear();
            for (int i = 0; i < options.Count; i++)
            {
                var opt = options[i];
                choiceActions.Add(opt.action);
                var b = MakeButton(choiceList, $"{i + 1}.  {opt.label}", theme.cream, theme.ink, theme.labelSize - 2, 44f, TextAlignmentOptions.MidlineLeft);
                int index = i;
                b.onClick.AddListener(() => Choose(index));
            }
            if (options.Count == 0)
            {
                var none = MakeText(choiceList, "Nothing to choose here.", theme.bodyFont, theme.smallSize, theme.mutedInk);
                none.fontStyle = FontStyles.Italic;
            }
            choicePanel.gameObject.SetActive(true);
        }

        /// <summary>Number keys 1..9 pick a choice.</summary>
        public void Choose(int index)
        {
            if (index < 0 || index >= choiceActions.Count) return;
            var a = choiceActions[index];
            Click();
            HideChoices();
            a?.Invoke();
        }

        public void HideChoices()
        {
            if (choicePanel != null) choicePanel.gameObject.SetActive(false);
            choiceActions.Clear();
        }

        // ------------------------------------------------------------------ cards + stamp

        public void ShowCard(string title, string body, string dsl, string note, string yes, string no, Action onYes, Action onNo)
        {
            HideChoices();
            cardTitle.text = title;
            cardBody.text = body;
            cardDsl.text = dsl ?? "";
            cardDsl.gameObject.SetActive(!string.IsNullOrEmpty(dsl));
            cardNote.text = note ?? "";
            cardConfirmLabel.text = yes;
            cardCancelLabel.text = no;
            cardYes = onYes;
            cardNo = onNo;
            card.gameObject.SetActive(true);
            Play(theme.attention);
        }

        public void HideCard()
        {
            if (card != null) card.gameObject.SetActive(false);
            cardYes = cardNo = null;
        }

        /// <summary>The stamp always carries a word (PACT SEALED / REFUSED), never colour alone.</summary>
        public void Stamp(string text, bool good)
        {
            if (stampRoutine != null) StopCoroutine(stampRoutine);
            stampRoutine = StartCoroutine(StampRoutine(text, good ? theme.brass : theme.emergencyRed));
            Play(good ? theme.stamp : theme.refuse);
        }

        private IEnumerator StampRoutine(string text, Color color)
        {
            stampText.text = text;
            stampPlate.gameObject.SetActive(true);
            stampRing.color = color;
            var fade = stampPlate.GetComponent<CanvasGroup>();
            float t = 0f;
            while (t < 2.4f)
            {
                t += Time.unscaledDeltaTime;
                float punch = GameSettings.ReduceMotion ? 1f : Mathf.Lerp(1.6f, 1f, Mathf.Clamp01(t / 0.18f));
                stampPlate.localScale = Vector3.one * punch;
                stampText.color = color;
                fade.alpha = t < 1.8f ? 1f : Mathf.Clamp01((2.4f - t) / 0.6f);
                yield return null;
            }
            stampPlate.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ initiative plaque

        public void ShowInitiative(string text)
        {
            gameObject.SetActive(true);
            initiativeText.text = text;
            initiative.gameObject.SetActive(true);
            Play(theme.attention);
        }

        public void HideInitiative()
        {
            if (initiative != null) initiative.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ sound

        public void Click() => Play(theme.click);

        public void Play(AudioClip clip)
        {
            if (clip != null && audioSource != null) audioSource.PlayOneShot(clip, theme.volume);
        }

        private static string Escape(string s) => (s ?? "").Replace("<", "‹").Replace(">", "›");

        // ================================================================== construction

        /// <summary>Builds the whole hierarchy from the theme (no external sprites: flat panels and outlines).</summary>
        public static DialogueView Build(UITheme theme)
        {
            var root = new GameObject("DialogueUI", typeof(RectTransform));
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
            root.AddComponent<TextScaler>();
            var view = root.AddComponent<DialogueView>();
            view.theme = theme;
            view.audioSource = root.AddComponent<AudioSource>();
            view.audioSource.playOnAwake = false;
            view.audioSource.spatialBlend = 0f;
            float m = theme.safeMargin, pad = theme.padding;

            // ---- right column
            var panel = view.panel = Rect("Panel", root.transform);
            panel.anchorMin = new Vector2(1, 0); panel.anchorMax = new Vector2(1, 1); panel.pivot = new Vector2(1, 0.5f);
            panel.sizeDelta = new Vector2(theme.panelWidth, -2 * m);
            panel.anchoredPosition = new Vector2(-m, 0);
            UiKit.Paper(panel, theme);
            var panelFrame = UiKit.Frame(panel, theme);
            var col = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            col.padding = new RectOffset(0, 0, 0, (int)pad);
            col.spacing = theme.spacing;
            col.childControlHeight = col.childControlWidth = true;
            col.childForceExpandHeight = false;
            col.childForceExpandWidth = true;

            // header (oxblood strip, signature bar, name, mood)
            var header = Rect("Header", panel);
            Layout(header, 92);
            Fill(header, theme.oxblood);
            var hl = header.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.padding = new RectOffset(0, (int)pad, 0, 0);
            hl.spacing = 12;
            hl.childAlignment = TextAnchor.MiddleLeft;
            hl.childControlHeight = hl.childControlWidth = true;
            hl.childForceExpandWidth = false;
            var bar = Rect("SignatureBar", header);
            bar.gameObject.AddComponent<LayoutElement>().preferredWidth = 12;
            view.signatureBar = bar.gameObject.AddComponent<Image>();
            view.nameText = MakeText(header, "NAME", theme.titleFont, theme.titleSize, theme.cream, theme);
            view.nameText.textWrappingMode = TextWrappingModes.NoWrap;
            view.nameText.alignment = TextAlignmentOptions.MidlineLeft;
            view.nameText.overflowMode = TextOverflowModes.Ellipsis;
            view.nameText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            view.moodText = MakeText(header, "neutral", theme.labelFont, theme.labelSize, theme.cream, theme);
            view.moodText.alignment = TextAlignmentOptions.MidlineRight;
            view.moodText.gameObject.AddComponent<LayoutElement>().preferredWidth = 170;

            // portrait row
            var row = Rect("PortraitRow", panel);
            Layout(row, 236);
            var rl = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            rl.padding = new RectOffset((int)pad, (int)pad, 4, 0);
            rl.spacing = 14;
            rl.childControlHeight = rl.childControlWidth = true;
            rl.childForceExpandWidth = false;
            var frame = Rect("Portrait", row);
            var fe = frame.gameObject.AddComponent<LayoutElement>(); fe.preferredWidth = 190; fe.preferredHeight = 228;
            view.portrait = frame.gameObject.AddComponent<RawImage>();
            view.portrait.color = theme.midnight;
            Outline(frame.gameObject, theme.brass, 3f);
            var info = Rect("Info", row);
            info.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            var il = info.gameObject.AddComponent<VerticalLayoutGroup>();
            il.spacing = 6; il.childControlHeight = il.childControlWidth = true; il.childForceExpandHeight = false;
            view.roleText = MakeText(info, "", theme.bodyFont, theme.labelSize, theme.ink, theme);
            view.turnsText = MakeText(info, "", theme.labelFont, theme.smallSize, theme.mutedInk, theme);
            view.hintText = MakeText(info, "Type to talk, or use the plaques below.\nEnter: say · 1–9: choose · Esc: leave", theme.bodyFont, theme.smallSize, theme.mutedInk, theme);

            // log
            var logGo = new GameObject("Log", typeof(RectTransform));
            logGo.transform.SetParent(panel, false);
            var logRect = (RectTransform)logGo.transform;
            logGo.AddComponent<LayoutElement>().flexibleHeight = 1;
            UiKit.Fill(logRect, Color.Lerp(theme.cream, Color.white, 0.35f), theme.paper, Image.Type.Tiled);
            var scroll = view.logScroll = logGo.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            var viewport = Rect("Viewport", logRect);
            Stretch(viewport, pad, pad);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = view.logContent = Rect("Content", viewport);
            content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(0.5f, 1);
            content.sizeDelta = Vector2.zero;
            var cl = content.gameObject.AddComponent<VerticalLayoutGroup>();
            cl.spacing = 10; cl.childControlHeight = cl.childControlWidth = true; cl.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;

            // thinking indicator
            view.thinkingText = MakeText(panel, "…", theme.bodyFont, theme.smallSize, theme.mutedInk, theme);
            view.thinkingText.fontStyle = FontStyles.Italic;
            view.thinkingText.margin = new Vector4(pad, 0, pad, 0);
            Layout(view.thinkingText.rectTransform, 26);

            // chips (brass plaques, two rows of four)
            var chipsRect = Rect("Chips", panel);
            Layout(chipsRect, 2 * 52 + 8);
            var grid = chipsRect.gameObject.AddComponent<GridLayoutGroup>();
            grid.padding = new RectOffset((int)pad, (int)pad, 0, 0);
            grid.cellSize = new Vector2((theme.panelWidth - 2 * pad - 3 * 8) / 4f, 52);
            grid.spacing = new Vector2(8, 8);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 4;
            foreach (var label in ChipLabels)
                view.chips.Add(MakeButton(chipsRect, label, theme.brass, theme.midnight, 18f, 52, TextAlignmentOptions.Center, theme));

            // input row
            var inputRow = Rect("InputRow", panel);
            Layout(inputRow, 54);
            var ir = inputRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            ir.padding = new RectOffset((int)pad, (int)pad, 0, 0);
            ir.spacing = 8; ir.childControlHeight = ir.childControlWidth = true; ir.childForceExpandWidth = false;
            view.input = MakeInput(inputRow, theme);
            view.input.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            view.toneButton = MakeButton(inputRow, "Tone: friendly", theme.emerald, theme.cream, 18f, 54, TextAlignmentOptions.Center, theme);
            view.toneButton.gameObject.AddComponent<LayoutElement>().preferredWidth = 120;
            view.toneLabel = view.toneButton.GetComponentInChildren<TextMeshProUGUI>();
            view.sendButton = MakeButton(inputRow, "Say", theme.oxblood, theme.cream, theme.labelSize, 54, TextAlignmentOptions.Center, theme);
            view.sendButton.gameObject.AddComponent<LayoutElement>().preferredWidth = 90;

            // ---- overlays inside the panel (below the header)
            var choice = view.choicePanel = Rect("Choices", panel);
            choice.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            Stretch(choice, 12, 12);
            choice.offsetMax = new Vector2(-12, -(92 + 12));
            UiKit.Paper(choice, theme);
            Outline(choice.gameObject, theme.oxblood, 2f);
            var chl = choice.gameObject.AddComponent<VerticalLayoutGroup>();
            chl.padding = new RectOffset((int)pad, (int)pad, (int)pad, (int)pad);
            chl.spacing = 10; chl.childControlHeight = chl.childControlWidth = true; chl.childForceExpandHeight = false;
            view.choiceTitle = MakeText(choice, "Choose", theme.subtitleFont, theme.subtitleSize, theme.oxblood, theme);
            view.choiceList = Rect("List", choice);
            var ll = view.choiceList.gameObject.AddComponent<VerticalLayoutGroup>();
            ll.spacing = 8; ll.childControlHeight = ll.childControlWidth = true; ll.childForceExpandHeight = false;
            view.choiceList.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1;
            view.choiceBack = MakeButton(choice, "Back", theme.oxblood, theme.cream, theme.labelSize, 46, TextAlignmentOptions.Center, theme);
            choice.gameObject.SetActive(false);

            var card = view.card = Rect("Card", panel);
            card.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            Stretch(card, 12, 12);
            card.offsetMax = new Vector2(-12, -(92 + 12));
            UiKit.Paper(card, theme);
            UiKit.Frame(card, theme);
            var cdl = card.gameObject.AddComponent<VerticalLayoutGroup>();
            cdl.padding = new RectOffset(22, 22, 22, 22);
            cdl.spacing = 14; cdl.childControlHeight = cdl.childControlWidth = true; cdl.childForceExpandHeight = false;
            view.cardTitle = MakeText(card, "SEAL THE PACT?", theme.subtitleFont, theme.subtitleSize + 4, theme.oxblood, theme);
            view.cardTitle.alignment = TextAlignmentOptions.Center;
            view.cardBody = MakeText(card, "", theme.bodyFont, theme.bodySize + 2, theme.ink, theme);
            view.cardDsl = MakeText(card, "", theme.labelFont, theme.smallSize, theme.mutedInk, theme);
            view.cardNote = MakeText(card, "", theme.bodyFont, theme.smallSize, theme.mutedInk, theme);
            view.cardNote.fontStyle = FontStyles.Italic;
            var spacer = Rect("Spacer", card);
            spacer.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1;
            var buttons = Rect("Buttons", card);
            Layout(buttons, 54);
            var bl = buttons.gameObject.AddComponent<HorizontalLayoutGroup>();
            bl.spacing = 14; bl.childControlHeight = bl.childControlWidth = true; bl.childForceExpandWidth = true;
            view.cardConfirm = MakeButton(buttons, "Seal it", theme.emerald, theme.cream, theme.labelSize, 54, TextAlignmentOptions.Center, theme);
            view.cardCancel = MakeButton(buttons, "Not now", theme.oxblood, theme.cream, theme.labelSize, 54, TextAlignmentOptions.Center, theme);
            view.cardConfirmLabel = view.cardConfirm.GetComponentInChildren<TextMeshProUGUI>();
            view.cardCancelLabel = view.cardCancel.GetComponentInChildren<TextMeshProUGUI>();
            card.gameObject.SetActive(false);

            // ---- stamp (screen centre, left of the panel)
            view.stampPlate = Rect("StampPlate", root.transform);
            var sr = view.stampPlate;
            sr.anchorMin = sr.anchorMax = new Vector2(0.345f, 0.62f);
            sr.sizeDelta = new Vector2(1040, 150);
            sr.localRotation = Quaternion.Euler(0, 0, 6f);
            Fill(sr, theme.midnight);
            sr.gameObject.AddComponent<CanvasGroup>();
            view.stampText = MakeText(sr, "PACT SEALED", theme.titleFont, 84, theme.brass, theme);
            Stretch(view.stampText.rectTransform, 12, 4);
            view.stampText.alignment = TextAlignmentOptions.Center;
            view.stampText.textWrappingMode = TextWrappingModes.NoWrap;
            var ring = Rect("Ring", sr);
            Stretch(ring, 0, 0);
            view.stampRing = UiKit.Fill(ring, theme.brass, theme.stampRing, Image.Type.Sliced);
            view.stampRing.fillCenter = false;
            sr.gameObject.SetActive(false);

            // ---- initiative plaque (bottom centre)
            var plaque = view.initiative = Rect("Initiative", root.transform);
            plaque.anchorMin = plaque.anchorMax = new Vector2(0.5f, 0f);
            plaque.pivot = new Vector2(0.5f, 0f);
            plaque.sizeDelta = new Vector2(820, 64);
            plaque.anchoredPosition = new Vector2(0, 150);
            Fill(plaque, theme.midnight);
            Outline(plaque.gameObject, theme.brass, 2f);
            view.initiativeText = MakeText(plaque, "", theme.labelFont, theme.labelSize, theme.cream, theme);
            Stretch(view.initiativeText.rectTransform, 14, 6);
            view.initiativeText.alignment = TextAlignmentOptions.Center;
            plaque.gameObject.SetActive(false);

            panelFrame.SetAsLastSibling();
            panel.gameObject.SetActive(false);
            return view;
        }

        // ------------------------------------------------------------------ builders

        internal static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        internal static void Stretch(RectTransform r, float x, float y)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(x, y); r.offsetMax = new Vector2(-x, -y);
        }

        internal static void Layout(RectTransform r, float height)
        {
            var le = r.gameObject.GetComponent<LayoutElement>() ?? r.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = le.minHeight = height;
            le.flexibleHeight = 0f;
        }

        internal static Image Fill(RectTransform r, Color c)
        {
            var img = r.gameObject.AddComponent<Image>();
            img.color = c;
            return img;
        }

        internal static void Outline(GameObject go, Color c, float width)
        {
            var o = go.AddComponent<Outline>();
            o.effectColor = c;
            o.effectDistance = new Vector2(width, -width);
        }

        private TextMeshProUGUI MakeText(Transform parent, string text, TMP_FontAsset font, float size, Color color) =>
            MakeText(parent, text, font, size, color, theme);

        internal static TextMeshProUGUI MakeText(Transform parent, string text, TMP_FontAsset font, float size, Color color, UITheme theme)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = theme.Font(font);
            t.fontSize = size;
            t.color = color;
            t.text = text;
            t.richText = true;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.raycastTarget = false;
            return t;
        }

        private Button MakeButton(Transform parent, string label, Color bg, Color fg, float size, float height, TextAlignmentOptions align) =>
            MakeButton(parent, label, bg, fg, size, height, align, theme);

        internal static Button MakeButton(Transform parent, string label, Color bg, Color fg, float size, float height, TextAlignmentOptions align, UITheme theme) =>
            UiKit.Plaque(parent, theme, label, bg, fg, size, height, align);

        private static TMP_InputField MakeInput(Transform parent, UITheme theme)
        {
            var r = Rect("Input", parent);
            Layout(r, 54);
            var bg = Fill(r, Color.white);
            Outline(r.gameObject, theme.mutedInk, 1f);
            var area = Rect("Text Area", r);
            Stretch(area, 12, 6);
            area.gameObject.AddComponent<RectMask2D>();
            var placeholder = MakeText(area, "Say something…", theme.bodyFont, theme.bodySize - 2, theme.mutedInk, theme);
            placeholder.fontStyle = FontStyles.Italic;
            placeholder.textWrappingMode = TextWrappingModes.NoWrap;
            Stretch(placeholder.rectTransform, 0, 0);
            placeholder.alignment = TextAlignmentOptions.MidlineLeft;
            var text = MakeText(area, "", theme.bodyFont, theme.bodySize - 2, theme.ink, theme);
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.richText = false;
            Stretch(text.rectTransform, 0, 0);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            var field = r.gameObject.AddComponent<TMP_InputField>();
            field.targetGraphic = bg;
            field.textViewport = area;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.characterLimit = MaxInput;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.richText = false;
            field.fontAsset = theme.Font(theme.bodyFont);
            field.pointSize = theme.bodySize - 2;
            return field;
        }
    }
}

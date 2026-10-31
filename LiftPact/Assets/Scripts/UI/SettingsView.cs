using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Core;

namespace LiftPact.UI
{
    /// <summary>Settings and accessibility. Every control writes straight to GameSettings and takes effect at once.</summary>
    public class SettingsView : ScreenView
    {
        public Slider sensitivity, master, music, sfx;
        public Button invertY, textSize, textSpeed, reduceMotion, subtitles, flashlight, resetHints, back;

        private bool wired;

        private void Awake() => Wire();

        public void Wire()
        {
            if (wired || back == null) return;
            wired = true;
            sensitivity.onValueChanged.AddListener(x => GameSettings.Sensitivity = x);
            master.onValueChanged.AddListener(x => GameSettings.MasterVolume = x);
            music.onValueChanged.AddListener(x => GameSettings.MusicVolume = x);
            sfx.onValueChanged.AddListener(x => GameSettings.SfxVolume = x);
            invertY.onClick.AddListener(() => { GameSettings.InvertY = !GameSettings.InvertY; Labels(); });
            textSize.onClick.AddListener(() => { GameSettings.TextSize = (TextSizeOption)(((int)GameSettings.TextSize + 1) % 3); Labels(); });
            textSpeed.onClick.AddListener(() => { GameSettings.TextSpeed = (TextSpeedOption)(((int)GameSettings.TextSpeed + 1) % 4); Labels(); });
            reduceMotion.onClick.AddListener(() => { GameSettings.ReduceMotion = !GameSettings.ReduceMotion; Labels(); });
            subtitles.onClick.AddListener(() => { GameSettings.Subtitles = !GameSettings.Subtitles; Labels(); });
            flashlight.onClick.AddListener(() => { GameSettings.FlashlightHold = !GameSettings.FlashlightHold; Labels(); });
            resetHints.onClick.AddListener(() => { GameSettings.ResetHints(); UiKit.SetLabel(resetHints, "Hints will show again"); });
        }

        public override void Open()
        {
            base.Open();
            sensitivity.SetValueWithoutNotify(GameSettings.Sensitivity);
            master.SetValueWithoutNotify(GameSettings.MasterVolume);
            music.SetValueWithoutNotify(GameSettings.MusicVolume);
            sfx.SetValueWithoutNotify(GameSettings.SfxVolume);
            UiKit.SetLabel(resetHints, "Show the hints again");
            Labels();
        }

        private void Labels()
        {
            UiKit.SetLabel(invertY, "Invert Y: " + OnOff(GameSettings.InvertY));
            UiKit.SetLabel(textSize, "Text size: " + GameSettings.TextSize);
            UiKit.SetLabel(textSpeed, "Text speed: " + GameSettings.TextSpeed);
            UiKit.SetLabel(reduceMotion, "Reduce motion: " + OnOff(GameSettings.ReduceMotion));
            UiKit.SetLabel(subtitles, "Subtitles: " + OnOff(GameSettings.Subtitles));
            UiKit.SetLabel(flashlight, "Flashlight: " + (GameSettings.FlashlightHold ? "hold F" : "toggle F"));
        }

        private static string OnOff(bool on) => on ? "on" : "off";

        public static SettingsView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("SettingsUI", 95);
            var v = go.AddComponent<SettingsView>();
            v.theme = t;
            v.root = Curtain(go.transform, t, 0.72f);
            var panel = UiKit.Panel(v.root, t, "SETTINGS", new Vector2(1000f, 860f));
            var body = UiKit.Body(panel);
            UiKit.Column(body, 12f);

            v.sensitivity = SliderRow(body, t, "Mouse sensitivity", 0.2f, 3f);
            v.master = SliderRow(body, t, "Master volume", 0f, 1f);
            v.music = SliderRow(body, t, "Music volume", 0f, 1f);
            v.sfx = SliderRow(body, t, "Sound effects volume", 0f, 1f);

            var grid = UiKit.Rect("Toggles", body);
            UiKit.Height(grid, 3f * 56f + 2f * 12f);
            var g = grid.gameObject.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(466f, 56f);
            g.spacing = new Vector2(12f, 12f);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = 2;
            v.invertY = Toggle(grid, t);
            v.textSize = Toggle(grid, t);
            v.textSpeed = Toggle(grid, t);
            v.reduceMotion = Toggle(grid, t);
            v.subtitles = Toggle(grid, t);
            v.flashlight = Toggle(grid, t);

            var note = UiKit.Text(body, "Verdicts always pair their colour with a word and an icon, so nothing here depends on telling red from green.", t.bodyFont, t.smallSize, t.mutedInk, t);
            note.fontStyle = FontStyles.Italic;

            v.resetHints = UiKit.Plaque(body, t, "Show the hints again", t.emerald, t.cream, t.labelSize, 50f);
            var spacer = UiKit.Rect("Spacer", body);
            spacer.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            v.back = UiKit.BrassPlaque(body, t, "Back");
            v.root.gameObject.SetActive(false);
            return v;
        }

        private static Button Toggle(Transform parent, UITheme t) => UiKit.Plaque(parent, t, "", t.oxblood, t.cream, t.labelSize, 56f);

        private static Slider SliderRow(Transform parent, UITheme t, string label, float min, float max)
        {
            var row = UiKit.Rect("Row", parent);
            UiKit.Height(row, 42f);
            UiKit.Row(row, 14f);
            var text = UiKit.Text(row, label, t.labelFont, t.labelSize, t.ink, t);
            text.gameObject.AddComponent<LayoutElement>().preferredWidth = 340f;
            return UiKit.Slider(row, t, min, max);
        }
    }
}

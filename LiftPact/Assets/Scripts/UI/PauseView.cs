using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LiftPact.UI
{
    /// <summary>The pause menu: the world stops here, unlike the notebook and the board.</summary>
    public class PauseView : ScreenView
    {
        public Button resume, settings, howTo, restart, newRound, copySeed, quit;
        public TextMeshProUGUI seedText;

        public static PauseView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("PauseUI", 80);
            var v = go.AddComponent<PauseView>();
            v.theme = t;
            v.root = Curtain(go.transform, t, 0.78f);
            var panel = UiKit.Panel(v.root, t, "PAUSED", new Vector2(640f, 760f));
            var body = UiKit.Body(panel);
            UiKit.Column(body, 12f);
            v.seedText = UiKit.Text(body, "Round seed", t.labelFont, t.labelSize, t.ink, t);
            v.seedText.alignment = TextAlignmentOptions.Center;
            v.resume = UiKit.BrassPlaque(body, t, "Resume", 60f);
            v.settings = Secondary(body, t, "Settings");
            v.howTo = Secondary(body, t, "How to play");
            v.restart = Secondary(body, t, "Restart same seed");
            v.newRound = Secondary(body, t, "New round");
            v.copySeed = Secondary(body, t, "Copy seed");
            v.quit = Secondary(body, t, "Quit to menu");
            v.root.gameObject.SetActive(false);
            return v;
        }

        private static Button Secondary(Transform parent, UITheme t, string label) => UiKit.Plaque(parent, t, label, t.oxblood, t.cream, t.labelSize, 54f);
    }
}

using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LiftPact.UI
{
    /// <summary>"How to play" on one screen: an icon and a sentence or two for each thing the player can do.</summary>
    public class HowToView : ScreenView
    {
        public Button back;

        public static HowToView Build(UITheme t)
        {
            var go = UiKit.NewCanvas("HowToUI", 95);
            var v = go.AddComponent<HowToView>();
            v.theme = t;
            v.root = Curtain(go.transform, t, 0.72f);
            var panel = UiKit.Panel(v.root, t, "HOW TO PLAY", new Vector2(1500f, 900f));
            var body = UiKit.Body(panel);
            UiKit.Column(body, 14f);

            var goal = UiKit.Text(body, "Restore the elevator before the floor seals. It has three seats, and the others vote on whether you get one.", t.bodyFont, t.bodySize + 2f, t.ink, t);
            goal.alignment = TextAlignmentOptions.Center;

            var grid = UiKit.Rect("Tiles", body);
            grid.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var g = grid.gameObject.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(710f, 140f);
            g.spacing = new Vector2(16f, 8f);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = 2;
            Tile(grid, t, t.iconMove, "MOVE", "WASD to walk, Shift to hurry, the mouse to look. F for your torch.");
            Tile(grid, t, t.iconKey, "USE THINGS", "E picks up items, opens doors and works repairs. Three repairs start the elevator.");
            Tile(grid, t, t.iconTalk, "TALK", "E on someone to talk. Type anything, or use the plaques. They remember what you say and do.");
            Tile(grid, t, t.iconPact, "MAKE PACTS", "Promise something and seal it. The hotel itself checks every pact, so keep it or be found out.");
            Tile(grid, t, t.iconLedger, "LEDGER (L)", "Your pacts, stamped KEPT, BROKEN or EXPIRED once you've learned the verdict.");
            Tile(grid, t, t.iconDossier, "DOSSIER (J)", "What you know about each stranger: what they want, and who told you what.");
            Tile(grid, t, t.iconBoard, "BOARD (B)", "What you saw and what you were told, on red string. Show proof to change minds.");
            Tile(grid, t, t.iconVote, "THE VOTE", "When the elevator runs, make your case. Everyone votes, and they explain why.");

            v.back = UiKit.BrassPlaque(body, t, "Back");
            v.root.gameObject.SetActive(false);
            return v;
        }

        private static void Tile(Transform parent, UITheme t, Sprite icon, string title, string text)
        {
            var r = UiKit.Rect("Tile", parent);
            UiKit.Row(r, 16f);
            UiKit.Icon(r, icon, 72f, t.oxblood);
            var words = UiKit.Rect("Words", r);
            words.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            UiKit.Column(words, 2f);
            UiKit.Text(words, title, t.labelFont, t.labelSize, t.oxblood, t);
            UiKit.Text(words, text, t.bodyFont, t.bodySize - 1f, t.ink, t);
        }
    }
}

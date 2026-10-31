using UnityEngine;

namespace LiftPact.DebugTools
{
    /// <summary>The hotel's palette and body font for the IMGUI research panels (04 §5). They stay IMGUI: they are tools, Research mode only.</summary>
    public static class DebugSkin
    {
        public static readonly Color Cream = new Color(0.93f, 0.89f, 0.8f);
        public static readonly Color Muted = new Color(0.72f, 0.68f, 0.58f);
        public static readonly Color Brass = new Color(0.86f, 0.7f, 0.25f);

        /// <summary>Set by ResearchTools from the UITheme.</summary>
        public static Font Font { get; set; }

        public static GUIStyle Box()
        {
            var bg = new Texture2D(1, 1);
            bg.SetPixel(0, 0, new Color(0.07f, 0.08f, 0.11f, 0.94f));
            bg.Apply();
            return new GUIStyle(GUI.skin.box) { normal = { background = bg } };
        }

        public static GUIStyle Label(int size) => new GUIStyle(GUI.skin.label) { font = Font, fontSize = size, richText = true, wordWrap = true, normal = { textColor = Cream } };
        public static GUIStyle Small(GUIStyle label, int size) => new GUIStyle(label) { fontSize = size, normal = { textColor = Muted } };
        public static GUIStyle Header(GUIStyle label, int size) => new GUIStyle(label) { fontSize = size, fontStyle = FontStyle.Bold, normal = { textColor = Brass } };
        public static GUIStyle Button(int size) => new GUIStyle(GUI.skin.button) { font = Font, fontSize = size };
    }
}

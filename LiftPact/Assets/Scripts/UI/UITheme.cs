using TMPro;
using UnityEngine;

namespace LiftPact.UI
{
    /// <summary>
    /// The one place for fonts, colours, spacing and UI sounds ("Grand Hotel Noir, 1970s", MasterPrompts/04 §1, §4).
    /// Every themed screen reads it. Display fonts only for titles ≥ 32 px; body text ≥ 18 px on a solid panel,
    /// contrast ≥ 4.5 : 1; never colour alone (pair it with a word). Built by LiftPact ▸ UI ▸ Build Dialogue UI.
    /// </summary>
    [CreateAssetMenu(menuName = "LiftPact/UI Theme", fileName = "UITheme")]
    public class UITheme : ScriptableObject
    {
        [Header("Fonts (null = TextMesh Pro default)")]
        public TMP_FontAsset titleFont;     // Limelight
        public TMP_FontAsset subtitleFont;  // Poiret One
        public TMP_FontAsset labelFont;     // Marcellus SC
        public TMP_FontAsset bodyFont;      // Josefin Sans (static Regular) when available

        [Header("Palette")]
        public Color brass = Hex("#C9A227");
        public Color cream = Hex("#EDE3CC");
        public Color oxblood = Hex("#6B1E24");
        public Color emerald = Hex("#1F5C4A");
        public Color midnight = Hex("#12141C");
        public Color emergencyRed = Hex("#FF4A3D");
        public Color safeGreen = Hex("#7CFF9A");
        public Color ink = Hex("#1B1A17");          // body text on cream (contrast ≈ 13 : 1)
        public Color mutedInk = Hex("#4A4436");     // secondary text on cream (≈ 7 : 1)

        [Header("Type sizes (reference resolution 1920×1080)")]
        public float titleSize = 40f;
        public float subtitleSize = 32f;
        public float labelSize = 22f;
        public float bodySize = 22f;
        public float smallSize = 18f;

        [Header("Spacing")]
        public float safeMargin = 16f;
        public float padding = 14f;
        public float spacing = 8f;
        public float panelWidth = 600f;

        [Header("Sounds")]
        public AudioClip click;
        public AudioClip open;
        public AudioClip close;
        public AudioClip confirm;
        public AudioClip refuse;
        public AudioClip stamp;
        public AudioClip attention;
        [Range(0, 1)] public float volume = 0.6f;

        [Header("Accessibility")]
        [Tooltip("Disables stamp punch / screen motion.")]
        public bool reduceMotion;

        public static UITheme CreateRuntimeDefault()
        {
            var t = CreateInstance<UITheme>();
            t.name = "UITheme (runtime default)";
            return t;
        }

        public static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;

        public TMP_FontAsset Font(TMP_FontAsset preferred) => preferred != null ? preferred : TMP_Settings.defaultFontAsset;
    }
}

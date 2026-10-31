using TMPro;
using UnityEngine;

namespace LiftPact.UI
{
    /// <summary>
    /// The one place for fonts, colours, spacing, sprites and UI sounds ("Grand Hotel Noir, 1970s", MasterPrompts/04 §1, §4).
    /// Every themed screen reads it. Display fonts only for titles ≥ 32 px; body text ≥ 18 px on a solid panel,
    /// contrast ≥ 4.5 : 1; never colour alone (pair it with a word or an icon). Built by LiftPact ▸ UI ▸ Build UI.
    /// </summary>
    [CreateAssetMenu(menuName = "LiftPact/UI Theme", fileName = "UITheme")]
    public class UITheme : ScriptableObject
    {
        [Header("Fonts (null = TextMesh Pro default)")]
        public TMP_FontAsset titleFont;     // Limelight
        public TMP_FontAsset subtitleFont;  // Poiret One
        public TMP_FontAsset labelFont;     // Marcellus SC
        public TMP_FontAsset bodyFont;      // LiftPact Body: the static Regular of Josefin Sans
        public Font debugFont;              // the same body font for the IMGUI research panels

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
        public Color penInk = Hex("#1D2A55");       // the ledger's handwriting
        public Color amberInk = Hex("#6E4300");     // EXPIRED on cream
        public Color leather = Hex("#3A2016");
        public Color cork = Hex("#9C7448");
        public Color redString = Hex("#B3202A");

        [Header("Type sizes (reference resolution 1920×1080)")]
        public float titleSize = 40f;
        public float subtitleSize = 32f;
        public float labelSize = 22f;
        public float bodySize = 22f;
        public float smallSize = 20f;

        [Header("Spacing")]
        public float safeMargin = 16f;
        public float padding = 14f;
        public float spacing = 8f;
        public float panelWidth = 600f;

        [Header("Sprites (Assets/UI/Sprites, one atlas)")]
        public Sprite brassFrame;
        public Sprite plaque;
        public Sprite paper;
        public Sprite leatherGrain;
        public Sprite corkGrain;
        public Sprite ruled;
        public Sprite polaroid;
        public Sprite dialFace;
        public Sprite needle;
        public Sprite stampRing;
        public Sprite pin;
        public Sprite crosshair;
        public Sprite iconCheck, iconCross, iconHourglass, iconActive, iconWaiting, iconEvidence, iconKey, iconTalk, iconPact,
                      iconLedger, iconDossier, iconBoard, iconTorch, iconMove, iconMouse, iconVote, iconDoor;

        [Header("Kit prefabs")]
        public GameObject plaquePrefab;
        public GameObject panelPrefab;

        [Header("Sounds")]
        public AudioClip hover;
        public AudioClip click;
        public AudioClip open;
        public AudioClip close;
        public AudioClip confirm;
        public AudioClip refuse;
        public AudioClip stamp;
        public AudioClip attention;
        [Range(0, 1)] public float volume = 0.6f;

        [Header("Text")]
        [Tooltip("Assets/ThirdParty/LICENSES.md: the Credits screen reads its table.")]
        public TextAsset licences;

        public static UITheme CreateRuntimeDefault()
        {
            var t = CreateInstance<UITheme>();
            t.name = "UITheme (runtime default)";
            return t;
        }

        public static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;

        public TMP_FontAsset Font(TMP_FontAsset preferred) => preferred != null ? preferred : TMP_Settings.defaultFontAsset;

        /// <summary>WCAG contrast ratio of two opaque colours (1 = none, 21 = black on white).</summary>
        public static float Contrast(Color a, Color b)
        {
            float la = Luminance(a), lb = Luminance(b);
            return (Mathf.Max(la, lb) + 0.05f) / (Mathf.Min(la, lb) + 0.05f);
        }

        private static float Luminance(Color c) => 0.2126f * Channel(c.r) + 0.7152f * Channel(c.g) + 0.0722f * Channel(c.b);
        private static float Channel(float v) => v <= 0.03928f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
    }
}

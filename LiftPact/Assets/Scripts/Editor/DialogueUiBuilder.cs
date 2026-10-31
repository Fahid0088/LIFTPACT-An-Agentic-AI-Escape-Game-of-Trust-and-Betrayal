using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using LiftPact.Networking;
using LiftPact.UI;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// LiftPact ▸ UI ▸ Build UI: creates (or refreshes) the UITheme asset with the art-deco fonts, the drawn sprites and the
    /// CC0 UI sounds from Assets/ThirdParty, the TextMesh Pro font assets, the BackendConfig asset, the kit and screen prefabs
    /// (UiPrefabBuilder) and the themed dialogue prefab (Assets/Prefabs/UI/DialogueUI.prefab, built by DialogueView.Build).
    /// The hotel scene builder calls it.
    /// </summary>
    public static class DialogueUiBuilder
    {
        private const string ThemePath = "Assets/Data/UITheme.asset";
        private const string BackendPath = "Assets/Data/BackendConfig.asset";
        private const string PrefabPath = "Assets/Prefabs/UI/DialogueUI.prefab";
        private const string FontDir = "Assets/ThirdParty/Fonts";
        private const string FontAssetDir = "Assets/UI/Fonts";
        private const string AudioDir = "Assets/ThirdParty/Audio/UI";

        [MenuItem("LiftPact/UI/Build UI")]
        public static void BuildFromMenu()
        {
            var (theme, prefab, backend) = EnsureAssets();
            EditorUtility.DisplayDialog("LIFTPACT", $"Built {AssetDatabase.GetAssetPath(theme)},\n{AssetDatabase.GetAssetPath(prefab)} and\n{AssetDatabase.GetAssetPath(backend)}.", "OK");
        }

        public static (UITheme theme, DialogueView prefab, BackendConfig backend) EnsureAssets()
        {
            Directory.CreateDirectory("Assets/Data");
            Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
            Directory.CreateDirectory(FontAssetDir);

            var theme = AssetDatabase.LoadAssetAtPath<UITheme>(ThemePath);
            if (theme == null)
            {
                theme = ScriptableObject.CreateInstance<UITheme>();
                AssetDatabase.CreateAsset(theme, ThemePath);
            }
            theme.titleFont = FontAsset("Limelight-Regular") ?? theme.titleFont;
            theme.subtitleFont = FontAsset("PoiretOne-Regular") ?? theme.subtitleFont;
            theme.labelFont = FontAsset("MarcellusSC-Regular") ?? theme.labelFont;
            // The static Regular of Josefin Sans: the variable font's default is Thin, and the OFL's Reserved Font Name means
            // the instance carries its own name.
            theme.bodyFont = FontAsset("LiftPactBody-Regular") ?? theme.bodyFont;
            theme.debugFont = AssetDatabase.LoadAssetAtPath<Font>($"{FontDir}/LiftPactBody-Regular.ttf");
            theme.licences = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/ThirdParty/LICENSES.md");
            theme.hover = Clip("click_002") ?? theme.hover;
            theme.click = Clip("click_002") ?? theme.click;
            theme.open = Clip("maximize_006") ?? theme.open;
            theme.close = Clip("close_001") ?? theme.close;
            theme.confirm = Clip("confirmation_002") ?? theme.confirm;
            theme.refuse = Clip("error_004") ?? theme.refuse;
            theme.stamp = Clip("impactPlate_heavy_000") ?? theme.stamp;
            theme.attention = Clip("bong_001") ?? theme.attention;
            theme.smallSize = 20f; // the Text size option's S keeps it at the 18 px minimum
            UiArt.Build(theme);
            UiPrefabBuilder.BuildKit(theme);
            EditorUtility.SetDirty(theme);

            var backend = AssetDatabase.LoadAssetAtPath<BackendConfig>(BackendPath);
            if (backend == null)
            {
                backend = ScriptableObject.CreateInstance<BackendConfig>();
                AssetDatabase.CreateAsset(backend, BackendPath);
            }

            var view = DialogueView.Build(theme);
            var prefab = PrefabUtility.SaveAsPrefabAsset(view.gameObject, PrefabPath).GetComponent<DialogueView>();
            Object.DestroyImmediate(view.gameObject);
            UiPrefabBuilder.BuildScreens(theme);
            AssetDatabase.SaveAssets();
            return (theme, prefab, backend);
        }

        /// <summary>A dynamic TMP SDF font asset for Assets/ThirdParty/Fonts/&lt;name&gt;.ttf (created once), or null.</summary>
        private static TMP_FontAsset FontAsset(string name)
        {
            string assetPath = $"{FontAssetDir}/{name} SDF.asset";
            var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
            if (existing != null) return existing;
            var font = AssetDatabase.LoadAssetAtPath<Font>($"{FontDir}/{name}.ttf");
            if (font == null) return null;

            var fa = TMP_FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            if (fa == null) return null;
            fa.name = name + " SDF";
            AssetDatabase.CreateAsset(fa, assetPath);
            fa.atlasTextures[0].name = name + " Atlas";
            AssetDatabase.AddObjectToAsset(fa.atlasTextures[0], fa);
            fa.material.name = name + " Material";
            AssetDatabase.AddObjectToAsset(fa.material, fa);
            fa.TryAddCharacters(" !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~·…‹›–—’“”", out _);
            EditorUtility.SetDirty(fa);
            return fa;
        }

        private static AudioClip Clip(string name) => AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/{name}.ogg");
    }
}

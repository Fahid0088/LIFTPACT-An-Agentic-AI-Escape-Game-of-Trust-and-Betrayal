using System.IO;
using UnityEditor;
using UnityEngine;
using LiftPact.UI;

namespace LiftPact.EditorTools
{
    /// <summary>Saves the kit (plaque, panel) and every screen as prefabs under Assets/Prefabs/UI, and lists them in Assets/Data/UiLibrary.asset.</summary>
    public static class UiPrefabBuilder
    {
        private const string Dir = "Assets/Prefabs/UI";
        private const string LibraryPath = "Assets/Data/UiLibrary.asset";

        public static UiLibrary Library => AssetDatabase.LoadAssetAtPath<UiLibrary>(LibraryPath);

        /// <summary>Plaque and panel first: every screen built after this is made of them.</summary>
        public static void BuildKit(UITheme t)
        {
            Directory.CreateDirectory(Dir + "/Kit");
            t.plaquePrefab = null;
            t.panelPrefab = null;
            var holder = new GameObject("KitHolder", typeof(RectTransform));
            var plaque = UiKit.BuildPlaquePrefab(holder.transform, t);
            plaque.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
            t.plaquePrefab = PrefabUtility.SaveAsPrefabAsset(plaque.gameObject, Dir + "/Kit/Plaque.prefab");
            t.panelPrefab = PrefabUtility.SaveAsPrefabAsset(UiKit.BuildPanelPrefab(holder.transform, t).gameObject, Dir + "/Kit/Panel.prefab");
            Object.DestroyImmediate(holder);
        }

        public static void BuildScreens(UITheme t)
        {
            var lib = Library;
            if (lib == null)
            {
                lib = ScriptableObject.CreateInstance<UiLibrary>();
                AssetDatabase.CreateAsset(lib, LibraryPath);
            }
            lib.hud = Save(HudView.Build(t), "HudUI");
            lib.ledger = Save(LedgerView.Build(t), "LedgerUI");
            lib.dossier = Save(DossierView.Build(t), "DossierUI");
            lib.board = Save(BoardView.Build(t), "BoardUI");
            lib.pause = Save(PauseView.Build(t), "PauseUI");
            lib.settings = Save(SettingsView.Build(t), "SettingsUI");
            lib.howTo = Save(HowToView.Build(t), "HowToUI");
            lib.credits = Save(CreditsView.Build(t), "CreditsUI");
            lib.menu = Save(MenuView.Build(t), "MenuUI");
            lib.intro = Save(IntroView.Build(t), "IntroUI");
            lib.shareCard = Save(ShareCardView.Build(t), "ShareCard");
            EditorUtility.SetDirty(lib);
            AssetDatabase.SaveAssets();
        }

        private static T Save<T>(T view, string name) where T : Component
        {
            var prefab = PrefabUtility.SaveAsPrefabAsset(view.gameObject, $"{Dir}/{name}.prefab");
            Object.DestroyImmediate(view.gameObject);
            return prefab.GetComponent<T>();
        }
    }
}

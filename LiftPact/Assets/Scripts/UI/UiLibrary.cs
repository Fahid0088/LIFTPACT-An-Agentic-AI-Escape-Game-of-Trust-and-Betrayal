using UnityEngine;

namespace LiftPact.UI
{
    /// <summary>The screen prefabs, built by LiftPact ▸ UI ▸ Build UI (Assets/Prefabs/UI). Without the asset, screens build themselves.</summary>
    public class UiLibrary : ScriptableObject
    {
        public HudView hud;
        public LedgerView ledger;
        public DossierView dossier;
        public BoardView board;
        public PauseView pause;
        public SettingsView settings;
        public HowToView howTo;
        public CreditsView credits;
        public MenuView menu;
        public IntroView intro;
        public ShareCardView shareCard;
    }
}

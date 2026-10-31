using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Agents;
using LiftPact.Interaction;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// The physical cork board in the lobby: E opens the B screen, and its surface shows the same notes and string. The contents
    /// are rendered to a texture on a lit material, so the board sits in the hotel's light instead of glowing in the blackout.
    /// Stays blank in experiments, where GameUi never starts.
    /// </summary>
    public class EvidenceBoardProp : MonoBehaviour, IInteractable
    {
        private const int TexW = 1408, TexH = 704;

        [SerializeField] private Renderer surface;

        private RenderTexture texture;
        private GameObject canvasRoot;
        private RectTransform area;
        private UITheme theme;

        public Texture Texture => texture;
        public Renderer Surface => surface;
        public BoardCounts Counts { get; private set; }

        public void Configure(Renderer boardSurface) => surface = boardSurface;

        public string GetPrompt(string characterId) =>
            characterId == CharacterIdentity.PlayerId && GameUi.Instance != null ? "Read the evidence board" : null;

        public string Interact(string characterId)
        {
            GameUi.Instance?.OpenBoard();
            return null;
        }

        public void Init(UITheme uiTheme)
        {
            theme = uiTheme;
            texture = new RenderTexture(TexW, TexH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "EvidenceBoard" };
            canvasRoot = UiKit.NewCanvas("BoardMirror", 0);
            canvasRoot.AddComponent<CaptureSize>().width = (int)BoardContent.Width;
            canvasRoot.GetComponent<GraphicRaycaster>().enabled = false;
            var cork = UiKit.Rect("Cork", canvasRoot.transform);
            UiKit.Stretch(cork);
            UiKit.Cork(cork, theme);
            area = UiKit.Rect("Area", canvasRoot.transform);
            area.anchorMin = area.anchorMax = new Vector2(0.5f, 0.5f);
            area.sizeDelta = new Vector2(BoardContent.Width, BoardContent.Height);
            canvasRoot.SetActive(false);
            if (surface != null)
            {
                var mat = surface.material;
                mat.SetTexture("_BaseMap", texture);
                mat.SetColor("_BaseColor", Color.white);
            }
        }

        /// <summary>Redraws the board (when the player has learned something new).</summary>
        public void Redraw(IList<AgentController> npcs, PlayerKnowledge knowledge, PortraitStudio studio, WorldState world)
        {
            if (canvasRoot == null) return;
            canvasRoot.SetActive(true);
            for (int i = area.childCount - 1; i >= 0; i--) DestroyImmediate(area.GetChild(i).gameObject);
            Counts = BoardContent.Populate(area, theme, npcs, knowledge, studio, world, false);
            UiCapture.Render(canvasRoot, texture, theme.cork);
            canvasRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (texture != null) texture.Release();
            if (canvasRoot != null) Destroy(canvasRoot);
        }
    }
}

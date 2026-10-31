using UnityEngine;

namespace LiftPact.UI
{
    /// <summary>A screen that opens and closes over the game. Pure view: GameUi or FrontEnd decides when, and wires the buttons.</summary>
    public abstract class ScreenView : MonoBehaviour
    {
        public UITheme theme;
        public RectTransform root;

        public bool IsOpen => root != null && root.gameObject.activeSelf;

        public virtual void Open()
        {
            root.gameObject.SetActive(true);
            UiAudio.Play(theme.open, theme.volume);
        }

        public virtual void Close()
        {
            root.gameObject.SetActive(false);
            UiAudio.Play(theme.close, theme.volume);
        }

        protected void Rescale() => GetComponent<TextScaler>()?.Refresh();

        /// <summary>The dimmed backdrop every screen starts from. It also stops clicks reaching what is behind it.</summary>
        protected static RectTransform Curtain(Transform parent, UITheme t, float alpha)
        {
            var r = UiKit.Rect("Root", parent);
            UiKit.Stretch(r);
            UiKit.Fill(r, new Color(t.midnight.r, t.midnight.g, t.midnight.b, alpha)).raycastTarget = true;
            return r;
        }

        protected static void Clear(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
        }
    }
}

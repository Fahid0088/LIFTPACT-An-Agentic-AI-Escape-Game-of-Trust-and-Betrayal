using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LiftPact.UI
{
    /// <summary>A plaque's hover and click sounds. The hover glow comes from the Button's colour tint.</summary>
    public class UiButtonFeel : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        public UITheme theme;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (theme != null && IsLive()) UiAudio.Play(theme.hover, theme.volume * 0.5f);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (theme != null && IsLive()) UiAudio.Play(theme.click, theme.volume);
        }

        private bool IsLive()
        {
            var b = GetComponent<Button>();
            return b == null || b.interactable;
        }
    }
}

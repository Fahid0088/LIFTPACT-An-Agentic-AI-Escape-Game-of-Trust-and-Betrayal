using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using LiftPact.Core;

namespace LiftPact.UI
{
    /// <summary>
    /// Applies the Text size setting to every label under a canvas, remembering each one's designed size. Text on plaques stays
    /// as designed: plaques have a fixed height, and their words are short. New rows: call Refresh after adding them.
    /// </summary>
    public class TextScaler : MonoBehaviour
    {
        private readonly Dictionary<TextMeshProUGUI, float> designed = new Dictionary<TextMeshProUGUI, float>();

        private void OnEnable()
        {
            GameSettings.Changed += Refresh;
            Refresh();
        }

        private void OnDisable() => GameSettings.Changed -= Refresh;

        public void Refresh()
        {
            float scale = GameSettings.TextScale;
            foreach (var t in GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t.GetComponentInParent<Button>(true) != null) continue;
                if (!designed.TryGetValue(t, out float size)) designed[t] = size = t.fontSize;
                float wanted = size * scale;
                if (!Mathf.Approximately(t.fontSize, wanted)) t.fontSize = wanted;
            }
        }

        /// <summary>A label whose designed size just changed (it was set from code).</summary>
        public void Forget(TextMeshProUGUI t) => designed.Remove(t);
    }
}

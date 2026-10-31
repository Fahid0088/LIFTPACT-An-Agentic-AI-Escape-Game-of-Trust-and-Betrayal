using UnityEngine;
using LiftPact.Core;
using LiftPact.UI;

namespace LiftPact.DebugTools
{
    /// <summary>
    /// Keeps the IMGUI research panels (F1 world, F2 inspector, F3 tell, P template pacts) switched off outright unless Research
    /// mode is on, so normal play runs no IMGUI at all.
    /// </summary>
    [DefaultExecutionOrder(-30)]
    public class ResearchTools : MonoBehaviour
    {
        [SerializeField] private UITheme theme;

        private MonoBehaviour[] panels = new MonoBehaviour[0];
        private bool applied;

        public void Configure(UITheme uiTheme) => theme = uiTheme;

        private void Awake()
        {
            if (theme != null) DebugSkin.Font = theme.debugFont;
            panels = new MonoBehaviour[] { GetComponent<WorldDebugPanel>(), GetComponent<AgentInspector>(), GetComponent<TellDebugMenu>(), GetComponent<PactMenu>() };
            Apply(ResearchMode.Enabled);
            if (!Application.isBatchMode) gameObject.AddComponent<LiftPact.Experiments.DemoDirector>();
        }

        private void Update()
        {
            if (ResearchMode.Enabled != applied) Apply(ResearchMode.Enabled);
        }

        private void Apply(bool on)
        {
            applied = on;
            foreach (var p in panels) if (p != null) p.enabled = on;
        }
    }
}

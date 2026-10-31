using UnityEngine;
using UnityEngine.Rendering;
using LiftPact.Core;

namespace LiftPact.World
{
    /// <summary>
    /// Guarantees readable ambient (fill) light at runtime. Scenes without baked lighting data don't get their
    /// flat ambient colour in Unity 6, which left every surface facing away from a lamp pitch black. This sets the
    /// ambient probe directly: a dim, cold emergency level during the blackout and a warm level once power is back.
    /// </summary>
    public class SceneLightingSetup : MonoBehaviour
    {
        [SerializeField] private string powerTaskId = "restore_power";
        [SerializeField] private Color blackoutAmbient = new Color(0.47f, 0.39f, 0.45f);
        [SerializeField] private Color poweredAmbient = new Color(0.60f, 0.53f, 0.46f);
        [SerializeField] private Color blackoutFog = new Color(0.06f, 0.04f, 0.06f);
        [SerializeField] private Color poweredFog = new Color(0.10f, 0.08f, 0.07f);
        [SerializeField] private float fogDensity = 0.012f;
        [SerializeField] private float blendSeconds = 2.5f;

        private float powered;   // 0 = blackout, 1 = powered (smoothly blended)
        private float target;

        private void Start()
        {
            var round = RoundManager.Instance;
            target = powered = round.World.HasFlag(powerTaskId) ? 1f : 0f;
            round.Events.OnEvent += HandleEvent;
            Apply();
        }

        private void OnDestroy()
        {
            if (RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= HandleEvent;
        }

        private void HandleEvent(WorldEvent e)
        {
            if (e.type == WorldEventType.RepairCompleted && e.targetId == powerTaskId) target = 1f;
        }

        private void Update()
        {
            if (Mathf.Approximately(powered, target)) return;
            powered = Mathf.MoveTowards(powered, target, Time.deltaTime / Mathf.Max(0.01f, blendSeconds));
            Apply();
        }

        private void Apply()
        {
            Color ambient = Color.Lerp(blackoutAmbient, poweredAmbient, powered);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambient;
            var probe = new SphericalHarmonicsL2();
            probe.AddAmbientLight(ambient.linear);
            RenderSettings.ambientProbe = probe;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = fogDensity;
            RenderSettings.fogColor = Color.Lerp(blackoutFog, poweredFog, powered);
        }
    }
}

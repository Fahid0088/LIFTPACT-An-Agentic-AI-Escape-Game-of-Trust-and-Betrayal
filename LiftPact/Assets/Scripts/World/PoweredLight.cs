using UnityEngine;
using LiftPact.Core;

namespace LiftPact.World
{
    /// <summary>Dim red emergency light until the power repair is completed, then warm hotel light.</summary>
    [RequireComponent(typeof(Light))]
    public class PoweredLight : MonoBehaviour
    {
        [SerializeField] private string powerTaskId = "restore_power";
        [SerializeField] private Color unpoweredColor = new Color(1f, 0.32f, 0.24f);
        [SerializeField] private float unpoweredIntensity = 2.5f;
        [SerializeField] private Color poweredColor = new Color(1f, 0.8f, 0.58f);
        [SerializeField] private float poweredIntensity = 7f;

        private Light lightSource;

        public void Configure(string taskId, float intensityWhenPowered, float intensityWhenUnpowered)
        {
            powerTaskId = taskId;
            poweredIntensity = intensityWhenPowered;
            unpoweredIntensity = intensityWhenUnpowered;
        }

#if UNITY_EDITOR
        /// <summary>Lets the lighting bake see this lamp in either power state.</summary>
        public void PreviewState(bool powered)
        {
            var l = GetComponent<Light>();
            l.color = powered ? poweredColor : unpoweredColor;
            l.intensity = powered ? poweredIntensity : unpoweredIntensity;
        }
#endif

        private void Awake()
        {
            lightSource = GetComponent<Light>();
            Apply(false);
        }

        private void Start()
        {
            RoundManager.Instance.Events.OnEvent += HandleEvent;
            Apply(RoundManager.Instance.World.HasFlag(powerTaskId));
        }

        private void OnDestroy()
        {
            if (RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= HandleEvent;
        }

        private void HandleEvent(WorldEvent e)
        {
            if (e.type == WorldEventType.RepairCompleted && e.targetId == powerTaskId) Apply(true);
        }

        private void Apply(bool powered)
        {
            lightSource.color = powered ? poweredColor : unpoweredColor;
            lightSource.intensity = powered ? poweredIntensity : unpoweredIntensity;
        }
    }
}

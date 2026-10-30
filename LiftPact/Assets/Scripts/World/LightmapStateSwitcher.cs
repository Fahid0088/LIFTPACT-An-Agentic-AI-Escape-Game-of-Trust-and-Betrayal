using UnityEngine;
using LiftPact.Core;

namespace LiftPact.World
{
    /// <summary>
    /// A single bake can't be right for both a red blackout and a warm hotel, so both are baked and this swaps them when the
    /// power comes back, then re-renders the room reflection probes. Visual only; off in experiments.
    /// </summary>
    public class LightmapStateSwitcher : MonoBehaviour
    {
        [SerializeField] private LightingStates states;
        [SerializeField] private string powerTaskId = "restore_power";

        private ReflectionProbe[] probes;
        private bool subscribed;

        public void Configure(LightingStates bakedStates) => states = bakedStates;

        private void Start()
        {
            var round = RoundManager.Instance;
            if (Experiment.IsActive || round == null) { enabled = false; return; }
            probes = FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None);
            round.Events.OnEvent += HandleEvent;
            subscribed = true;
            Apply(round.World.HasFlag(powerTaskId));
        }

        private void OnDestroy()
        {
            if (subscribed && RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= HandleEvent;
        }

        private void HandleEvent(WorldEvent e)
        {
            if (e.type == WorldEventType.RepairCompleted && e.targetId == powerTaskId) Apply(true);
        }

        private void Apply(bool powered)
        {
            if (states != null)
            {
                var maps = powered ? states.poweredLightmaps : states.blackoutLightmaps;
                if (maps.Length > 0 && maps.Length == LightmapSettings.lightmaps.Length)
                {
                    var data = new LightmapData[maps.Length];
                    for (int i = 0; i < maps.Length; i++) data[i] = new LightmapData { lightmapColor = maps[i] };
                    LightmapSettings.lightmaps = data;
                }
                var flat = powered ? states.poweredProbes : states.blackoutProbes;
                var baked = LightmapSettings.lightProbes;
                if (baked != null && flat.Length == baked.count * 27 && flat.Length > 0) baked.bakedProbes = LightingStates.Unflatten(flat);
            }
            foreach (var p in probes) p.RenderProbe();
        }
    }
}

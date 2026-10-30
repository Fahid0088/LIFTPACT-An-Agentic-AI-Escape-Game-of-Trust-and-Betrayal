using TMPro;
using UnityEngine;
using LiftPact.Core;

namespace LiftPact.World
{
    /// <summary>
    /// The "LIFT" neon above the elevator: stutters dim and red in the blackout, steadies when power returns and burns
    /// bright once the elevator runs. Purely visual: it says nothing the HUD doesn't already say.
    /// </summary>
    [RequireComponent(typeof(TextMeshPro))]
    public class NeonSign : MonoBehaviour
    {
        [SerializeField] private string powerTaskId = "restore_power";
        [SerializeField] private Color blackout = new Color(0.8f, 0.14f, 0.08f);
        [SerializeField] private Color powered = new Color(2.2f, 1.1f, 0.5f);
        [SerializeField] private Color running = new Color(3.2f, 2.3f, 1.2f);

        private TextMeshPro text;
        private float seed;

        private void Awake()
        {
            text = GetComponent<TextMeshPro>();
            seed = Random.value * 10f;
        }

        private void Update()
        {
            var round = RoundManager.Instance;
            if (round == null) return;
            bool on = round.World.HasFlag(powerTaskId);
            bool lift = round.World.HasFlag(WorldFlags.ElevatorOperational);
            float t = Time.time + seed;
            // A stutter: mostly on, with short dropouts (slower and rarer once power is back).
            float noise = Mathf.PerlinNoise(t * (on ? 0.7f : 3.1f), 0.3f);
            float level = lift ? 1f : noise < (on ? 0.12f : 0.42f) ? 0.12f : 1f;
            text.color = (lift ? running : on ? powered : blackout) * level;
        }
    }
}

using UnityEngine;

namespace LiftPact.World
{
    /// <summary>Purely visual flicker for atmosphere. Not game logic, so it does not use the round seed.</summary>
    [RequireComponent(typeof(Light))]
    public class FlickerLight : MonoBehaviour
    {
        [SerializeField] private float baseIntensity = 14f;
        [SerializeField] private float speed = 7f;
        [SerializeField] private float dropChancePerSecond = 0.35f;
        [SerializeField] private float dropLevel = 0.45f; // a dip, not a blackout: the room stays readable

        private Light lightSource;
        private float dropUntil;
        private float seed;

        private void Awake()
        {
            lightSource = GetComponent<Light>();
            seed = Random.value * 100f;
        }

        private void Update()
        {
            if (Time.time > dropUntil && Random.value < dropChancePerSecond * Time.deltaTime)
                dropUntil = Time.time + Random.Range(0.05f, 0.25f);

            float noise = Mathf.PerlinNoise(seed, Time.time * speed);
            lightSource.intensity = Time.time < dropUntil ? baseIntensity * dropLevel : baseIntensity * (0.75f + 0.35f * noise);
        }
    }
}

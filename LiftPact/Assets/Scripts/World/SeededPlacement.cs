using UnityEngine;

namespace LiftPact.World
{
    /// <summary>
    /// Moves this object to one of several candidate points, chosen with the ROUND SEED.
    /// RoundManager applies all placements in a fixed order (sorted by placementKey) so the same seed
    /// always produces the same layout — that is what makes rounds replayable for debugging.
    /// </summary>
    public class SeededPlacement : MonoBehaviour
    {
        [SerializeField] private string placementKey = "item";
        [SerializeField] private Transform[] candidatePoints;

        public string PlacementKey => placementKey;

        public void Configure(string key, Transform[] points)
        {
            placementKey = key;
            candidatePoints = points;
        }

        public void Apply(System.Random rng)
        {
            if (candidatePoints == null || candidatePoints.Length == 0) return;
            var point = candidatePoints[rng.Next(candidatePoints.Length)];
            if (point == null) return;
            transform.SetPositionAndRotation(point.position, point.rotation);
        }
    }
}

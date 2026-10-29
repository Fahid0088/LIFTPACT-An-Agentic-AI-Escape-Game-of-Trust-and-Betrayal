using System.Collections.Generic;
using UnityEngine;

namespace LiftPact.World
{
    /// <summary>
    /// A spot NPCs walk to (sofa, workbench, terminal...). Its forward vector is the direction an NPC faces
    /// while standing there. Placed by the scene builder.
    /// </summary>
    public class PointOfInterest : MonoBehaviour
    {
        private static readonly List<PointOfInterest> all = new List<PointOfInterest>();
        public static IReadOnlyList<PointOfInterest> All => all;

        [SerializeField] private string poiId = "poi";
        [SerializeField] private string roomId = "Lobby";
        [SerializeField, Min(0)] private float weight = 1f;

        public string PoiId => poiId;
        public string RoomId => roomId;
        public float Weight => weight;

        public void Configure(string id, string room, float poiWeight)
        {
            poiId = id; roomId = room; weight = poiWeight;
        }

        private void OnEnable() => all.Add(this);
        private void OnDisable() => all.Remove(this);

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.75f, 0.2f, 0.9f);
            Gizmos.DrawWireSphere(transform.position + Vector3.up * 0.05f, 0.3f);
            Gizmos.DrawLine(transform.position + Vector3.up * 0.05f, transform.position + Vector3.up * 0.05f + transform.forward * 0.6f);
        }
    }
}

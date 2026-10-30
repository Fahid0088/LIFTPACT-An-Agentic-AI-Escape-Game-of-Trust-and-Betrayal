using System.Collections.Generic;
using UnityEngine;

namespace LiftPact.World
{
    /// <summary>
    /// An axis-aligned box that defines a named room. Rooms decide who witnesses an event:
    /// everyone in the same room as the event sees it. Uses plain bounds checks instead of
    /// trigger colliders so it works identically for the player and for NavMesh-driven NPCs.
    /// </summary>
    public class RoomZone : MonoBehaviour
    {
        private static readonly List<RoomZone> all = new List<RoomZone>();
        public static IReadOnlyList<RoomZone> All => all;

        [SerializeField] private string roomId = "Lobby";
        [SerializeField] private string displayName = "Elevator Lobby";
        [SerializeField] private Vector3 size = new Vector3(10, 3, 10);

        public string RoomId => roomId;
        public string DisplayName => displayName;
        public Vector3 Size => size;

        public void Configure(string id, string name, Vector3 boxSize)
        {
            roomId = id;
            displayName = name;
            size = boxSize;
        }

        public bool Contains(Vector3 worldPoint)
        {
            return new Bounds(transform.position, size).Contains(worldPoint);
        }

        public static RoomZone FindAt(Vector3 worldPoint)
        {
            foreach (var zone in all)
                if (zone.Contains(worldPoint)) return zone;
            return null;
        }

        public static string DisplayNameOf(string roomId)
        {
            foreach (var zone in all)
                if (zone.roomId == roomId) return zone.displayName;
            return roomId;
        }

        private void OnEnable() => all.Add(this);
        private void OnDisable() => all.Remove(this);

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.15f);
            Gizmos.DrawCube(transform.position, size);
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.8f);
            Gizmos.DrawWireCube(transform.position, size);
        }
    }
}

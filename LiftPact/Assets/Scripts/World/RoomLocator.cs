using UnityEngine;
using LiftPact.Core;

namespace LiftPact.World
{
    /// <summary>Keeps WorldState informed about which room this character is standing in.</summary>
    [RequireComponent(typeof(CharacterIdentity))]
    public class RoomLocator : MonoBehaviour
    {
        [SerializeField] private float checkInterval = 0.2f;

        private CharacterIdentity identity;
        private float nextCheck;

        public string CurrentRoomId { get; private set; }

        private void Awake()
        {
            identity = GetComponent<CharacterIdentity>();
        }

        private void Update()
        {
            if (Time.time < nextCheck) return;
            nextCheck = Time.time + checkInterval;

            var zone = RoomZone.FindAt(transform.position + Vector3.up * 0.5f);
            if (zone == null) return; // keep last known room while standing in a doorway gap

            CurrentRoomId = zone.RoomId;
            RoundManager.Instance.World.SetCharacterRoom(identity.CharacterId, zone.RoomId);
        }
    }
}

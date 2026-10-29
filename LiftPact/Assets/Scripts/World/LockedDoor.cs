using UnityEngine;
using UnityEngine.AI;
using LiftPact.Core;
using LiftPact.Interaction;
using LiftPact.Items;

namespace LiftPact.World
{
    /// <summary>
    /// A sliding door. Whether it is locked is WorldState truth; this component asks WorldState to unlock
    /// (which validates that the character holds the required item) and animates the panel.
    /// The visuals follow the DoorUnlocked event, so the door opens no matter who unlocked it (player or NPC).
    /// While locked, an optional carving NavMeshObstacle keeps NPC paths out of the room.
    /// </summary>
    public class LockedDoor : MonoBehaviour, IOperable
    {
        [SerializeField] private string doorId = "door";
        [SerializeField] private string displayName = "Door";
        [SerializeField] private string leadsToRoomId;
        [SerializeField] private bool startsLocked = true;
        [SerializeField] private ItemDefinition requiredItem;

        [Header("Visuals")]
        [SerializeField] private Transform panel;
        [SerializeField] private Vector3 openOffset = new Vector3(0f, 0f, 1.9f);
        [SerializeField] private Renderer lockIndicator;
        [SerializeField] private Material lockedMaterial;
        [SerializeField] private Material unlockedMaterial;
        [SerializeField] private float slideSpeed = 3f;
        [SerializeField] private NavMeshObstacle navBlocker;

        private Vector3 closedPosition;
        private bool isOpen;

        public void Configure(string id, string name, string roomId, bool locked, ItemDefinition item,
                              Transform doorPanel, Vector3 offset, Renderer indicator, Material lockedMat, Material unlockedMat,
                              NavMeshObstacle blocker = null)
        {
            doorId = id; displayName = name; leadsToRoomId = roomId; startsLocked = locked; requiredItem = item;
            panel = doorPanel; openOffset = offset; lockIndicator = indicator;
            lockedMaterial = lockedMat; unlockedMaterial = unlockedMat; navBlocker = blocker;
        }

        public string DoorId => doorId;
        public string LeadsToRoomId => leadsToRoomId;

        // IOperable (agents unlock doors through the OperateInteractable tool)
        public string OperableId => doorId;
        public string RequiredItemId => requiredItem != null ? requiredItem.itemId : null;
        public bool IsDone => !RoundManager.Instance.World.IsDoorLocked(doorId);
        public string[] Prerequisites => System.Array.Empty<string>();

        public bool CanOperate(string characterId, out string reason)
        {
            var world = RoundManager.Instance.World;
            if (!world.IsDoorLocked(doorId)) { reason = $"{displayName} is already open."; return false; }
            if (requiredItem != null && !world.HasItem(characterId, requiredItem.itemId)) { reason = $"{displayName} is locked. Requires {requiredItem.displayName}."; return false; }
            reason = null;
            return true;
        }

        /// <summary>Walkable spot on the outside of the door (where the lock indicator is).</summary>
        private Vector3 ApproachPoint()
        {
            var basis = lockIndicator != null ? lockIndicator.transform.position : transform.position;
            var outward = lockIndicator != null ? (lockIndicator.transform.position - transform.position) : Vector3.zero;
            outward.y = 0f;
            var p = basis + new Vector3(Mathf.Sign(outward.x) * 0.6f, 0f, -1.2f);
            return new Vector3(p.x, 0f, p.z);
        }

        private void Start()
        {
            if (panel == null) panel = transform;
            closedPosition = panel.localPosition;
            var round = RoundManager.Instance;
            round.World.RegisterDoor(doorId, displayName, startsLocked, leadsToRoomId);
            var approach = ApproachPoint();
            var zone = RoomZone.FindAt(approach + Vector3.up * 0.5f);
            round.Registry.Register(doorId, WorldObjectRegistry.Door, ApproachPoint, zone != null ? zone.RoomId : null, this, leadsToRoomId);
            round.Events.OnEvent += HandleEvent;
            ApplyLockState(round.World.IsDoorLocked(doorId));
        }

        private void OnDestroy()
        {
            if (RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= HandleEvent;
        }

        private void HandleEvent(WorldEvent e)
        {
            if (e.type == WorldEventType.DoorUnlocked && e.targetId == doorId) ApplyLockState(false);
        }

        private void ApplyLockState(bool locked)
        {
            isOpen = !locked;
            if (navBlocker != null) navBlocker.enabled = locked;
            RefreshIndicator();
        }

        private void Update()
        {
            Vector3 goal = isOpen ? closedPosition + openOffset : closedPosition;
            panel.localPosition = Vector3.MoveTowards(panel.localPosition, goal, slideSpeed * Time.deltaTime);
        }

        public string GetPrompt(string characterId)
        {
            var world = RoundManager.Instance.World;
            if (world.IsDoorLocked(doorId))
            {
                bool hasKey = requiredItem != null && world.HasItem(characterId, requiredItem.itemId);
                return hasKey ? $"Unlock {displayName} with {requiredItem.displayName}"
                              : $"{displayName} (locked)";
            }
            return null; // unlocked doors stay open, so there is nothing to interact with
        }

        public string Interact(string characterId)
        {
            var world = RoundManager.Instance.World;
            if (world.IsDoorLocked(doorId))
            {
                if (!world.TryUnlockDoor(characterId, doorId, requiredItem != null ? requiredItem.itemId : null, out string reason))
                    return reason;
                return $"{displayName} unlocked."; // HandleEvent opens the panel
            }
            return null;
        }

        private void RefreshIndicator()
        {
            if (lockIndicator == null) return;
            bool locked = RoundManager.Instance.World.IsDoorLocked(doorId);
            var mat = locked ? lockedMaterial : unlockedMaterial;
            if (mat != null) lockIndicator.sharedMaterial = mat;
        }
    }
}

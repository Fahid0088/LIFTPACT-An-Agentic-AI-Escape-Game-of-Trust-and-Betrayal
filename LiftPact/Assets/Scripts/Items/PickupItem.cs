using UnityEngine;
using LiftPact.Core;
using LiftPact.Interaction;
using LiftPact.World;

namespace LiftPact.Items
{
    /// <summary>
    /// The visible object for an item lying in the world. The *truth* about the item lives in WorldState;
    /// this component only asks WorldState to transfer it and hides itself when the truth says it was taken.
    /// </summary>
    public class PickupItem : MonoBehaviour, IInteractable
    {
        [SerializeField] private ItemDefinition item;

        public ItemDefinition Item => item;

        public void Configure(ItemDefinition definition) => item = definition;

        private void Start()
        {
            var zone = RoomZone.FindAt(transform.position);
            var round = RoundManager.Instance;
            round.World.RegisterItem(item.itemId, item.displayName, item.isEvidence, zone != null ? zone.RoomId : null);
            round.Registry.Register(item.itemId, WorldObjectRegistry.Item, () => transform.position);
            round.Events.OnEvent += HandleEvent;
        }

        private void OnDestroy()
        {
            if (RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= HandleEvent;
        }

        private void HandleEvent(WorldEvent e)
        {
            if (e.itemId != item.itemId) return;
            if (e.type == WorldEventType.ItemPickedUp) gameObject.SetActive(false);
            else if (e.type == WorldEventType.ItemDropped)
            {
                // The truth says it lies in a room again: put the visual at the dropper's feet.
                var dropper = RoundManager.Instance.Registry.Get(WorldObjectRegistry.Character, e.actorId);
                if (dropper != null)
                {
                    var p = dropper.position();
                    transform.position = new Vector3(p.x, 0.02f, p.z) + Quaternion.Euler(0, 40, 0) * Vector3.forward * 0.4f;
                    transform.rotation = Quaternion.identity;
                }
                gameObject.SetActive(true);
            }
        }

        public string GetPrompt(string characterId) => $"Pick up {item.displayName}";

        public string Interact(string characterId)
        {
            var world = RoundManager.Instance.World;
            if (world.TryPickUpItem(characterId, item.itemId, out string reason))
                return string.IsNullOrEmpty(item.description) ? $"Picked up {item.displayName}."
                                                              : $"{item.displayName}: {item.description}";
            return reason;
        }
    }
}

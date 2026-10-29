using UnityEngine;
using LiftPact.Core;
using LiftPact.Interaction;
using LiftPact.Items;
using LiftPact.World;

namespace LiftPact.Tasks
{
    /// <summary>
    /// One elevator repair objective (generator, fuse box, authorization terminal...).
    /// Completion is decided only by the engine: prerequisites done + required item installed.
    /// The indicator light follows the WorldState truth, no matter who completed the task.
    /// </summary>
    public class RepairStation : MonoBehaviour, IOperable
    {
        [SerializeField] private string taskId = "task";
        [SerializeField] private string displayName = "Repair";
        [SerializeField] private string actionVerb = "Repair";
        [Tooltip("Order shown in the objective list.")]
        [SerializeField] private int order;
        [SerializeField] private ItemDefinition requiredItem;
        [SerializeField] private string[] prerequisiteTaskIds = new string[0];
        [SerializeField] private string prerequisiteHint = "Something else must be fixed first.";
        [TextArea] [SerializeField] private string completionMessage;

        [Header("Visuals")]
        [SerializeField] private Renderer indicator;
        [SerializeField] private Material pendingMaterial;
        [SerializeField] private Material doneMaterial;
        [SerializeField] private Light statusLight;

        public string TaskId => taskId;
        public string DisplayName => displayName;
        public int Order => order;
        public ItemDefinition RequiredItem => requiredItem;

        public void Configure(string id, string name, string verb, int sortOrder, ItemDefinition item,
                              string[] prerequisites, string hint, string completion,
                              Renderer indicatorRenderer, Material pending, Material done, Light light)
        {
            taskId = id; displayName = name; actionVerb = verb; order = sortOrder; requiredItem = item;
            prerequisiteTaskIds = prerequisites; prerequisiteHint = hint; completionMessage = completion;
            indicator = indicatorRenderer; pendingMaterial = pending; doneMaterial = done; statusLight = light;
        }

        public bool IsComplete => RoundManager.Instance != null && RoundManager.Instance.World.HasFlag(taskId);

        // IOperable (agents use repair stations through the OperateInteractable tool)
        public string OperableId => taskId;
        public string RequiredItemId => requiredItem != null ? requiredItem.itemId : null;
        public bool IsDone => IsComplete;
        public string[] Prerequisites => prerequisiteTaskIds ?? new string[0];

        public bool CanOperate(string characterId, out string reason)
        {
            var world = RoundManager.Instance.World;
            if (IsComplete) { reason = $"{displayName} is already done."; return false; }
            if (!PrerequisitesMet(world)) { reason = prerequisiteHint; return false; }
            if (requiredItem != null && !world.HasItem(characterId, requiredItem.itemId)) { reason = $"Requires {requiredItem.displayName}."; return false; }
            reason = null;
            return true;
        }

        private void Start()
        {
            var zone = RoomZone.FindAt(transform.position);
            RoundManager.Instance.Registry.Register(taskId, WorldObjectRegistry.Station, () => transform.position, zone != null ? zone.RoomId : null, this);
            RoundManager.Instance.Events.OnEvent += HandleEvent;
            RefreshVisuals();
        }

        private void OnDestroy()
        {
            if (RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= HandleEvent;
        }

        private void HandleEvent(WorldEvent e)
        {
            if (e.type == WorldEventType.RepairCompleted && e.targetId == taskId) RefreshVisuals();
        }

        private bool PrerequisitesMet(WorldState world)
        {
            foreach (var id in prerequisiteTaskIds)
                if (!world.HasFlag(id)) return false;
            return true;
        }

        public string GetPrompt(string characterId)
        {
            var world = RoundManager.Instance.World;
            if (IsComplete) return $"{displayName} (done)";
            if (!PrerequisitesMet(world)) return $"{displayName} (not ready)";
            if (requiredItem != null && !world.HasItem(characterId, requiredItem.itemId))
                return $"{displayName} (needs {requiredItem.displayName})";
            return $"{actionVerb}";
        }

        public string Interact(string characterId)
        {
            var world = RoundManager.Instance.World;
            if (IsComplete) return $"{displayName} is already done.";
            if (!PrerequisitesMet(world)) return prerequisiteHint;

            string roomId = world.GetCharacterRoom(characterId);
            if (requiredItem != null &&
                !world.TryInstallItem(characterId, requiredItem.itemId, taskId, roomId, out string reason))
                return $"Requires {requiredItem.displayName}.";

            world.CompleteRepair(characterId, taskId, displayName, roomId);
            return string.IsNullOrEmpty(completionMessage) ? $"{displayName} complete." : completionMessage;
        }

        private void RefreshVisuals()
        {
            bool done = IsComplete;
            if (indicator != null)
            {
                var mat = done ? doneMaterial : pendingMaterial;
                if (mat != null) indicator.sharedMaterial = mat;
            }
            if (statusLight != null)
                statusLight.color = done ? new Color(0.35f, 1f, 0.5f) : new Color(1f, 0.25f, 0.2f);
        }
    }
}

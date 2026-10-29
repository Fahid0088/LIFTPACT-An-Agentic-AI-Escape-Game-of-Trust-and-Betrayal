using UnityEngine;

namespace LiftPact.Items
{
    /// <summary>Data for one item type. Create via Assets > Create > LiftPact > Item.</summary>
    [CreateAssetMenu(menuName = "LiftPact/Item", fileName = "Item")]
    public class ItemDefinition : ScriptableObject
    {
        public string itemId = "item_id";
        public string displayName = "Item";
        [TextArea] public string description;
        [Tooltip("Evidence items raise EvidenceDiscovered events and will feed agent beliefs.")]
        public bool isEvidence;
    }
}

namespace LiftPact.Interaction
{
    /// <summary>
    /// An interactable that agents can operate through the OperateInteractable tool (repair stations, doors).
    /// CanOperate is the engine-side precondition check the action validator uses before anything happens.
    /// </summary>
    public interface IOperable : IInteractable
    {
        string OperableId { get; }
        /// <summary>Item the operator must hold (null if none).</summary>
        string RequiredItemId { get; }
        /// <summary>True once the repair is complete / the door is unlocked.</summary>
        bool IsDone { get; }
        bool CanOperate(string characterId, out string reason);
        /// <summary>Repair task ids that must be complete first (empty for doors).</summary>
        string[] Prerequisites { get; }
    }
}

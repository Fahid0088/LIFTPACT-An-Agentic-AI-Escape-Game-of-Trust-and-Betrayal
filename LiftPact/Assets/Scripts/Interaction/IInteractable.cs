namespace LiftPact.Interaction
{
    /// <summary>
    /// Anything a character can use. Takes a character id instead of assuming the player, so the same
    /// objects can later be operated by AI agents through the OperateInteractable tool — with the same rules.
    /// </summary>
    public interface IInteractable
    {
        /// <summary>Short prompt shown when looking at the object, e.g. "Pick up Fuse". Null = not interactable.</summary>
        string GetPrompt(string characterId);

        /// <summary>Performs the interaction and returns a short feedback message for the UI.</summary>
        string Interact(string characterId);
    }
}

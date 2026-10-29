using UnityEngine;
using LiftPact.Interaction;
using LiftPact.UI;

namespace LiftPact.Agents
{
    /// <summary>Makes an NPC usable with E: opens the give / ask menu (dialogue replaces this in Phase 7).</summary>
    [RequireComponent(typeof(AgentController))]
    public class NpcInteractable : MonoBehaviour, IInteractable
    {
        private AgentController agent;
        private NpcActionMenu menu;

        private void Awake() => agent = GetComponent<AgentController>();

        public string GetPrompt(string characterId) =>
            characterId == World.CharacterIdentity.PlayerId ? $"Trade with {agent.Profile.displayName} (give / ask)" : null;

        public string Interact(string characterId)
        {
            if (menu == null) menu = FindAnyObjectByType<NpcActionMenu>();
            if (menu == null) return "No menu in the scene.";
            menu.Open(agent);
            return null;
        }
    }
}

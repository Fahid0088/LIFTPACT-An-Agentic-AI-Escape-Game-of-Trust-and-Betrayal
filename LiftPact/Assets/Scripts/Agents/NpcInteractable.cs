using UnityEngine;
using LiftPact.Interaction;
using LiftPact.UI;

namespace LiftPact.Agents
{
    /// <summary>Makes an NPC usable with E: opens the dialogue (talk, deals, pacts, evidence; Phase 7).</summary>
    [RequireComponent(typeof(AgentController))]
    public class NpcInteractable : MonoBehaviour, IInteractable
    {
        private AgentController agent;

        private void Awake() => agent = GetComponent<AgentController>();

        public string GetPrompt(string characterId) =>
            characterId == World.CharacterIdentity.PlayerId && !DialogueController.IsOpen ? $"Talk to {agent.Profile.displayName}" : null;

        public string Interact(string characterId)
        {
            var dialogue = DialogueController.Instance;
            if (dialogue == null) return "No dialogue in the scene.";
            return dialogue.Open(agent) ? null : $"{agent.Profile.displayName} is busy.";
        }
    }
}

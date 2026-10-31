using TMPro;
using UnityEngine;
using LiftPact.Core;
using LiftPact.UI;
using LiftPact.World;

namespace LiftPact.Agents
{
    /// <summary>What the player can read from someone's manner. Words, never numbers (04 §3).</summary>
    public static class PerceivedMood
    {
        public static string Of(AgentMind mind, string characterId)
        {
            float e = mind.Relationships.Trust(characterId).Expectation;
            float s = mind.Relationships.Suspicion(characterId);
            return s >= 50f ? "suspicious" : e < 0.3f ? "hostile" : e < 0.45f ? "wary" : e < 0.6f ? "neutral" : "warm";
        }

        /// <summary>A colour plus the word, so it never relies on colour alone.</summary>
        public static Color ColorOf(string mood) => mood switch
        {
            "warm" => new Color(1f, 0.85f, 0.4f),
            "wary" => new Color(1f, 0.65f, 0.3f),
            "hostile" => new Color(1f, 0.35f, 0.3f),
            "suspicious" => new Color(0.85f, 0.55f, 1f),
            _ => new Color(0.85f, 0.85f, 0.85f),
        };
    }

    /// <summary>
    /// The small mood label over an NPC, close up only, from its perceived state. "!" means it wants something from you.
    /// It stands aside while the NPC is speaking. Display only; off in experiments.
    /// </summary>
    public class NpcEmote : MonoBehaviour
    {
        private const float ShowWithin = 6f;

        [SerializeField] private Transform slot;
        [SerializeField] private TextMeshPro bubble;

        private TextMeshPro text;
        private AgentController agent;
        private Transform player;
        private float nextUpdate;

        public void Configure(Transform emoteSlot, TextMeshPro speechBubble)
        {
            slot = emoteSlot;
            bubble = speechBubble;
        }

        private void Start()
        {
            if (slot == null || Experiment.IsActive) { enabled = false; return; }
            agent = GetComponent<AgentController>();
            slot.gameObject.AddComponent<FaceCamera>();
            text = slot.gameObject.AddComponent<TextMeshPro>();
            text.fontSize = 1.1f;
            text.alignment = TextAlignmentOptions.Center;
            text.rectTransform.sizeDelta = new Vector2(2f, 0.4f);
            text.text = "";
            foreach (var id in FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None))
                if (id.CharacterId == CharacterIdentity.PlayerId) player = id.transform;
        }

        private void Update()
        {
            if (Time.unscaledTime < nextUpdate || player == null || agent.Mind == null) return;
            nextUpdate = Time.unscaledTime + 0.25f;
            bool show = Vector3.Distance(player.position, transform.position) <= ShowWithin && !(bubble != null && bubble.gameObject.activeSelf) && !DialogueController.IsOpen && !GameFlow.InFrontEnd;
            if (!show) { text.text = ""; return; }
            string mood = PerceivedMood.Of(agent.Mind, CharacterIdentity.PlayerId);
            bool wants = DialogueController.Instance != null && DialogueController.Instance.PendingInitiative?.npcId == agent.AgentId;
            text.text = wants ? "! " + mood : mood;
            text.color = PerceivedMood.ColorOf(mood);
        }
    }
}

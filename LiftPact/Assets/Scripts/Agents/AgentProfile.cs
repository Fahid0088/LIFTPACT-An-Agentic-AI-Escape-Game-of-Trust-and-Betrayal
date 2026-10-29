using System;
using UnityEngine;

namespace LiftPact.Agents
{
    public enum AgentArchetype { Mechanic, Analyst, Charmer, Protector, Opportunist }

    [Serializable]
    public class RelationshipBias
    {
        public string characterId;
        [Range(-100, 100)] public int trustBias;
    }

    [Serializable]
    public class RoomPreference
    {
        public string roomId;
        [Min(0)] public float weight = 1f;
    }

    /// <summary>
    /// Everything that makes one NPC who they are. Personality lives HERE, not in AgentController code,
    /// so characters can be rebalanced or renamed without touching scripts.
    /// Numeric parameters follow MasterPrompts/03_GAME_THEORY_DESIGN.md §3.
    /// </summary>
    [CreateAssetMenu(menuName = "LiftPact/Agent Profile", fileName = "AgentProfile")]
    public class AgentProfile : ScriptableObject
    {
        [Header("Identity")]
        public string agentId = "npc_id";
        public string displayName = "Name";
        [TextArea(2, 4)] public string shortBio;
        public AgentArchetype archetype;
        public string[] personalityTraits = new string[0];
        [Tooltip("How this character talks. Sent to the LLM in later phases.")]
        [TextArea(2, 4)] public string conversationStyle;
        public Color signatureColor = Color.white;

        [Header("Personality parameters (0..1 unless noted)")]
        [Range(0, 1)] public float riskTolerance = 0.5f;
        [Range(0, 1)] public float loyalty = 0.5f;
        [Range(0, 1)] public float truthfulness = 0.8f;
        [Tooltip("Quantal-response rationality λ: high = picks the best option, low = more erratic.")]
        [Range(0, 10)] public float rationalityLambda = 2f;
        [Tooltip("Support threshold θ for the final vote (utility units).")]
        [Range(-1, 1)] public float voteThreshold = 0.1f;

        [Header("Social setup")]
        public bool saboteurEligible;
        [Tooltip("Protector archetype: the character this NPC protects above all.")]
        public string bondedCharacterId;
        public RelationshipBias[] initialRelationships = new RelationshipBias[0];

        [Header("Goals")]
        [Tooltip("One of these is chosen per round with the round seed.")]
        public ObjectiveDefinition[] privateObjectivePool = new ObjectiveDefinition[0];

        [Header("Routine (deterministic movement, no LLM)")]
        public RoomPreference[] roomPreferences = new RoomPreference[0];
        [Tooltip("Seconds spent at a point of interest before choosing a new one (min, max).")]
        public Vector2 dwellSeconds = new Vector2(4f, 10f);

        [Header("Offline barks (used when the LLM is unavailable)")]
        [TextArea(1, 2)] public string[] barks = new string[0];

        public float GetRoomWeight(string roomId)
        {
            foreach (var p in roomPreferences)
                if (p.roomId == roomId) return p.weight;
            return 0.25f; // rooms without a preference are still occasionally visited
        }

        public int GetInitialBias(string characterId)
        {
            foreach (var r in initialRelationships)
                if (r.characterId == characterId) return r.trustBias;
            return 0;
        }
    }
}

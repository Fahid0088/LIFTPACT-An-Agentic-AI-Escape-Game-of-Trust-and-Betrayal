using System;
using System.Collections.Generic;
using UnityEngine;
using LiftPact.World;

namespace LiftPact.Agents.Memory
{
    /// <summary>
    /// All memory tuning in one asset (Assets/Data/MemoryConfig.asset). Retrieval score:
    ///   score = wRelevance·relevance + wImportance·importance + wRecency·0.5^(Δt/halfLife)
    ///         + wRelationship·rel(actor/target) + wPromise·[promise-related]
    /// (Generative Agents, Park et al. 2023, extended with relationship and promise terms.)
    /// </summary>
    [CreateAssetMenu(menuName = "LiftPact/Memory Config", fileName = "MemoryConfig")]
    public class MemoryConfig : ScriptableObject
    {
        [Serializable]
        public class EventImportance
        {
            public WorldEventType type;
            [Range(0, 1)] public float importance;
        }

        [Header("Importance per event type (missing types use the built-in defaults)")]
        public EventImportance[] importanceOverrides = new EventImportance[0];
        [Range(0, 1)] public float involvementBonus = 0.2f;   // event involves me or my bonded character
        [Range(0, 1)] public float objectiveBonus = 0.2f;     // event touches my private objective

        [Header("Retrieval weights")]
        public float wRelevance = 1.0f;
        public float wImportance = 0.6f;
        public float wRecency = 0.5f;
        public float wRelationship = 0.4f;
        public float wPromise = 0.5f;
        [Tooltip("Seconds after which recency counts half.")]
        public float recencyHalfLife = 180f;
        [Min(1)] public int topK = 6;
        [Tooltip("If the best relevance is below this, the agent should abstain ('I don't know').")]
        [Range(0, 1)] public float abstainRelevance = 0.15f;
        [Range(0, 1)] public float supersededPenalty = 0.3f;

        [Header("Stores")]
        [Min(1)] public int shortTermCapacity = 20;
        [Tooltip("Importance at or above this is promoted to long-term memory.")]
        [Range(0, 1)] public float longTermThreshold = 0.5f;

        [Header("Linking (A-Mem)")]
        public float linkWindowSeconds = 120f;
        [Min(1)] public int linkMinSharedTags = 2;
        [Range(0, 1)] public float linkImportanceThreshold = 0.5f;

        [Header("Perception policy")]
        [Tooltip("RoomEntered is remembered only for these rooms (where key items are) or for my bonded character.")]
        public string[] watchedRooms = { "Generator", "Security", "Storage" };

        private static readonly Dictionary<WorldEventType, float> Defaults = new Dictionary<WorldEventType, float>
        {
            { WorldEventType.RoundStarted, 0f },
            { WorldEventType.RoomEntered, 0.05f },
            { WorldEventType.ItemPickedUp, 0.35f },
            { WorldEventType.ItemGiven, 0.6f },
            { WorldEventType.ItemDropped, 0.4f },
            { WorldEventType.ItemInstalled, 0.55f },
            { WorldEventType.EvidenceDiscovered, 0.7f },
            { WorldEventType.EvidenceShared, 0.7f },
            { WorldEventType.DoorUnlocked, 0.45f },
            { WorldEventType.DoorUnlockFailed, 0.15f },
            { WorldEventType.RepairCompleted, 0.6f },
            { WorldEventType.ElevatorOperational, 0.9f },
            { WorldEventType.PromiseCreated, 0.75f },
            { WorldEventType.PromiseFulfilled, 0.8f },
            { WorldEventType.PromiseBroken, 0.95f },
            { WorldEventType.LieDetected, 0.9f },
            { WorldEventType.NPCAccused, 0.8f },
            { WorldEventType.VoteCast, 0.8f },
            { WorldEventType.ActionRejected, 0.1f },
            { WorldEventType.ClaimShared, 0.35f },
            { WorldEventType.PromiseImpossible, 0.5f },
            { WorldEventType.PromiseExpired, 0.85f },
            { WorldEventType.PromiseCancelled, 0.4f },
        };

        public float GetImportance(WorldEventType type)
        {
            foreach (var o in importanceOverrides)
                if (o.type == type) return o.importance;
            return Defaults.TryGetValue(type, out var v) ? v : 0.3f;
        }

        /// <summary>Used when no asset is assigned (and by EditMode tests).</summary>
        public static MemoryConfig CreateRuntimeDefault()
        {
            var c = CreateInstance<MemoryConfig>();
            c.name = "MemoryConfig (runtime default)";
            return c;
        }
    }
}

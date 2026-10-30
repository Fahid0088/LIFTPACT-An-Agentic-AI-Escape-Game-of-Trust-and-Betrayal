using UnityEngine;
using LiftPact.Agents;

namespace LiftPact.Core
{
    /// <summary>Round-level rules that are tuned between playtests without touching code.</summary>
    [CreateAssetMenu(menuName = "LiftPact/Round Config", fileName = "RoundConfig")]
    public class RoundConfig : ScriptableObject
    {
        [Tooltip("Secretly assign one eligible NPC as saboteur. Turn off for debugging sessions.")]
        public bool enableSaboteur = true;

        [Tooltip("Objective given to the saboteur instead of their normal private objective.")]
        public ObjectiveDefinition saboteurObjective;

        [Tooltip("Random +/- range added to every initial relationship bias (trust points).")]
        [Range(0, 30)] public int relationshipJitter = 10;

        [Tooltip("The floor seals after this many seconds; the countdown appears from 3:00.")]
        public float roundSeconds = 720f;

        [Tooltip("Write the JSONL research log to disk.")]
        public bool writeLogsToDisk = true;
    }
}

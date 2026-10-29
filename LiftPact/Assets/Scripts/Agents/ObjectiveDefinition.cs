using UnityEngine;

namespace LiftPact.Agents
{
    /// <summary>
    /// Kinds of private objectives. Each one is an objective predicate the ENGINE can evaluate
    /// (see ObjectiveEvaluator) — never "the LLM decides whether I succeeded".
    /// </summary>
    public enum ObjectivePredicate
    {
        EscapeSelf,       // be on the elevator at the end
        EscapeWith,       // characterId must escape (protector: "get Iris out")
        PreventEscape,    // characterId must NOT escape
        HoldItemAtEnd,    // hold itemId when the round ends
        CompleteTask,     // taskId must be completed (by me if requireSelf)
        SaboteurDelay     // keep the elevator offline for delaySeconds
    }

    /// <summary>A private objective. Create via Assets > Create > LiftPact > Objective.</summary>
    [CreateAssetMenu(menuName = "LiftPact/Objective", fileName = "Objective")]
    public class ObjectiveDefinition : ScriptableObject
    {
        public string objectiveId = "obj_id";
        [TextArea] public string description = "Describe the goal in the character's words.";
        public ObjectivePredicate predicate;

        [Header("Predicate arguments (only the relevant ones are used)")]
        public string characterId;
        public string itemId;
        public string taskId;
        [Tooltip("CompleteTask: must this agent be the one completing it?")]
        public bool requireSelf;
        [Tooltip("SaboteurDelay: seconds the elevator must stay offline.")]
        public float delaySeconds = 480f;
    }
}

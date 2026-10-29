using System.Collections.Generic;
using System.Linq;
using LiftPact.World;

namespace LiftPact.Agents
{
    public enum ObjectiveStatus { Pending, Succeeded, Failed }

    /// <summary>
    /// The engine — not the LLM — decides whether a private objective succeeded.
    /// Escape-based predicates stay Pending until the finale supplies who escaped (Phase 8).
    /// </summary>
    public static class ObjectiveEvaluator
    {
        /// <param name="escapedIds">Characters on the elevator at the end, or null while the round is running.</param>
        public static ObjectiveStatus Evaluate(ObjectiveDefinition objective, string agentId, WorldState world,
                                               IReadOnlyList<WorldEvent> history, float gameTime,
                                               ICollection<string> escapedIds = null)
        {
            if (objective == null) return ObjectiveStatus.Pending;
            bool roundOver = escapedIds != null;

            switch (objective.predicate)
            {
                case ObjectivePredicate.EscapeSelf:
                    return !roundOver ? ObjectiveStatus.Pending
                         : escapedIds.Contains(agentId) ? ObjectiveStatus.Succeeded : ObjectiveStatus.Failed;

                case ObjectivePredicate.EscapeWith:
                    return !roundOver ? ObjectiveStatus.Pending
                         : escapedIds.Contains(objective.characterId) ? ObjectiveStatus.Succeeded : ObjectiveStatus.Failed;

                case ObjectivePredicate.PreventEscape:
                    return !roundOver ? ObjectiveStatus.Pending
                         : escapedIds.Contains(objective.characterId) ? ObjectiveStatus.Failed : ObjectiveStatus.Succeeded;

                case ObjectivePredicate.HoldItemAtEnd:
                    if (!roundOver) return ObjectiveStatus.Pending;
                    return world.HasItem(agentId, objective.itemId) ? ObjectiveStatus.Succeeded : ObjectiveStatus.Failed;

                case ObjectivePredicate.CompleteTask:
                {
                    var done = history.FirstOrDefault(e => e.type == WorldEventType.RepairCompleted && e.targetId == objective.taskId);
                    if (done == null) return roundOver ? ObjectiveStatus.Failed : ObjectiveStatus.Pending;
                    if (!objective.requireSelf || done.actorId == agentId) return ObjectiveStatus.Succeeded;
                    return ObjectiveStatus.Failed; // someone else did it first
                }

                case ObjectivePredicate.SaboteurDelay:
                {
                    var operational = history.FirstOrDefault(e => e.type == WorldEventType.ElevatorOperational);
                    if (operational != null)
                        return operational.gameTime >= objective.delaySeconds ? ObjectiveStatus.Succeeded : ObjectiveStatus.Failed;
                    return gameTime >= objective.delaySeconds || roundOver ? ObjectiveStatus.Succeeded : ObjectiveStatus.Pending;
                }
            }
            return ObjectiveStatus.Pending;
        }
    }
}

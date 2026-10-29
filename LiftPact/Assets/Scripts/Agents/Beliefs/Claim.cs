using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.World;

namespace LiftPact.Agents.Beliefs
{
    /// <summary>What a claim asserts about its subject. Every predicate is positive ("X did Y").</summary>
    public enum ClaimPredicate
    {
        Stole,      // subject took objectId (item)
        Holds,      // subject currently holds objectId (item)
        IsSaboteur, // subject is working against the group
        Lied,       // subject lied
        Did,        // subject completed objectId (repair task)
        WasIn,      // subject was in objectId (room)
        Broke,      // subject broke promise objectId
        Promised    // subject made promise objectId
    }

    /// <summary>
    /// A structured piece of information passed between characters: (subject, predicate, object) + provenance.
    /// Agents reason ONLY over the content, speaker, provenance and stated confidence.
    /// engineTruth is filled by the engine for logs and research metrics and must never be read by agent code.
    /// </summary>
    [Serializable]
    public class Claim
    {
        public string claimId;
        public string subjectId;
        public ClaimPredicate predicate;
        public string objectId;

        public string speakerId;
        /// <summary>Ordered ids from the origin to the current speaker, e.g. [player, npc_iris].</summary>
        public List<string> provenance = new List<string>();
        /// <summary>The speaker's opinion about the content (an NPC passes on its own belief opinion).</summary>
        public Opinion assertedOpinion;
        public float statedConfidence;

        /// <summary>Event the origin witnessed that supports the claim (eyewitness origin), or empty.</summary>
        public string originEvidenceEventId;
        /// <summary>True when the speaker SHOWS that evidence now; the engine verifies it before delivery.</summary>
        public bool evidencePresented;

        public float gameTime;

        // ---- engine-only (logs / metrics). BeliefSystem never reads these. ----
        public bool engineTruth;

        public string OriginId => provenance.Count > 0 ? provenance[0] : speakerId;
        public string Key => BeliefKey(subjectId, predicate, objectId);

        public static string BeliefKey(string subject, ClaimPredicate predicate, string obj) =>
            $"{subject}|{predicate}|{obj ?? ""}";

        /// <summary>Predicates without an object.</summary>
        public static bool TakesObject(ClaimPredicate p) => p != ClaimPredicate.IsSaboteur && p != ClaimPredicate.Lied;
    }

    /// <summary>Human-readable claim text ("Kade Mercer stole the Elevator Fuse").</summary>
    public static class ClaimText
    {
        public static string Describe(ClaimPredicate p, string subjectId, string objectId, WorldState world)
        {
            string s = Name(subjectId, world);
            string item = world.GetItem(objectId)?.displayName ?? objectId;
            string room = RoomZone.DisplayNameOf(objectId) ?? objectId;
            switch (p)
            {
                case ClaimPredicate.Stole: return $"{s} took the {item}";
                case ClaimPredicate.Holds: return $"{s} has the {item}";
                case ClaimPredicate.IsSaboteur: return $"{s} is sabotaging the escape";
                case ClaimPredicate.Lied: return $"{s} is lying";
                case ClaimPredicate.Did: return $"{s} completed {objectId}";
                case ClaimPredicate.WasIn: return $"{s} was in the {room}";
                case ClaimPredicate.Broke: return $"{s} broke a promise ({objectId})";
                case ClaimPredicate.Promised: return $"{s} made a promise ({objectId})";
            }
            return $"{s} {p} {objectId}";
        }

        public static string Describe(Claim c, WorldState world) => Describe(c.predicate, c.subjectId, c.objectId, world);

        public static string Name(string id, WorldState world) =>
            id == CharacterIdentity.PlayerId ? "You" : world.GetDisplayName(id) ?? id;

        /// <summary>"You → Dr. Iris Chen → Marco Reyes"</summary>
        public static string Chain(IEnumerable<string> ids, WorldState world) =>
            string.Join(" → ", ids.Select(id => Name(id, world)));
    }

    /// <summary>
    /// Engine-side helpers: does a WorldEvent support a claim (for evidence shown by a speaker), and is a claim
    /// true right now (engineTruth, for metrics only).
    /// </summary>
    public static class ClaimVerifier
    {
        public static bool Supports(WorldEvent e, Claim c)
        {
            if (e == null) return false;
            switch (c.predicate)
            {
                case ClaimPredicate.Stole:
                    return e.type == WorldEventType.ItemPickedUp && e.actorId == c.subjectId && e.itemId == c.objectId;
                case ClaimPredicate.Holds:
                    return (e.type == WorldEventType.ItemPickedUp && e.actorId == c.subjectId && e.itemId == c.objectId) ||
                           (e.type == WorldEventType.ItemGiven && e.targetId == c.subjectId && e.itemId == c.objectId);
                case ClaimPredicate.Did:
                    return e.type == WorldEventType.RepairCompleted && e.actorId == c.subjectId && e.targetId == c.objectId;
                case ClaimPredicate.WasIn:
                    return e.actorId == c.subjectId && e.roomId == c.objectId;
                case ClaimPredicate.Lied:
                    return e.type == WorldEventType.LieDetected && e.actorId == c.subjectId;
                case ClaimPredicate.Broke:
                    return e.type == WorldEventType.PromiseBroken && e.actorId == c.subjectId &&
                           (string.IsNullOrEmpty(c.objectId) || e.promiseId == c.objectId);
                case ClaimPredicate.Promised:
                    return e.type == WorldEventType.PromiseCreated && e.actorId == c.subjectId &&
                           (string.IsNullOrEmpty(c.objectId) || e.promiseId == c.objectId);
                default:
                    return false; // IsSaboteur cannot be proven by a single event
            }
        }

        /// <summary>Supporting events that a given character witnessed (so they can show them as evidence).</summary>
        public static IEnumerable<WorldEvent> WitnessedSupport(Claim c, string witnessId, IReadOnlyList<WorldEvent> history) =>
            history.Where(e => e.witnesses.Contains(witnessId) && Supports(e, c));

        public static bool EngineTruth(Claim c, WorldState world, IReadOnlyList<WorldEvent> history, string saboteurId)
        {
            switch (c.predicate)
            {
                case ClaimPredicate.Holds: return world.HasItem(c.subjectId, c.objectId);
                case ClaimPredicate.IsSaboteur: return !string.IsNullOrEmpty(saboteurId) && saboteurId == c.subjectId;
                case ClaimPredicate.WasIn:
                    return world.GetCharacterRoom(c.subjectId) == c.objectId || history.Any(e => Supports(e, c));
                default: return history.Any(e => Supports(e, c));
            }
        }
    }
}

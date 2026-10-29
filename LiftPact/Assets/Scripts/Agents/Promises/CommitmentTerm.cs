using System;
using LiftPact.World;

namespace LiftPact.Agents.Promises
{
    /// <summary>
    /// The Commitment DSL (VOW Mechanism 1). Every term is a predicate the ENGINE can check on the WorldEvent stream.
    /// Positive obligations must happen before the deadline; prohibitions (NOT_*) are kept if nothing happens.
    /// </summary>
    public enum CommitmentType
    {
        GIVE,          // give itemId to target (default: the creditor)
        NOT_GIVE,      // don't give itemId to anyone except the creditor (or not to target, if set)
        RETURN,        // give a lent itemId back to the creditor
        SUPPORT_VOTE,  // vote Support for target in the finale
        REJECT_VOTE,   // vote Reject for target in the finale
        DO_TASK,       // complete repair taskId yourself
        MEET,          // be in roomId before the deadline
        NOT_REVEAL,    // don't tell target (or anyone) the fact factClaimId ("subject|predicate|object")
        UNLOCK_FOR     // unlock doorId
    }

    public enum DeadlineKind { None, BeforeEvent, BeforeFlag, AtTime }

    [Serializable]
    public class Deadline
    {
        public DeadlineKind kind = DeadlineKind.None;
        public WorldEventType eventType;   // BeforeEvent
        public string flag;                // BeforeFlag (WorldState flag, e.g. "elevator_operational")
        public float time;                 // AtTime (game seconds)

        public static Deadline None() => new Deadline();
        public static Deadline BeforeEvent(WorldEventType t) => new Deadline { kind = DeadlineKind.BeforeEvent, eventType = t };
        public static Deadline BeforeFlag(string flag) => new Deadline { kind = DeadlineKind.BeforeFlag, flag = flag };
        public static Deadline AtTime(float t) => new Deadline { kind = DeadlineKind.AtTime, time = t };

        public string ToDsl() => kind switch
        {
            DeadlineKind.BeforeEvent => $"before:{eventType}",
            DeadlineKind.BeforeFlag => $"before:{flag}",
            DeadlineKind.AtTime => $"t<{time:0}s",
            _ => "no deadline"
        };

        public string ToPlain() => kind switch
        {
            DeadlineKind.BeforeEvent when eventType == WorldEventType.ElevatorOperational => "before the elevator is fixed",
            DeadlineKind.BeforeEvent when eventType == WorldEventType.VoteCast => "before the vote",
            DeadlineKind.BeforeEvent => $"before {eventType}",
            DeadlineKind.BeforeFlag => $"before {flag}",
            DeadlineKind.AtTime => $"by {(int)time / 60}:{(int)time % 60:00}",
            _ => ""
        };
    }

    /// <summary>One checkable commitment. The performer/beneficiary are given by the promise (debtor/creditor).</summary>
    [Serializable]
    public class CommitmentTerm
    {
        public CommitmentType type;
        public string itemId;
        public string targetCharacterId;
        public string taskId;
        public string roomId;
        public string doorId;
        public string factClaimId;   // NOT_REVEAL: belief key "subject|predicate|object"
        public Deadline deadline = new Deadline();

        public bool IsProhibition => type == CommitmentType.NOT_GIVE || type == CommitmentType.NOT_REVEAL;

        public static CommitmentTerm Give(string item, Deadline d = null) => new CommitmentTerm { type = CommitmentType.GIVE, itemId = item, deadline = d ?? Deadline.None() };
        public static CommitmentTerm NotGive(string item, string to = null, Deadline d = null) => new CommitmentTerm { type = CommitmentType.NOT_GIVE, itemId = item, targetCharacterId = to, deadline = d ?? Deadline.None() };
        public static CommitmentTerm Return(string item, Deadline d = null) => new CommitmentTerm { type = CommitmentType.RETURN, itemId = item, deadline = d ?? Deadline.None() };
        public static CommitmentTerm SupportVote(string target) => new CommitmentTerm { type = CommitmentType.SUPPORT_VOTE, targetCharacterId = target };
        public static CommitmentTerm RejectVote(string target) => new CommitmentTerm { type = CommitmentType.REJECT_VOTE, targetCharacterId = target };
        public static CommitmentTerm DoTask(string task, Deadline d = null) => new CommitmentTerm { type = CommitmentType.DO_TASK, taskId = task, deadline = d ?? Deadline.None() };
        public static CommitmentTerm Meet(string room, Deadline d) => new CommitmentTerm { type = CommitmentType.MEET, roomId = room, deadline = d ?? Deadline.None() };
        public static CommitmentTerm NotReveal(string factKey, string to = null, Deadline d = null) => new CommitmentTerm { type = CommitmentType.NOT_REVEAL, factClaimId = factKey, targetCharacterId = to, deadline = d ?? Deadline.None() };
        public static CommitmentTerm UnlockFor(string door, Deadline d = null) => new CommitmentTerm { type = CommitmentType.UNLOCK_FOR, doorId = door, deadline = d ?? Deadline.None() };

        /// <summary>Compact DSL, e.g. GIVE(elevator_fuse → npc_marco, before:ElevatorOperational).</summary>
        public string ToDsl(string beneficiaryId)
        {
            string to = string.IsNullOrEmpty(targetCharacterId) ? beneficiaryId : targetCharacterId;
            string args = type switch
            {
                CommitmentType.GIVE or CommitmentType.RETURN => $"{itemId} → {to}",
                CommitmentType.NOT_GIVE => $"{itemId} ↛ {(string.IsNullOrEmpty(targetCharacterId) ? "anyone but " + beneficiaryId : targetCharacterId)}",
                CommitmentType.SUPPORT_VOTE or CommitmentType.REJECT_VOTE => to,
                CommitmentType.DO_TASK => taskId,
                CommitmentType.MEET => roomId,
                CommitmentType.NOT_REVEAL => $"{factClaimId} ↛ {(string.IsNullOrEmpty(targetCharacterId) ? "anyone" : targetCharacterId)}",
                CommitmentType.UNLOCK_FOR => doorId,
                _ => ""
            };
            return $"{type}({args}, {deadline.ToDsl()})";
        }

        /// <summary>Plain words without a subject, e.g. "give the Elevator Fuse to Marco Reyes before the elevator is fixed".</summary>
        public string ToPlain(string beneficiaryId, WorldState world)
        {
            string Name(string id) => id == CharacterIdentity.PlayerId ? "you" : world.GetDisplayName(id) ?? id;
            string Item(string id) => world.GetItem(id)?.displayName ?? id;
            string to = Name(string.IsNullOrEmpty(targetCharacterId) ? beneficiaryId : targetCharacterId);
            string text = type switch
            {
                CommitmentType.GIVE => $"give the {Item(itemId)} to {to}",
                CommitmentType.RETURN => $"return the {Item(itemId)} to {to}",
                CommitmentType.NOT_GIVE => string.IsNullOrEmpty(targetCharacterId)
                    ? $"not give the {Item(itemId)} to anyone else" : $"not give the {Item(itemId)} to {Name(targetCharacterId)}",
                CommitmentType.SUPPORT_VOTE => $"vote for {to} to get a seat",
                CommitmentType.REJECT_VOTE => $"vote against {to}",
                CommitmentType.DO_TASK => $"do the repair '{taskId}'",
                CommitmentType.MEET => $"meet in the {RoomZone.DisplayNameOf(roomId) ?? roomId}",
                CommitmentType.NOT_REVEAL => $"keep a secret ({factClaimId})",
                CommitmentType.UNLOCK_FOR => $"unlock the {world.GetDoor(doorId)?.displayName ?? doorId}",
                _ => type.ToString()
            };
            string when = deadline.ToPlain();
            return string.IsNullOrEmpty(when) ? text : $"{text} {when}";
        }
    }
}

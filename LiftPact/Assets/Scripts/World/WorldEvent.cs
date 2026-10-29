using System;
using System.Collections.Generic;

namespace LiftPact.World
{
    /// <summary>
    /// Socially relevant things that happen in the world. Agents learn about events only when they
    /// witness them or are told about them later; the event bus itself is engine-side truth.
    /// Types that later systems will use (promises, votes, ...) are declared now so the enum stays stable.
    /// </summary>
    public enum WorldEventType
    {
        RoundStarted,
        RoomEntered,
        ItemPickedUp,
        ItemGiven,
        ItemDropped,
        ItemInstalled,
        EvidenceDiscovered,
        EvidenceShared,
        DoorUnlocked,
        DoorUnlockFailed,
        RepairCompleted,
        ElevatorOperational,
        PromiseCreated,
        PromiseFulfilled,
        PromiseBroken,
        LieDetected,
        NPCAccused,
        VoteCast,
        ActionRejected,
        ClaimShared,     // appended (keep existing numeric values stable in logs)
        PromiseImpossible,
        PromiseExpired,
        PromiseCancelled,
        ItemSeen         // agent-side memory type only: "I saw the fuse lying in the Storage Room" (never published)
    }

    [Serializable]
    public class WorldEvent
    {
        public string eventId;
        public float gameTime;
        public WorldEventType type;

        public string actorId;   // who did it (character id), may be null
        public string targetId;  // who/what it was done to (character, door, task id), may be null
        public string itemId;    // related item, may be null
        public string roomId;    // where it happened, may be null
        public string claimId;   // ClaimShared: id of the claim in InformationExchange
        public string promiseId; // Promise*: id of the promise in PromiseSystem
        public string detail;    // extra payload: vote "Support"/"Reject", promise text in plain words, ...

        public string description;
        public bool isPublic;    // public events are announced to everyone (e.g. power restored)

        /// <summary>Characters who were in the same room when the event happened (filled by WorldState).</summary>
        public List<string> witnesses = new List<string>();

        public override string ToString()
        {
            return $"[{gameTime,6:0.0}s] {type} actor={actorId ?? "-"} target={targetId ?? "-"} " +
                   $"item={itemId ?? "-"} room={roomId ?? "-"} witnesses=[{string.Join(",", witnesses)}] :: {description}";
        }
    }
}

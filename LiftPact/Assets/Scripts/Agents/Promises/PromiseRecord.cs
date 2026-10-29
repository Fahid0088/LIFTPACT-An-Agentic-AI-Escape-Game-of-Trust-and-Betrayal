using System;
using System.Collections.Generic;

namespace LiftPact.Agents.Promises
{
    public enum PromiseStatus { Proposed, Active, Fulfilled, Broken, Cancelled, Impossible, Expired, Rejected }
    public enum Verifiability { Verifiable, Unverifiable }
    public enum PromiseSource { PlayerUI, NpcDeal, LlmExtracted }

    [Serializable]
    public class PromiseStatusChange
    {
        public float gameTime;
        public PromiseStatus status;
        public string causeEventId;
        public string reason;
    }

    /// <summary>
    /// A commitment C(debtor = promisor, creditor = promisee, antecedent, consequent) — Singh (1999).
    /// The consequent is what the promisor owes. An optional antecedent is what the promisee must do first
    /// ("if you give me the key, I'll give you the fuse"). Status is decided only by the engine's monitors.
    /// </summary>
    [Serializable]
    public class PromiseRecord
    {
        public string promiseId;
        public string promisorId;
        public string promiseeId;
        public string terms;                  // as spoken / as shown in the UI
        public CommitmentTerm consequent;
        public bool hasAntecedent;
        public CommitmentTerm antecedent;     // performed by the promisee, for the promisor
        public Verifiability verifiability = Verifiability.Verifiable;
        public PromiseSource source;

        public float createdAt;
        public string roomId;
        public List<string> witnesses = new List<string>();         // saw the promise being made (they know it exists)
        public PromiseStatus status = PromiseStatus.Proposed;
        public bool waitingForAntecedent;
        public List<PromiseStatusChange> statusHistory = new List<PromiseStatusChange>();
        public List<string> evidenceEventIds = new List<string>();
        /// <summary>Characters who have learned the final verdict (witness gating + self-evidence to the creditor).</summary>
        public List<string> informedOfVerdict = new List<string>();
        public bool creditorInformed;
        public string monitorState = "";

        public bool IsOpen => status == PromiseStatus.Proposed || status == PromiseStatus.Active;
        public bool IsResolved => !IsOpen && status != PromiseStatus.Rejected;

        public string Dsl => (hasAntecedent ? $"IF {antecedent.ToDsl(promisorId)} BY {promiseeId} THEN " : "") +
                             $"{promisorId}: {consequent.ToDsl(promiseeId)}";
    }
}

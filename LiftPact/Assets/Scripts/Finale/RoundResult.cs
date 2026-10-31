using System;
using System.Collections.Generic;
using LiftPact.Agents.Decision;

namespace LiftPact.Finale
{
    /// <summary>One NPC's vote on the player: S_i with its Shapley breakdown and counterfactual checks.</summary>
    [Serializable]
    public class VoteRecord
    {
        public string voterId, voterName;
        public float S, theta, baseline;
        public bool support;
        public string requestedVote;   // what the agent's Vote tool asked for (LLM tier), or empty
        public bool overridden;        // the request disagreed with the computed vote (VoteRequestOverridden)
        public float banzhaf;
        public bool pivotal;
        public int alwaysOnEvidence;   // smaller evidence kept in the baseline
        public List<SupportFeature> features = new List<SupportFeature>();  // sorted by |phi|
        public List<string> reasons = new List<string>();                   // the top 2 stated reasons
        // RQ4: faithfulness of the stated reasons
        public int statedReasons, faithfulReasons;
        // C−M3: the LLM's own rationale, and whether the evidence it cites really moves the vote
        public string llmRationale;
        public string llmCitedFeature;
        public bool llmFaithful;
        // T2, conditions A and B (MasterPrompts/01 §4): the LLM picked this vote; S and theta stay for comparison
        public string voteSource = "utility";
        // Labelled secondary measure: the vote before the player's own ballot counts (S without the ballot features)
        public bool supportBeforeBallot;
        public float sBeforeBallot;
    }

    [Serializable]
    public class AccusationRecord
    {
        public string accuserId, suspectId;
        public float posterior;
    }

    [Serializable]
    public class StandingRecord
    {
        public string characterId;
        public float standing;
        public bool seated, barred, endorsed;
    }

    [Serializable]
    public class PactRecord
    {
        public string promiseId, promisorId, promiseeId, terms, status;
        public bool verifiable;
        public List<string> whoKnew = new List<string>();
    }

    [Serializable]
    public class KeyMoment
    {
        public float gameTime, totalAbsPhi;
        public string sentence;
    }

    /// <summary>The engine's record of one finale (logs: round_result + &lt;prefix&gt;_result.json). Every number comes from here.</summary>
    [Serializable]
    public class RoundResult
    {
        public string runId, condition, persona, scarcity, saboteurId;
        public int seed;
        public string endReason;             // elevator_operational | time | sealed
        public bool finaleReached;           // the elevator ran: false = the votes are hypothetical (experiments only)
        public float gameSeconds;
        public int voters, supportVotes, quota, seats;
        public float bvsShare, bvsMeanS;     // RQ6: support votes ÷ voters; mean S_i(player)
        public float bvsBeforeBallot;        // the same share, before the player's ballot counts
        public bool playerSupported, playerEscaped;
        public List<VoteRecord> votes = new List<VoteRecord>();
        public List<AccusationRecord> accusations = new List<AccusationRecord>();
        public string playerAccused;
        public string majoritySuspect;
        public bool saboteurIdentified, saboteurBarred, saboteurEscaped;
        public List<string> endorsed = new List<string>();
        public List<StandingRecord> standings = new List<StandingRecord>();
        public List<string> seated = new List<string>();
        public List<string> stability = new List<string>();
        public List<PactRecord> pacts = new List<PactRecord>();
        public List<KeyMoment> keyMoments = new List<KeyMoment>();
        public float cefVow = float.NaN;     // RQ4: faithful stated reasons (top 3 per vote) ÷ stated reasons
        public float cefTop1 = float.NaN;    // RQ4: votes whose single top stated reason is faithful ÷ votes with a stated reason
        public float cefLlm = float.NaN;     // C−M3 only
        public int overriddenRequests;
        public List<string> repairsMissing = new List<string>();
    }
}

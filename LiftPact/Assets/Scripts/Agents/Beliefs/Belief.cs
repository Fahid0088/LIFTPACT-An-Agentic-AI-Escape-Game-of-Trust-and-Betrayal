using System;
using System.Collections.Generic;

namespace LiftPact.Agents.Beliefs
{
    /// <summary>
    /// What ONE agent believes about (subject, predicate, object). Beliefs are separate from world facts and can
    /// be wrong. Direct observation (my own memories) gives strong opinions; claims from others are discounted by
    /// trust along their provenance chain and fused only when they come from independent origins.
    /// </summary>
    [Serializable]
    public class Belief
    {
        public string key;
        public string subjectId;
        public ClaimPredicate predicate;
        public string objectId;

        public Opinion opinion;
        public float lastUpdated;
        public bool adopted;              // expectation reached the adoption threshold at some point
        public bool fromDirectEvidence;   // backed by something I saw myself
        public bool publicKnowledge;      // everyone knows it (e.g. announced repairs): not worth gossiping

        public List<string> sourceClaimIds = new List<string>();
        public List<string> sourceMemoryIds = new List<string>();
        public List<string> supportingEvidence = new List<string>();     // event ids / memory ids
        public List<string> contradictingEvidence = new List<string>();  // rejected claim ids, memory ids
        /// <summary>Independent origins already fused into this belief (to avoid double counting).</summary>
        public List<string> originIds = new List<string>();
        /// <summary>Provenance chain of the most influential source, origin first (e.g. player, npc_iris).</summary>
        public List<string> primaryChain = new List<string>();
        /// <summary>Listeners I already told about this belief.</summary>
        public List<string> sharedWith = new List<string>();
        /// <summary>The eyewitness event behind this belief, if any (passed on as originEvidenceEventId).</summary>
        public string originEvidenceEventId;

        public float Expectation => opinion.Expectation;
    }
}

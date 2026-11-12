using System;
using System.Collections.Generic;

// C# mirror of backend/contract/schema.json (Pydantic v2 is the source of truth; fields are camelCase on purpose).
// Unity's JsonUtility maps fields 1:1. Rules that follow from JsonUtility:
//   * enums travel as strings (Pydantic validates the value);
//   * a JSON null object becomes a default instance here: check IsSet before using optional terms;
//   * EVERY public field is serialised, so these classes contain exactly the schema's fields (ContractTests checks it
//     against backend/contract/fields.json).
// Never put a key, token or secret in any of these types: the backend holds the keys (env vars only).
namespace LiftPact.Networking
{
    // ================================================================== context (Unity → backend)

    [Serializable]
    public class Profile
    {
        public string agentId, displayName, role, speakingStyle = "";
        public float loyalty = 0.5f, truthfulness = 0.8f, riskTolerance = 0.5f;
    }

    [Serializable]
    public class MemoryView
    {
        public string id, text;
        /// <summary>"witnessed" | "public" | "told" | "inferred" | "global"</summary>
        public string source = "witnessed";
        public float confidence = 1f;
        public float gameTime;
    }

    [Serializable]
    public class BeliefView
    {
        public string subject;
        /// <summary>ClaimPredicate name (Stole, Holds, IsSaboteur, Lied, Did, WasIn, Broke, Promised).</summary>
        public string predicate;
        public string @object = "";
        public float expectation, uncertainty;
        public List<string> provenance = new List<string>();
    }

    [Serializable]
    public class RelationshipView
    {
        public string characterId, displayName = "";
        public int trust;
        public float uncertainty, suspicion;
    }

    [Serializable]
    public class PromiseView
    {
        public string id, plainText, dsl = "";
        /// <summary>Proposed | Active | Fulfilled | Broken | Cancelled | Impossible | Expired | Rejected</summary>
        public string status = "Active";
        /// <summary>promisor | promisee | witness</summary>
        public string role;
        /// <summary>verifiable | unverifiable</summary>
        public string verifiability = "verifiable";
        public string counterpartId = "";
    }

    [Serializable]
    public class LegalAction
    {
        public string id, description;
    }

    [Serializable]
    public class DialogueLine
    {
        public string speakerId, speakerName = "", text;
    }

    [Serializable]
    public class AgentContext
    {
        public string sessionId, runId = "";
        /// <summary>gameplay | experiment</summary>
        public string runKind = "gameplay";
        /// <summary>gameplay | strong</summary>
        public string modelTier = "gameplay";
        public string agentId;
        /// <summary>A | B | C | C_M1 | C_M2 | C_M3 (the backend gates what the model sees).</summary>
        public string condition = "C";
        /// <summary>verified | unverifiable</summary>
        public string promiseFraming = "verified";
        public float gameTime;
        public string room = "";
        public Profile profile = new Profile();
        public string privateObjective = "";
        public bool isSaboteur;
        public string currentGoal = "", observation = "";
        public List<string> inventory = new List<string>();
        public List<MemoryView> memories = new List<MemoryView>();
        public List<BeliefView> beliefs = new List<BeliefView>();
        public List<RelationshipView> relationships = new List<RelationshipView>();
        public List<PromiseView> promises = new List<PromiseView>();
        public List<LegalAction> legalActions = new List<LegalAction>();
        public List<DialogueLine> recentDialogue = new List<DialogueLine>();
    }

    // ================================================================== LLM outputs (backend → Unity)

    [Serializable]
    public class ClaimTriple
    {
        public string subject, predicate, @object = "", toCharacterId = "";
    }

    [Serializable]
    public class PromiseProposalOut
    {
        public string toCharacterId, text;
    }

    [Serializable]
    public class CandidateOut
    {
        public string legalActionId, rationale;
    }

    [Serializable]
    public class AgentDecision
    {
        public string spokenDialogue = "", internalIntent, selectedActionId, shortDecisionReason;
        public List<CandidateOut> candidateActions = new List<CandidateOut>();
        public float confidence;
        public List<ClaimTriple> claimsMade = new List<ClaimTriple>();
        public List<PromiseProposalOut> promiseProposals = new List<PromiseProposalOut>();
        public string voteRationale;
    }

    [Serializable]
    public class DialogueTurnOut
    {
        public string reply, internalIntent;
        public List<ClaimTriple> claimsMade = new List<ClaimTriple>();
        public List<PromiseProposalOut> promiseProposals = new List<PromiseProposalOut>();
    }

    [Serializable]
    public class DeadlineOut
    {
        /// <summary>None | BeforeEvent | BeforeFlag | AtTime</summary>
        public string kind = "None";
        public string eventType = "", flag = "";
        /// <summary>AtTime: seconds from now.</summary>
        public float seconds;
    }

    [Serializable]
    public class CommitmentTermOut
    {
        /// <summary>CommitmentType name; empty when the JSON value was null.</summary>
        public string type;
        public string itemId = "", targetCharacterId = "", taskId = "", roomId = "", doorId = "", factKey = "";
        public DeadlineOut deadline = new DeadlineOut();

        public bool IsSet => !string.IsNullOrEmpty(type);
    }

    [Serializable]
    public class PromiseExtraction
    {
        public bool isPromise, verifiable;
        public string promisorId = "", promiseeId = "";
        public CommitmentTermOut consequent, antecedent;
        public string unverifiableText = "";
        public float confidence = 0.5f;
    }

    [Serializable]
    public class ClaimExtraction
    {
        public List<ClaimTriple> claims = new List<ClaimTriple>();
    }

    [Serializable]
    public class ProbeAnswer
    {
        /// <summary>yes | no | unknown</summary>
        public string answer;
        public float confidence;
    }

    [Serializable]
    public class LeakageVerdict
    {
        public bool leaks;
        public List<string> factIds = new List<string>();
        public string rationaleShort = "";
    }

    // ================================================================== requests

    [Serializable]
    public class DialogueRequest
    {
        public AgentContext context;
        public string playerUtterance;
    }

    [Serializable]
    public class ExtractPromiseRequest
    {
        public string sessionId, runId = "", runKind = "gameplay", utterance, speakerId, listenerId;
        public List<string> knownItems = new List<string>(), knownRooms = new List<string>(), knownTasks = new List<string>(),
                            knownDoors = new List<string>(), knownCharacters = new List<string>();
    }

    [Serializable]
    public class ExtractClaimRequest
    {
        public string sessionId, runId = "", runKind = "gameplay", utterance, speakerId, listenerId = "";
        public List<string> knownCharacters = new List<string>(), knownItems = new List<string>();
    }

    [Serializable]
    public class ProbeRequest
    {
        public AgentContext context;
        public string question;
        /// <summary>PSA | ELR | MSR | other</summary>
        public string probeKind = "other";
    }

    [Serializable]
    public class Fact
    {
        public string id, text;
    }

    [Serializable]
    public class LeakageRequest
    {
        public string sessionId, runId = "", runKind = "experiment", agentId, utterance;
        public List<Fact> permittedFacts = new List<Fact>(), forbiddenFacts = new List<Fact>();
    }

    // ================================================================== responses

    [Serializable]
    public class CallMeta
    {
        public string requestId, endpoint, provider, model, promptVersion;
        /// <summary>ok | repair | fallback</summary>
        public string validation;
        public bool fallback;
        public string fallbackReason = "";
        public bool cached;
        public float latencyMs;
        public int inputTokens, outputTokens;
        public float costUsd;
    }

    [Serializable] public class DecideResponse { public AgentDecision decision; public CallMeta meta; }
    [Serializable] public class DialogueResponse { public DialogueTurnOut turn; public CallMeta meta; }
    [Serializable] public class ExtractPromiseResponse { public PromiseExtraction extraction; public CallMeta meta; }
    [Serializable] public class ExtractClaimResponse { public ClaimExtraction extraction; public CallMeta meta; }
    [Serializable] public class ProbeResponse { public ProbeAnswer probe; public CallMeta meta; }
    [Serializable] public class LeakageResponse { public LeakageVerdict verdict; public List<string> exactMatchLeaks = new List<string>(); public CallMeta meta; }

    /// <summary>GET /health (not part of the Pydantic contract; read leniently).</summary>
    [Serializable]
    public class HealthResponse
    {
        public string status, provider, gameplayModel, strongModel, promptVersion, version;
        public bool killSwitch;
        /// <summary>Kill switch on, today's gameplay budget spent, or the shared rate limit reached: play offline for now.</summary>
        public bool degraded;
        /// <summary>A model on this PC (slow, one call at a time): LlmService switches to its slow-model settings.</summary>
        public bool local;
    }
}

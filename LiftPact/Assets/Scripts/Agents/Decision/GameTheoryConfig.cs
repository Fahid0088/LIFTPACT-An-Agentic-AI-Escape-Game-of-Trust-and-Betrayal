using UnityEngine;

namespace LiftPact.Agents.Decision
{
    /// <summary>
    /// All weights of the offline decision brain (MasterPrompts/03_GAME_THEORY_DESIGN.md §3). Personality-specific
    /// parameters (λ, loyalty, truthfulness, risk tolerance, θ) live in each AgentProfile.
    ///   U(a) = wGoal·goal + wEscape·escape + wRelationship·Σ trust·benefit − wRisk·risk·(1 − riskTolerance)
    ///        + wHonest·honesty·truthfulness + wPromise·promise·(0.5 + loyalty) + wSabotage·sabotage − wCost·cost
    /// </summary>
    [CreateAssetMenu(menuName = "LiftPact/Game Theory Config", fileName = "GameTheoryConfig")]
    public class GameTheoryConfig : ScriptableObject
    {
        [Header("Utility weights")]
        public float wGoal = 1.0f;
        public float wEscape = 0.8f;
        public float wRelationship = 0.5f;
        public float wRisk = 0.6f;
        public float wHonest = 0.8f;
        public float wPromise = 1.0f;
        [Tooltip("Only for an active saboteur, before its delay has passed.")]
        public float wSabotage = 1.2f;
        public float wCost = 1.0f;

        [Header("Candidate effect sizes")]
        public float escapeOperate = 0.5f;     // doing a repair yourself
        public float escapeFetch = 0.35f;      // getting an item / opening a door needed for a repair
        public float escapeAsk = 0.35f;        // asking someone for a needed item
        public float escapeSearch = 0.15f;     // looking for a needed item
        public float travelCostPerStep = 0.03f;
        public float wanderBaseline = 0.12f;
        public float waitBaseline = 0.05f;
        public float lieBaseCatchProbability = 0.2f;

        [Header("Item values (deals)")]
        public float itemBaseValue = 0.2f;
        public float itemRepairValue = 0.4f;     // needed for an unfinished repair
        public float itemObjectiveValue = 1.5f;  // my private objective is to hold it
        public float itemSabotageValue = 1.0f;   // saboteur wants to keep it away
        public float groupBenefit = 0.3f;        // giving an item that someone will use for a repair
        public float goodwill = 0.3f;            // relationship value of doing a favour
        public float supportVoteValue = 0.6f;    // value of a (verifiable) promise of support in the final vote
        public float verifiablePromiseBonus = 0.2f; // VOW: engine-monitored promises are more credible than cheap talk
        public float dealMinGain = 0.02f;        // disagreement point d (both sides)
        public float lendSeconds = 120f;

        [Header("Scarcity lever (Phase 5B): NPCs sell items they can't use yet for a vote promise")]
        [Tooltip("Off in normal play (Low scarcity). The experiment runner turns it on for Scarcity = High.")]
        public bool enableSelling = false;
        [Tooltip("The buyer's estimate of what the seller gives up: public item value x this (it can't use it yet).")]
        [Range(0, 1)] public float saleItemDiscount = 0.5f;
        [Tooltip("Utility cost of parting with an item: private value x this.")]
        public float saleKeepCost = 0.2f;

        [Header("Brain timing")]
        public float tickInterval = 0.5f;
        public float minDecisionInterval = 1.0f;
        public float idleDecisionInterval = 20f;
        public float memoryTriggerImportance = 0.6f;
        public float moveTimeout = 25f;
        [Tooltip("NPCs need this long at a station before a repair completes (pacing: the player is faster).")]
        public float workSeconds = 35f;
        public float wanderSeconds = 18f;
        public int maxCandidates = 6;
        public int keepDecisionRecords = 30;

        [Header("LLM in the loop (Phase 7): the LLM proposes, the policy selects")]
        [Tooltip("Utility bonus for the LLM's selected candidate (half for its other candidates). Experiments take it from " +
                 "ExperimentSettings.llmCandidateBonus (0 in a 'no LLM preference' ablation).")]
        public float wLlm = 0.3f;
        [Tooltip("Game seconds an NPC waits for an LLM answer before deciding offline.")]
        public float llmMaxWaitSeconds = 15f;
        [Tooltip("A claim I was told this important (or more) is a social trigger worth an LLM call.")]
        public float claimTriggerImportance = 0.6f;
        [Tooltip("NPC initiative: NPCs approach the player to ask for an item, offer a sale for a vote, or warn them. " +
                 "Needs a human player, so experiments switch it off (keeps T1 identical to Phase 5B).")]
        public bool enableInitiative = true;

        [Header("Final vote (Phase 8): S_i(c), design doc section 3")]
        public float voteAlpha = 0.5f;          // trust (-1..1)
        public float voteBetaKept = 0.3f;       // a promise to me that was kept (one per promise)
        public float voteBetaBroken = 0.6f;     // a promise to me that was broken (expired: 0.6 of this)
        public float voteGamma = 0.1f;          // help I witnessed (a gift to me, a repair)
        public float voteDelta = 0.3f;          // a promise to someone else I believe they broke
        public float voteEpsilon = 0.5f;        // suspicion (0..1)
        public float voteZeta = 0.1f;           // seat rivalry
        public float voteEta = 0.4f;            // objective alignment
        public float voteKappa = 0.3f;          // my own promise to back them, x (0.5 + loyalty)
        [Tooltip("Supports the player needs for a seat.")]
        public int voteQuota = 3;
        public int seats = 3;
        [Tooltip("Seat standing bonus for an NPC the player endorsed.")]
        public float endorsementBonus = 0.5f;
        [Tooltip("How many NPCs the player may endorse. Experiments raise it: scripted players hold many vote pacts.")]
        public int maxEndorsements = 2;
        [Tooltip("CEF: a stated reason is faithful if removing it flips the vote or moves S toward the threshold by at least this.")]
        public float cefMinShift = 0.02f;

        [Header("Tool rules")]
        public float interactionCooldown = 20f;  // RequestItem / OfferDeal / OfferPromise per target
        public float shareCooldown = 10f;
        public float speakCooldown = 6f;
        public int loopFailures = 3;
        public float loopWindow = 30f;

        public static GameTheoryConfig CreateRuntimeDefault()
        {
            var c = CreateInstance<GameTheoryConfig>();
            c.name = "GameTheoryConfig (runtime default)";
            return c;
        }
    }
}

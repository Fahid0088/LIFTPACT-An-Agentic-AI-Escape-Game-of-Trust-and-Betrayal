using System;
using UnityEngine;

namespace LiftPact.Agents.Beliefs
{
    /// <summary>Kinds of evidence that change how suspicious a character looks (likelihood ratios, design doc §5).</summary>
    public enum SuspicionEvidence
    {
        CaughtLying,
        CompletedRepair,
        GaveKeyItemAway,
        HoardingKeyItems,
        ReportedAsSaboteur,  // someone claimed it (tempered by confidence)
        ReportedThief,       // someone claimed they stole an item (tempered)
        ReportedLiar,        // someone claimed they lied (tempered)
        ItemHidden,          // Phase 5
        NearSabotage         // Phase 5
    }

    /// <summary>
    /// Trust, belief and gossip tuning (Assets/Data/TrustConfig.asset). Evidence weights are in "observations":
    /// trust opinions come from Opinion.FromEvidence(r, s), so +2 means "two good experiences".
    /// </summary>
    [CreateAssetMenu(menuName = "LiftPact/Trust Config", fileName = "TrustConfig")]
    public class TrustConfig : ScriptableObject
    {
        [Serializable]
        public class LikelihoodRatio
        {
            public SuspicionEvidence kind;
            [Min(0.01f)] public float ratio = 1f;
        }

        [Header("Prior (everyone starts as a cautious stranger)")]
        public float priorPositive = 1.0f;
        public float priorNegative = 0.5f;
        [Tooltip("Evidence per point of authored/seeded relationship bias (bias +20 → +1 positive observation).")]
        public float biasToEvidence = 0.05f;

        [Header("Trust evidence weights")]
        public float promiseFulfilled = 3f;
        [Tooltip("Multiplied by (1 + loyalty of the victim).")]
        public float promiseBroken = 5f;
        [Tooltip("An expired (never done) promise counts as this fraction of a broken one.")]
        [Range(0, 1)] public float promiseExpiredFactor = 0.6f;
        [Tooltip("NPCs accept a pact only from characters they trust at least this much (E).")]
        [Range(0, 1)] public float acceptPromiseMinTrust = 0.4f;
        [Tooltip("...and only if their suspicion of the promisor is below this (%).")]
        [Range(0, 100)] public float acceptPromiseMaxSuspicion = 60f;
        public float helpedMyObjective = 2f;
        public float gaveMeItem = 2f;
        [Tooltip("Fraction of gaveMeItem when the item went to my bonded character.")]
        [Range(0, 1)] public float gaveBondedFactor = 0.5f;
        public float completedRepair = 1f;
        public float caughtLying = 4f;
        public float verifiedEvidenceShared = 1.5f;
        public float accusedMeFalsely = 2f;
        [Tooltip("Image scoring: seeing someone betray a third party.")]
        public float witnessedBetrayalOfOther = 1.5f;
        [Tooltip("Negative evidence against a speaker whose claim contradicts what I saw myself.")]
        public float lieSuspicionWeight = 3f;
        [Tooltip("Second-hand reports (adopted claims) count this fraction of first-hand evidence.")]
        [Range(0, 1)] public float hearsayFactor = 0.5f;

        [Header("Suspicion (P that a character works against the group)")]
        [Range(0.01f, 0.99f)] public float priorSuspicion = 0.15f;
        public LikelihoodRatio[] likelihoodRatios =
        {
            new LikelihoodRatio { kind = SuspicionEvidence.CaughtLying, ratio = 2.0f },
            new LikelihoodRatio { kind = SuspicionEvidence.CompletedRepair, ratio = 0.4f },
            new LikelihoodRatio { kind = SuspicionEvidence.GaveKeyItemAway, ratio = 0.5f },
            new LikelihoodRatio { kind = SuspicionEvidence.HoardingKeyItems, ratio = 1.8f },
            new LikelihoodRatio { kind = SuspicionEvidence.ReportedAsSaboteur, ratio = 3.0f },
            new LikelihoodRatio { kind = SuspicionEvidence.ReportedThief, ratio = 2.0f },
            new LikelihoodRatio { kind = SuspicionEvidence.ReportedLiar, ratio = 1.8f },
            new LikelihoodRatio { kind = SuspicionEvidence.ItemHidden, ratio = 3.0f },
            new LikelihoodRatio { kind = SuspicionEvidence.NearSabotage, ratio = 3.0f },
        };

        [Header("Beliefs from claims")]
        [Tooltip("Prior probability that an accusation/claim is true before any evidence.")]
        [Range(0, 1)] public float claimBaseRate = 0.3f;
        [Tooltip("A belief is adopted (and remembered as 'told by') once its expectation reaches this.")]
        [Range(0, 1)] public float adoptionThreshold = 0.6f;
        [Tooltip("Opinion strength of something I saw myself.")]
        [Range(0, 1)] public float eyewitnessBelief = 0.95f;
        [Tooltip("Opinion strength of evidence that was shown to me and verified by the engine.")]
        [Range(0, 1)] public float verifiedEvidenceBelief = 0.9f;
        [Tooltip("Overheard claims are additionally discounted by this channel opinion (b, u = 1 - b).")]
        [Range(0, 1)] public float overhearReliability = 0.6f;
        [Tooltip("A claim contradicting a direct belief with E below this (and u below the next value) is rejected.")]
        [Range(0, 1)] public float contradictionExpectation = 0.2f;
        [Range(0, 1)] public float contradictionMaxUncertainty = 0.3f;

        [Header("Gossip (deterministic, no LLM)")]
        [Tooltip("Share only with listeners I trust at least this much (E).")]
        [Range(0, 1)] public float gossipMinTrust = 0.55f;
        [Tooltip("Share beliefs whose expectation is at least this (rumours can spread before they are adopted).")]
        [Range(0, 1)] public float gossipMinExpectation = 0.45f;
        [Tooltip("Minimum salience (predicate weight × E) worth talking about.")]
        [Range(0, 1)] public float gossipMinSalience = 0.3f;
        public float gossipPairCooldown = 30f;
        public float gossipCheckInterval = 1f;

        public float GetLikelihoodRatio(SuspicionEvidence kind)
        {
            foreach (var lr in likelihoodRatios)
                if (lr.kind == kind) return lr.ratio;
            return 1f;
        }

        public static TrustConfig CreateRuntimeDefault()
        {
            var c = CreateInstance<TrustConfig>();
            c.name = "TrustConfig (runtime default)";
            return c;
        }
    }
}

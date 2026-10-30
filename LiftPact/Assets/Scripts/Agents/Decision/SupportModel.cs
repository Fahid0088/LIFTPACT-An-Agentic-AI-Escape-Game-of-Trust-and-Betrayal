using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Agents.Decision
{
    /// <summary>One piece of evidence behind a vote: what it adds to trust, suspicion and the direct terms of S_i(c).</summary>
    [Serializable]
    public class SupportFeature
    {
        public string key;
        public string sentence;      // plain words, addressed to the player
        public string source;        // witnessed / public / heard from X / engine verdict / own objective / own promise
        public float gameTime = -1f;
        public string eventId, memoryId, claimId, promiseId;
        public float dr, ds, dLogOdds, direct;
        public float phi;            // Shapley value toward S
        public float sWithout;       // S with this feature removed (counterfactual)
        public bool flipsVote;       // removing it changes the vote
        public bool faithful;        // removal flips the vote, or moves S toward the threshold by at least cefMinShift
    }

    /// <summary>
    /// The support utility S_i(c) of the final vote (design doc §3) as a function of evidence, so it can be evaluated with
    /// any subset of the evidence removed:
    ///   S = α·(2E − 1) − ε·P(saboteur) + Σ direct terms
    /// where E and P come from the agent's evidence counts and log-odds minus whatever was removed. That makes the
    /// attribution non-additive where it should be (Subjective-Logic trust saturates) and faithful by construction:
    /// S with everything = the vote. Reads ONLY this agent's own mind (memories, beliefs, its trust history, pacts it is
    /// party to), never engine truth or labels. Verdicts exist only if this round's strategy monitors promises.
    /// </summary>
    public class SupportBreakdown
    {
        public const int MaxFeatures = 12;

        public string voterId, candidateId;
        public float theta;
        /// <summary>The evidence that gets a Shapley value: the top MaxFeatures by |effect of removing it|.</summary>
        public List<SupportFeature> Features { get; } = new List<SupportFeature>();
        /// <summary>Smaller evidence stays switched on in every evaluation (it is part of the baseline).</summary>
        public int AlwaysOnCount { get; private set; }

        private readonly List<SupportFeature> always = new List<SupportFeature>();
        private AgentMind mind;
        private GameTheoryConfig cfg;
        private float rFinal, sFinal, logOddsFinal;

        public float S => Value((1 << Features.Count) - 1);
        public float Baseline => Value(0);
        public bool Support => S >= theta;

        /// <summary>S_i(c) with only the features in the bitmask (bit k = Features[k]) switched on.</summary>
        public float Value(int mask)
        {
            float r = rFinal, s = sFinal, log = logOddsFinal, direct = 0f;
            for (int k = 0; k < Features.Count; k++)
            {
                var f = Features[k];
                if ((mask & (1 << k)) != 0) direct += f.direct;
                else { r -= f.dr; s -= f.ds; log -= f.dLogOdds; }
            }
            foreach (var f in always) direct += f.direct;
            float e = mind.Ablations.trust.FromEvidence(Mathf.Max(0f, r), Mathf.Max(0f, s)).Expectation;
            float suspicion = 1f / (1f + Mathf.Exp(-log));
            return cfg.voteAlpha * (2f * e - 1f) - cfg.voteEpsilon * suspicion + direct;
        }

        // ================================================================== building

        /// <summary>
        /// Builds S_i(c). ballot: the player's public endorsement of this voter, when c is the player (null otherwise):
        /// true = endorsed me, false = didn't.
        /// </summary>
        public static SupportBreakdown Compute(AgentMind mind, string candidate, ToolContext tools, bool? ballot = null)
        {
            var cfg = tools.config;
            var world = tools.world;
            string self = mind.AgentId;
            var b = new SupportBreakdown
            {
                mind = mind, cfg = cfg, voterId = self, candidateId = candidate, theta = mind.State.Profile.voteThreshold,
            };
            var entry = mind.Relationships.Get(candidate);
            b.rFinal = entry.r;
            b.sFinal = entry.s;
            b.logOddsFinal = entry.suspicionLogOdds;

            var map = new Dictionary<string, SupportFeature>();
            var list = new List<SupportFeature>();
            SupportFeature Feature(string key)
            {
                if (map.TryGetValue(key, out var f)) return f;
                f = new SupportFeature { key = key };
                map[key] = f;
                list.Add(f);
                return f;
            }
            string Name(string id) => ClaimText.Name(id, world);

            void Describe(SupportFeature f, AgentMemory m, string claimId)
            {
                if (m != null)
                {
                    f.memoryId = f.memoryId ?? m.memoryId;
                    f.eventId = f.eventId ?? m.relatedEventId;
                    f.promiseId = f.promiseId ?? m.relatedPromiseId;
                    if (f.gameTime < 0f) f.gameTime = m.gameTime;
                    if (f.sentence == null) f.sentence = m.description;
                    if (f.source == null) f.source = m.source == MemorySource.ToldBy ? $"heard from {Name(m.sourceCharacterId)}"
                                                   : m.source == MemorySource.Public ? "public" : "witnessed";
                }
                if (claimId != null)
                {
                    f.claimId = f.claimId ?? claimId;
                    var claim = mind.Claims?.GetClaim(claimId);
                    if (claim != null)
                    {
                        if (f.sentence == null) f.sentence = $"{Name(claim.speakerId)} told me: {mind.Claims.Describe(claim)}";
                        if (f.source == null) f.source = $"heard from {Name(claim.speakerId)}";
                        if (f.gameTime < 0f) f.gameTime = claim.gameTime;
                    }
                }
            }

            // ---- my trust and suspicion history toward the candidate (each change has its cause)
            int index = 0;
            foreach (var c in mind.Relationships.History.Where(h => h.targetId == candidate))
            {
                string key = c.eventId ?? c.memoryId ?? c.claimId ?? $"change:{index}";
                index++;
                var f = Feature(key);
                f.dr += Mathf.Max(0f, c.dr);
                f.ds += Mathf.Max(0f, c.ds);
                f.dLogOdds += Logit(c.suspicionAfter) - Logit(c.suspicionBefore);
                if (f.gameTime < 0f) f.gameTime = c.gameTime;
                Describe(f, mind.Memory.Get(c.memoryId), c.claimId);
                if (f.sentence == null) f.sentence = c.cause?.Replace('_', ' ');
                if (f.source == null) f.source = "witnessed";
            }

            // ---- what the candidate did that I saw (promise verdicts reach me only through perception)
            var seenPromises = new HashSet<string>();
            foreach (var m in mind.Memory.All.Where(x => x.tier == MemoryTier.Episodic && x.source != MemorySource.ToldBy && x.actorId == candidate))
            {
                float value = 0f;
                bool verdict = false;
                switch (m.eventType)
                {
                    case WorldEventType.PromiseFulfilled when m.targetId == self: value = cfg.voteBetaKept; verdict = true; break;
                    case WorldEventType.PromiseBroken when m.targetId == self: value = -cfg.voteBetaBroken; verdict = true; break;
                    case WorldEventType.PromiseExpired when m.targetId == self: value = -0.6f * cfg.voteBetaBroken; verdict = true; break;
                    case WorldEventType.ItemGiven when m.targetId == self:
                    case WorldEventType.RepairCompleted: value = cfg.voteGamma; break;
                }
                if (value == 0f) continue;
                if (verdict && !string.IsNullOrEmpty(m.relatedPromiseId) && !seenPromises.Add(m.relatedPromiseId)) continue;
                var f = Feature(m.relatedEventId ?? m.memoryId);
                f.direct += value;
                Describe(f, m, null);
                if (verdict) f.source = "engine verdict";
            }

            // ---- promises I believe the candidate broke to someone else (seen, or heard and adopted)
            foreach (var belief in mind.Beliefs.All.Where(x => x.subjectId == candidate && x.predicate == ClaimPredicate.Broke &&
                                                               x.Expectation >= mind.TrustConfig.adoptionThreshold &&
                                                               !seenPromises.Contains(x.objectId)))
            {
                string claimId = belief.sourceClaimIds.LastOrDefault();
                string key = belief.originEvidenceEventId ?? (claimId != null && map.ContainsKey(claimId) ? claimId : "belief:" + belief.key);
                var f = Feature(key);
                f.direct -= cfg.voteDelta;
                f.promiseId = f.promiseId ?? belief.objectId;
                Describe(f, mind.Memory.Get(belief.sourceMemoryIds.LastOrDefault()), claimId);
                if (belief.fromDirectEvidence) f.source = f.source ?? "witnessed";
                else if (belief.primaryChain.Count > 0) f.source = f.source ?? $"heard from {Name(belief.primaryChain.Last())}";
                if (f.sentence == null) f.sentence = mind.Beliefs.Text(belief);
            }

            // ---- pacts about my vote
            var aboutMyVote = tools.promises?.All.Where(p => p.status != PromiseStatus.Rejected && p.status != PromiseStatus.Proposed &&
                                                             p.consequent != null && p.verifiability == Verifiability.Verifiable).ToList()
                              ?? new List<PromiseRecord>();
            // I promised to back them: loyal agents honour it, disloyal ones can betray it when other terms outweigh it.
            var mine = aboutMyVote.FirstOrDefault(p => p.promisorId == self && p.status == PromiseStatus.Active &&
                                                       p.consequent.type == CommitmentType.SUPPORT_VOTE && Target(p) == candidate);
            if (mine != null)
            {
                var f = Feature("my_promise");
                f.direct += cfg.voteKappa * (0.5f + mind.State.Profile.loyalty);
                f.promiseId = mine.promiseId;
                f.sentence = "I promised to back you";
                f.source = "own promise";
            }
            // The player's ballot is public. Votes they promised me resolve only if a monitor is attached (C−M1 has none).
            if (ballot != null)
            {
                var owed = aboutMyVote.FirstOrDefault(p => p.promisorId == candidate && p.promiseeId == self && p.status == PromiseStatus.Active &&
                                                           p.consequent.type == CommitmentType.SUPPORT_VOTE && Target(p) == self &&
                                                           tools.promises.IsMonitored(p));
                if (owed != null)
                {
                    var f = Feature("ballot_pact");
                    f.direct += ballot.Value ? cfg.voteBetaKept : -cfg.voteBetaBroken;
                    f.promiseId = owed.promiseId;
                    f.sentence = ballot.Value ? "You kept your promise to back me" : "You promised to back me, then didn't";
                    f.source = "engine verdict";
                }
                if (ballot.Value)
                {
                    var f = Feature("ballot_public");
                    f.direct += cfg.voteGamma;
                    f.sentence = "You publicly backed me";
                    f.source = "public";
                }
            }

            // ---- seat rivalry and my private objective
            float rivalry = Rivalry(mind, candidate);
            if (rivalry > 0f)
            {
                var f = Feature("rivalry");
                f.direct -= cfg.voteZeta * rivalry;
                f.sentence = "There are only three seats, and you want one";
                f.source = "own objective";
            }
            float alignment = Alignment(mind, candidate, out string why);
            if (Mathf.Abs(alignment) > 0f)
            {
                var f = Feature("objective");
                f.direct += cfg.voteEta * alignment;
                f.sentence = why;
                f.source = "own objective";
            }

            foreach (var f in list) if (f.sentence != null) f.sentence = f.sentence.Replace(" You ", " you ").Replace(": You ", ": you ");

            // ---- the biggest effects get Shapley values; the rest stays on (part of the baseline)
            var ranked = list.Select((f, k) => (f, effect: Mathf.Abs(b.LeaveOut(list, k))))
                             .OrderByDescending(x => x.effect).ThenBy(x => x.f.key, StringComparer.Ordinal).Select(x => x.f).ToList();
            b.Features.Clear();
            b.Features.AddRange(ranked.Take(MaxFeatures));
            b.always.AddRange(ranked.Skip(MaxFeatures));
            b.AlwaysOnCount = b.always.Count;
            return b;
        }

        /// <summary>S with everything minus S without feature k (before the top features are chosen).</summary>
        private float LeaveOut(List<SupportFeature> all, int k)
        {
            float Eval(int skip)
            {
                float r = rFinal, s = sFinal, log = logOddsFinal, direct = 0f;
                for (int i = 0; i < all.Count; i++)
                {
                    if (i == skip) { r -= all[i].dr; s -= all[i].ds; log -= all[i].dLogOdds; }
                    else direct += all[i].direct;
                }
                float e = mind.Ablations.trust.FromEvidence(Mathf.Max(0f, r), Mathf.Max(0f, s)).Expectation;
                return cfg.voteAlpha * (2f * e - 1f) - cfg.voteEpsilon / (1f + Mathf.Exp(-log)) + direct;
            }
            return Eval(-1) - Eval(k);
        }

        private static string Target(PromiseRecord p) => string.IsNullOrEmpty(p.consequent.targetCharacterId) ? p.promiseeId : p.consequent.targetCharacterId;

        private static float Logit(float percent)
        {
            float p = Mathf.Clamp(percent / 100f, 1e-5f, 1f - 1e-5f);
            return Mathf.Log(p / (1f - p));
        }

        /// <summary>Does this candidate compete with me (or my ally) for a seat? Disloyal agents feel it more.</summary>
        public static float Rivalry(AgentMind mind, string candidate)
        {
            var profile = mind.State.Profile;
            var obj = mind.State.PrivateObjective;
            if (candidate == profile.bondedCharacterId || (obj != null && obj.predicate == ObjectivePredicate.EscapeWith && obj.characterId == candidate)) return 0f;
            bool wantsSeat = !string.IsNullOrEmpty(profile.bondedCharacterId) ||
                             (obj != null && (obj.predicate == ObjectivePredicate.EscapeSelf || obj.predicate == ObjectivePredicate.EscapeWith));
            return (1f - profile.loyalty) * (wantsSeat ? 1f : 0.5f);
        }

        /// <summary>How the candidate relates to my private objective, from what I know: −1..1 + a sentence.</summary>
        public static float Alignment(AgentMind mind, string candidate, out string why)
        {
            why = null;
            var obj = mind.State.PrivateObjective;
            if (candidate == mind.State.Profile.bondedCharacterId) { why = "I stand by you, whatever happens"; return 1f; }
            if (obj == null) return 0f;
            switch (obj.predicate)
            {
                case ObjectivePredicate.EscapeWith when obj.characterId == candidate:
                    why = "I want you out of here with me";
                    return 1f;
                case ObjectivePredicate.PreventEscape when obj.characterId == candidate:
                    why = "I don't want you on that elevator";
                    return -1f;
                case ObjectivePredicate.HoldItemAtEnd when mind.Memory.All.Any(m => m.eventType == WorldEventType.ItemGiven && m.actorId == candidate &&
                                                                                    m.targetId == mind.AgentId && m.tags.Contains(MemoryTags.Item(obj.itemId))):
                    why = "You gave me what I needed";
                    return 1f;
                case ObjectivePredicate.CompleteTask when !obj.requireSelf && mind.Memory.All.Any(m => m.eventType == WorldEventType.RepairCompleted &&
                                                                                                       m.actorId == candidate && m.targetId == obj.taskId):
                    why = "You finished the repair I cared about";
                    return 1f;
                case ObjectivePredicate.SaboteurDelay when mind.Memory.All.Any(m => m.eventType == WorldEventType.RepairCompleted && m.actorId == candidate):
                    why = "You got that elevator working";
                    return -0.5f;
            }
            return 0f;
        }
    }
}

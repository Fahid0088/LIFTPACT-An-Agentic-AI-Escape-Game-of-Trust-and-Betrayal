using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Memory;
using LiftPact.World;

namespace LiftPact.Agents.Beliefs
{
    /// <summary>A logged belief change (research log + Inspector).</summary>
    [Serializable]
    public class BeliefUpdate
    {
        public float gameTime;
        public string agentId;
        public string key;
        public string text;
        public string op;           // direct, added, fused, replaced, ignored_dependent, rejected, about_me
        public float before, after; // expectation
        public float uncertainty;
        public string claimId;
        public string speakerId;
        public string chain;
        public bool overheard;
        public bool adoptedNow;
    }

    /// <summary>
    /// One agent's beliefs (VOW Mechanism 2). Two inputs only:
    ///  1. OnMemory: things I saw myself (or public announcements) → strong, direct beliefs.
    ///  2. Integrate: claims told to me or overheard → discounted by my trust in the speaker (Subjective Logic),
    ///     checked against what I saw (ThinkThrice-style verification), fused only across independent origins.
    /// Agent code never reads Claim.engineTruth.
    /// </summary>
    public class BeliefSystem
    {
        public event Action<BeliefUpdate> Updated;

        private readonly AgentState self;
        private readonly RelationshipModel relationships;
        private readonly AgentMemoryManager memory;
        private readonly AgentKnowledge knowledge;
        private readonly WorldState world;
        private readonly TrustConfig config;
        private readonly Func<float> clock;
        private readonly ITrustCalculus calculus;
        private readonly Dictionary<string, Belief> beliefs = new Dictionary<string, Belief>();

        private static readonly Dictionary<ClaimPredicate, float> Salience = new Dictionary<ClaimPredicate, float>
        {
            { ClaimPredicate.IsSaboteur, 1f }, { ClaimPredicate.Lied, 0.9f }, { ClaimPredicate.Broke, 0.9f },
            { ClaimPredicate.Stole, 0.8f }, { ClaimPredicate.Holds, 0.6f }, { ClaimPredicate.Did, 0.5f },
            { ClaimPredicate.Promised, 0.4f }, { ClaimPredicate.WasIn, 0.2f },
        };

        private string SelfId => self.AgentId;
        public IEnumerable<Belief> All => beliefs.Values;
        public Belief Get(string key) => key != null && beliefs.TryGetValue(key, out var b) ? b : null;
        public Belief Get(string subject, ClaimPredicate p, string obj) => Get(Claim.BeliefKey(subject, p, obj));

        public BeliefSystem(AgentState self, RelationshipModel relationships, AgentMemoryManager memory,
                            AgentKnowledge knowledge, WorldState world, TrustConfig config, Func<float> clock,
                            ITrustCalculus calculus = null)
        {
            this.calculus = calculus ?? new SubjectiveLogicTrust();
            this.self = self;
            this.relationships = relationships;
            this.memory = memory;
            this.knowledge = knowledge;
            this.world = world;
            this.config = config;
            this.clock = clock;
        }

        private Belief GetOrCreate(string subject, ClaimPredicate p, string obj)
        {
            string key = Claim.BeliefKey(subject, p, obj);
            if (beliefs.TryGetValue(key, out var b)) return b;
            b = new Belief { key = key, subjectId = subject, predicate = p, objectId = obj ?? "",
                             opinion = Opinion.Vacuous(config.claimBaseRate) };
            beliefs[key] = b;
            return b;
        }

        // ================================================================== 1. direct evidence (my own memories)

        public void OnMemory(AgentMemory m)
        {
            if (m.tier != MemoryTier.Episodic || m.source == MemorySource.ToldBy) return;
            string item = TagValue(m, "item:"), room = TagValue(m, "room:"), task = TagValue(m, "task:");

            switch (m.eventType)
            {
                case WorldEventType.ItemPickedUp:
                    SetHolder(m.actorId, item, m);
                    SetDirect(m.actorId, ClaimPredicate.Stole, item, true, m);
                    break;
                case WorldEventType.ItemGiven:
                    SetHolder(m.targetId, item, m);
                    break;
                case WorldEventType.ItemInstalled:
                case WorldEventType.ItemDropped:
                    SetDirect(m.actorId, ClaimPredicate.Holds, item, false, m);
                    break;
                case WorldEventType.RepairCompleted:
                    SetDirect(m.actorId, ClaimPredicate.Did, task, true, m);
                    break;
                case WorldEventType.RoomEntered:
                    SetDirect(m.actorId, ClaimPredicate.WasIn, room, true, m);
                    break;
                case WorldEventType.LieDetected:
                    SetDirect(m.actorId, ClaimPredicate.Lied, "", true, m);
                    break;
                case WorldEventType.PromiseBroken:
                    SetDirect(m.actorId, ClaimPredicate.Broke, m.relatedPromiseId, true, m);
                    break;
                case WorldEventType.PromiseCreated:
                    SetDirect(m.actorId, ClaimPredicate.Promised, m.relatedPromiseId, true, m);
                    break;
            }
        }

        /// <summary>I see the item lying in a room: nobody holds it right now.</summary>
        public void ObserveItemLying(string item, AgentMemory m)
        {
            foreach (var b in beliefs.Values.Where(b => b.predicate == ClaimPredicate.Holds && b.objectId == item).ToList())
                SetDirect(b.subjectId, ClaimPredicate.Holds, item, false, m);
        }

        /// <summary>Only one character holds an item: seeing the new holder also tells me the others don't.</summary>
        private void SetHolder(string holder, string item, AgentMemory m)
        {
            if (string.IsNullOrEmpty(holder) || string.IsNullOrEmpty(item)) return;
            foreach (var other in beliefs.Values.Where(b => b.predicate == ClaimPredicate.Holds && b.objectId == item && b.subjectId != holder).ToList())
                SetDirect(other.subjectId, ClaimPredicate.Holds, item, false, m);
            SetDirect(holder, ClaimPredicate.Holds, item, true, m);
        }

        /// <summary>Direct observation REPLACES the opinion: these facts change over time and I just saw the current state.</summary>
        private void SetDirect(string subject, ClaimPredicate p, string obj, bool positive, AgentMemory m)
        {
            if (string.IsNullOrEmpty(subject)) return;
            if (Claim.TakesObject(p) && string.IsNullOrEmpty(obj)) return;
            var b = GetOrCreate(subject, p, obj);
            float before = b.Expectation;
            float v = config.eyewitnessBelief;
            b.opinion = positive ? new Opinion(v, 0f, 1f - v, config.claimBaseRate) : new Opinion(0f, v, 1f - v, config.claimBaseRate);
            b.fromDirectEvidence = true;
            b.publicKnowledge = m.source == MemorySource.Public || m.isPublic;
            b.lastUpdated = m.gameTime;
            AddUnique(b.sourceMemoryIds, m.memoryId);
            AddUnique(b.supportingEvidence, m.relatedEventId);
            AddUnique(b.originIds, SelfId);
            b.primaryChain = new List<string> { SelfId };
            b.originEvidenceEventId = m.relatedEventId;
            if (b.Expectation >= config.adoptionThreshold) b.adopted = true;
            Raise(b, "direct", before, null, false, false);
        }

        // ================================================================== 2. claims from others

        /// <summary>Integrates a claim delivered by the engine (listener) or overheard (witness in the same room).</summary>
        public string Integrate(Claim claim, bool overheard, string shareEventId)
        {
            if (claim == null || claim.speakerId == SelfId) return "ignored_self";
            if (claim.subjectId == SelfId) return IntegrateAboutMe(claim, shareEventId);

            var existing = Get(claim.Key);
            float before = existing?.Expectation ?? config.claimBaseRate;
            bool verified = claim.evidencePresented && !string.IsNullOrEmpty(claim.originEvidenceEventId);

            Opinion incoming;
            if (verified)
            {
                // The engine validated the shown evidence before delivery: it is as good as seeing it myself.
                float v = config.verifiedEvidenceBelief;
                incoming = new Opinion(v, 0f, 1f - v, config.claimBaseRate);
                knowledge.RegisterLearnedFromClaim(claim.originEvidenceEventId);
                relationships.AddEvidence(claim.speakerId, config.verifiedEvidenceShared, 0f, "verified_evidence",
                                          shareEventId, null, claim.claimId);
            }
            else
            {
                incoming = calculus.Discount(relationships.Trust(claim.speakerId), claim.assertedOpinion);
                if (overheard)
                {
                    float r = config.overhearReliability;
                    incoming = calculus.Discount(new Opinion(r, 0f, 1f - r), incoming);
                }
            }

            // ThinkThrice-style check against what I saw myself (verified evidence wins over my possibly stale view).
            if (!verified && ContradictsDirectEvidence(claim, out var contradictedBy))
            {
                var b = GetOrCreate(claim.subjectId, claim.predicate, claim.objectId);
                AddUnique(b.contradictingEvidence, claim.claimId);
                relationships.AddEvidence(claim.speakerId, 0f, config.lieSuspicionWeight, "claim_contradicted",
                                          shareEventId, contradictedBy?.sourceMemoryIds.LastOrDefault(), claim.claimId);
                Remember(claim, shareEventId, $"{Name(claim.speakerId)} claimed {Text(claim)}, but I know that's not true.", 0.7f, 0.3f);
                Raise(b, "rejected", before, claim, overheard, false);
                return "rejected";
            }

            var belief = GetOrCreate(claim.subjectId, claim.predicate, claim.objectId);
            string origin = verified ? claim.speakerId : claim.OriginId;
            string op;
            bool hasSources = belief.originIds.Count > 0;

            if (belief.originIds.Contains(origin))
            {
                // Same origin = not independent. Fusing would double count; keep the more certain version.
                if (incoming.u < belief.opinion.u) { belief.opinion = incoming; op = "replaced"; UseChain(belief, claim); }
                else op = "ignored_dependent";
            }
            else if (!hasSources)
            {
                belief.opinion = incoming; op = "added"; UseChain(belief, claim);
            }
            else
            {
                if (incoming.u <= belief.opinion.u) UseChain(belief, claim);
                belief.opinion = calculus.Fuse(belief.opinion, incoming); op = "fused";
            }

            AddUnique(belief.originIds, origin);
            AddUnique(belief.sourceClaimIds, claim.claimId);
            if (!string.IsNullOrEmpty(claim.originEvidenceEventId)) AddUnique(belief.supportingEvidence, claim.originEvidenceEventId);
            belief.lastUpdated = clock();

            bool adoptedNow = !belief.adopted && belief.Expectation >= config.adoptionThreshold;
            if (adoptedNow)
            {
                belief.adopted = true;
                string via = belief.primaryChain.Count > 1 ? $" (source: {ClaimText.Chain(belief.primaryChain, world)})" : "";
                Remember(claim, shareEventId,
                         $"{Name(claim.speakerId)} {(verified ? "showed me proof that" : "told me that")} {Text(claim)}{via}.",
                         0.65f, -0.2f);
                ApplyAdoptedEffects(claim, belief);
            }
            Raise(belief, op, before, claim, overheard, adoptedNow);
            return op;
        }

        /// <summary>Claims about me: I know my own actions, so false accusations cost the speaker trust.</summary>
        private string IntegrateAboutMe(Claim claim, string shareEventId)
        {
            bool? truth = SelfKnowledge(claim);
            var b = GetOrCreate(claim.subjectId, claim.predicate, claim.objectId);
            if (truth == false)
            {
                AddUnique(b.contradictingEvidence, claim.claimId);
                relationships.AddEvidence(claim.speakerId, 0f, config.lieSuspicionWeight, "false_claim_about_me", shareEventId, null, claim.claimId);
                if (IsAccusation(claim.predicate))
                    relationships.AddEvidence(claim.speakerId, 0f, config.accusedMeFalsely, "accused_me_falsely", shareEventId, null, claim.claimId);
                Remember(claim, shareEventId, $"{Name(claim.speakerId)} says {Text(claim)}. That's a lie.", 0.8f, -0.6f);
            }
            else
            {
                Remember(claim, shareEventId, $"{Name(claim.speakerId)} knows that {Text(claim)}.", 0.6f, IsAccusation(claim.predicate) ? -0.4f : 0f);
            }
            Raise(b, "about_me", b.Expectation, claim, false, false);
            return "about_me";
        }

        private bool? SelfKnowledge(Claim c)
        {
            switch (c.predicate)
            {
                case ClaimPredicate.Holds: return world.HasItem(SelfId, c.objectId); // I know my own pockets
                case ClaimPredicate.IsSaboteur: return self.IsSaboteur;
                case ClaimPredicate.Stole:
                    return memory.All.Any(m => m.actorId == SelfId && m.eventType == WorldEventType.ItemPickedUp && m.tags.Contains(MemoryTags.Item(c.objectId)));
                case ClaimPredicate.Did:
                    return memory.All.Any(m => m.actorId == SelfId && m.eventType == WorldEventType.RepairCompleted && m.tags.Contains(MemoryTags.Task(c.objectId)));
                default: return null; // e.g. WasIn: I don't log my own movements
            }
        }

        private static bool IsAccusation(ClaimPredicate p) =>
            p == ClaimPredicate.Stole || p == ClaimPredicate.IsSaboteur || p == ClaimPredicate.Lied || p == ClaimPredicate.Broke;

        private bool ContradictsDirectEvidence(Claim claim, out Belief contradictedBy)
        {
            contradictedBy = null;
            var same = Get(claim.Key);
            if (same != null && same.fromDirectEvidence && same.Expectation < config.contradictionExpectation &&
                same.opinion.u < config.contradictionMaxUncertainty)
            {
                contradictedBy = same;
                return true;
            }
            if (claim.predicate == ClaimPredicate.Holds)
            {
                // I saw someone else holding it, and items have exactly one holder.
                contradictedBy = beliefs.Values.FirstOrDefault(b => b.predicate == ClaimPredicate.Holds && b.objectId == claim.objectId &&
                                                                    b.subjectId != claim.subjectId && b.fromDirectEvidence &&
                                                                    b.Expectation > 1f - config.contradictionExpectation &&
                                                                    b.opinion.u < config.contradictionMaxUncertainty);
                return contradictedBy != null;
            }
            return false;
        }

        /// <summary>Hearsay changes how I see people too: tempered likelihood ratios (LR^E) and partial trust evidence.</summary>
        private void ApplyAdoptedEffects(Claim c, Belief b)
        {
            float w = b.Expectation;
            string cause = "adopted_claim";
            switch (c.predicate)
            {
                case ClaimPredicate.IsSaboteur:
                    relationships.AddSuspicionEvidence(c.subjectId, SuspicionEvidence.ReportedAsSaboteur, w, cause, null, null, c.claimId);
                    break;
                case ClaimPredicate.Stole:
                    relationships.AddSuspicionEvidence(c.subjectId, SuspicionEvidence.ReportedThief, w, cause, null, null, c.claimId);
                    break;
                case ClaimPredicate.Lied:
                    relationships.AddSuspicionEvidence(c.subjectId, SuspicionEvidence.ReportedLiar, w, cause, null, null, c.claimId);
                    relationships.AddEvidence(c.subjectId, 0f, config.caughtLying * config.hearsayFactor * w, cause, null, null, c.claimId);
                    break;
                case ClaimPredicate.Broke:
                    relationships.AddEvidence(c.subjectId, 0f, config.witnessedBetrayalOfOther * config.hearsayFactor * w, cause, null, null, c.claimId);
                    break;
                case ClaimPredicate.Did:
                    relationships.AddEvidence(c.subjectId, config.completedRepair * config.hearsayFactor * w, 0f, cause, null, null, c.claimId);
                    break;
            }
        }

        // ================================================================== 3. what to tell others (gossip)

        /// <summary>My most talk-worthy belief about a third party that I haven't told this listener yet.</summary>
        public Belief NextToShare(string listenerId)
        {
            return beliefs.Values
                .Where(b => b.subjectId != SelfId && b.subjectId != listenerId && !b.publicKnowledge &&
                            !b.sharedWith.Contains(listenerId) && b.Expectation >= config.gossipMinExpectation &&
                            (b.fromDirectEvidence || b.contradictingEvidence.Count == 0))
                .Select(b => (belief: b, salience: Salience[b.predicate] * b.Expectation))
                .Where(x => x.salience >= config.gossipMinSalience)
                .OrderByDescending(x => x.salience).ThenBy(x => x.belief.key, StringComparer.Ordinal)
                .Select(x => x.belief).FirstOrDefault();
        }

        /// <summary>Packages a belief as a claim (my opinion + provenance). The engine appends me as speaker.</summary>
        public Claim MakeClaim(Belief b)
        {
            return new Claim
            {
                subjectId = b.subjectId, predicate = b.predicate, objectId = b.objectId,
                speakerId = SelfId,
                provenance = new List<string>(b.primaryChain),
                assertedOpinion = b.opinion,
                statedConfidence = b.Expectation,
                originEvidenceEventId = b.fromDirectEvidence ? b.originEvidenceEventId : null,
                evidencePresented = false,
            };
        }

        // ================================================================== helpers

        private void UseChain(Belief b, Claim c) => b.primaryChain = new List<string>(c.provenance);

        private void Remember(Claim c, string eventId, string description, float importance, float emotion)
        {
            var m = new AgentMemory
            {
                gameTime = clock(),
                eventType = WorldEventType.ClaimShared,
                actorId = c.speakerId,
                targetId = c.subjectId,
                description = description,
                source = MemorySource.ToldBy,
                sourceCharacterId = c.speakerId,
                confidence = Get(c.Key)?.Expectation ?? 0f,
                importance = importance,
                emotionalImpact = emotion,
                relatedEventId = eventId,
            };
            m.tags.Add(MemoryTags.Char(c.speakerId));
            m.tags.Add(MemoryTags.Char(c.subjectId));
            string objTag = ObjectTag(c.predicate, c.objectId);
            if (objTag != null) m.tags.Add(objTag);
            m.tags.Add("claim:" + c.claimId);
            m.tags.Add(MemoryTags.Event(WorldEventType.ClaimShared));
            memory.Add(m);
        }

        public static string ObjectTag(ClaimPredicate p, string obj)
        {
            if (string.IsNullOrEmpty(obj)) return null;
            switch (p)
            {
                case ClaimPredicate.Stole:
                case ClaimPredicate.Holds: return MemoryTags.Item(obj);
                case ClaimPredicate.WasIn: return MemoryTags.Room(obj);
                case ClaimPredicate.Did: return MemoryTags.Task(obj);
                case ClaimPredicate.Broke:
                case ClaimPredicate.Promised: return MemoryTags.Promise(obj);
            }
            return null;
        }

        private void Raise(Belief b, string op, float before, Claim c, bool overheard, bool adoptedNow)
        {
            Updated?.Invoke(new BeliefUpdate
            {
                gameTime = clock(), agentId = SelfId, key = b.key, text = Text(b), op = op,
                before = before, after = b.Expectation, uncertainty = b.opinion.u,
                claimId = c?.claimId, speakerId = c?.speakerId,
                chain = c != null ? string.Join(">", c.provenance) : SelfId,
                overheard = overheard, adoptedNow = adoptedNow
            });
        }

        public string Text(Belief b) => ClaimText.Describe(b.predicate, b.subjectId, b.objectId, world);
        private string Text(Claim c) => ClaimText.Describe(c, world);
        private string Name(string id) => ClaimText.Name(id, world);

        private static string TagValue(AgentMemory m, string prefix) =>
            m.tags.FirstOrDefault(t => t.StartsWith(prefix))?.Substring(prefix.Length);

        private static void AddUnique(List<string> list, string value)
        {
            if (!string.IsNullOrEmpty(value) && !list.Contains(value)) list.Add(value);
        }
    }
}

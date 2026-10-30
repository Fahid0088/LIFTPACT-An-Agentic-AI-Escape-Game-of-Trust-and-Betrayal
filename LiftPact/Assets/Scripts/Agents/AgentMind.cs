using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Agents
{
    /// <summary>
    /// Everything an NPC knows and feels, as plain C# (no Unity scene needed, so tests use the exact same wiring):
    ///   WorldEvent → witness gate (AgentPerception) → own memory → direct beliefs + trust/suspicion rules
    ///   ClaimShared → listener integrates / bystanders overhear → beliefs (discounted, verified, fused)
    /// AgentController (MonoBehaviour) owns one AgentMind and adds Unity-side behaviour + logging.
    /// </summary>
    public class AgentMind
    {
        public AgentState State { get; }
        public string AgentId => State.AgentId;
        public AgentMemoryManager Memory { get; }
        public MemoryRetriever Retriever { get; }
        public AgentKnowledge Knowledge { get; }
        public RelationshipModel Relationships { get; }
        public BeliefSystem Beliefs { get; }
        public TrustConfig TrustConfig { get; }
        /// <summary>Where things and people are, as far as this agent knows (for planning).</summary>
        public SituationKnowledge Situation { get; } = new SituationKnowledge();
        /// <summary>Mechanism implementations for this round (full VOW unless an ablation runs).</summary>
        public AblationProfile Ablations { get; }
        /// <summary>Read access to claims I may have heard (text and provenance only).</summary>
        public IClaimLookup Claims => claims;

        private readonly AgentPerception perception;
        private readonly IClaimLookup claims;
        private readonly WorldState world;
        private readonly Func<float> clock;

        public AgentMind(AgentState state, WorldState world, IClaimLookup claims, MemoryConfig memoryConfig,
                         TrustConfig trustConfig, Func<float> clock, AblationProfile ablations = null)
        {
            State = state;
            this.claims = claims;
            this.world = world;
            this.clock = clock;
            TrustConfig = trustConfig;
            Ablations = ablations ?? AblationProfile.Full;
            Memory = new AgentMemoryManager(state.AgentId, memoryConfig);
            Knowledge = new AgentKnowledge(Memory);
            Retriever = new MemoryRetriever(Memory, RelationshipStrength, clock, Ablations.memoryHorizon);
            perception = new AgentPerception(state, world, Memory, claims, Ablations.perception);
            Relationships = new RelationshipModel(state, trustConfig, clock, Ablations.trust);
            Beliefs = new BeliefSystem(state, Relationships, Memory, Knowledge, world, trustConfig, clock, Ablations.trust);

            Memory.MemoryAdded += OnMemoryAdded;
        }

        /// <summary>Feed every published WorldEvent here.</summary>
        public void HandleEvent(WorldEvent e)
        {
            perception.Perceive(e); // witness-gated memory (and, through MemoryAdded, direct beliefs + trust)

            // Claims: the listener integrates; others in the room overhear (weaker). Nobody else learns anything.
            if (e.type != WorldEventType.ClaimShared || e.actorId == AgentId) return;
            var claim = claims?.GetClaim(e.claimId);
            if (claim == null) return;
            if (e.targetId == AgentId) Beliefs.Integrate(claim, overheard: false, e.eventId);
            else if (Ablations.perception.Overhears(e, AgentId)) Beliefs.Integrate(claim, overheard: true, e.eventId);
        }

        private void OnMemoryAdded(AgentMemory m, ConsolidationOp op)
        {
            if (op == ConsolidationOp.Noop) return;
            Beliefs.OnMemory(m);
            Relationships.ApplyMemory(m);
            Situation.FromMemory(m);
        }

        /// <summary>
        /// What I can see right now in my room: who is here and which items are lying around (legitimate perception,
        /// not omniscience). An item turning up where I didn't expect it — when I knew who had it — is suspicious.
        /// </summary>
        public void ObserveRoom(string roomId, IEnumerable<WorldState.ItemRecord> lyingHere, IEnumerable<string> peopleHere)
        {
            if (roomId == null) return;
            float now = clock();
            Situation.Visited(roomId, now);
            foreach (var p in peopleHere) Situation.Saw(p, roomId, now);

            var seen = new HashSet<string>();
            foreach (var item in lyingHere)
            {
                seen.Add(item.itemId);
                var known = Situation.Item(item.itemId);
                if (known != null && known.roomId == roomId && known.holderId == null) continue; // nothing new

                string prevHolder = known?.holderId;
                string place = RoomZone.DisplayNameOf(roomId) ?? roomId;
                bool suspicious = prevHolder != null && prevHolder != AgentId;
                var m = new AgentMemory
                {
                    gameTime = now, eventType = WorldEventType.ItemSeen, source = MemorySource.Witnessed, confidence = 1f,
                    actorId = suspicious ? prevHolder : null,
                    importance = suspicious ? 0.75f : 0.4f,
                    emotionalImpact = suspicious ? -0.3f : 0f,
                    description = suspicious
                        ? $"The {item.displayName} was lying in the {place}, but {ClaimText.Name(prevHolder, world)} had it. Hidden?"
                        : $"I saw the {item.displayName} in the {place}.",
                };
                m.tags.Add(MemoryTags.Item(item.itemId));
                m.tags.Add(MemoryTags.Room(roomId));
                m.tags.Add(MemoryTags.Event(WorldEventType.ItemSeen));
                if (suspicious) m.tags.Add(MemoryTags.Char(prevHolder));
                Memory.Add(m);

                Situation.SetItem(item.itemId, null, roomId, false, now, "seen");
                Beliefs.ObserveItemLying(item.itemId, m);
                if (suspicious)
                    Relationships.AddSuspicionEvidence(prevHolder, SuspicionEvidence.ItemHidden, 1f, "item_turned_up", null, m.memoryId);
            }

            // Items I expected here but which are gone: I no longer know where they are.
            foreach (var fact in Situation.Items.Where(f => f.roomId == roomId && f.holderId == null && !f.installed && !seen.Contains(f.itemId)).ToList())
                Situation.SetItem(fact.itemId, null, null, false, now, "missing");
        }

        /// <summary>Adopted second-hand beliefs about who holds what also update the picture.</summary>
        public void RefreshFromBeliefs()
        {
            foreach (var b in Beliefs.All.Where(b => b.predicate == ClaimPredicate.Holds && b.adopted && !b.fromDirectEvidence && b.Expectation >= TrustConfig.adoptionThreshold))
            {
                var known = Situation.Item(b.objectId);
                if (known == null || known.time < b.lastUpdated) Situation.SetItem(b.objectId, b.subjectId, null, false, b.lastUpdated, "told");
            }
        }

        /// <summary>
        /// Should I accept this pact? Phase-4 rule: I accept from people I don't distrust and don't suspect.
        /// Phase 5 replaces this with the utility model (Nash bargaining / Trust Game).
        /// </summary>
        public bool ConsiderPromise(PromiseRecord p, out string reason)
        {
            float trust = Relationships.Trust(p.promisorId).Expectation;
            float suspicion = Relationships.Suspicion(p.promisorId);
            if (trust < TrustConfig.acceptPromiseMinTrust) { reason = $"doesn't trust you enough (E {trust:0.00})"; return false; }
            if (suspicion > TrustConfig.acceptPromiseMaxSuspicion) { reason = $"suspects you ({suspicion:0}%)"; return false; }
            reason = "accepted";
            return true;
        }

        /// <summary>How much a character matters to this agent, 0..1: strong trust or distrust, or high suspicion.</summary>
        private float RelationshipStrength(string characterId)
        {
            if (characterId == AgentId || characterId == State.Profile.bondedCharacterId) return 1f;
            if (Relationships == null) return 0f;
            float strength = Mathf.Max(Mathf.Abs(Relationships.TrustScore(characterId)) / 100f,
                                       Relationships.Suspicion(characterId) / 100f);
            if (characterId == CharacterIdentity.PlayerId) strength = Mathf.Max(strength, 0.6f); // the player is always socially central
            return Mathf.Clamp01(strength);
        }
    }
}

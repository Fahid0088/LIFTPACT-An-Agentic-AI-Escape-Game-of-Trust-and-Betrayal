using System;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Beliefs;
using LiftPact.World;

namespace LiftPact.Agents.Memory
{
    /// <summary>
    /// Turns WorldEvents into this agent's own memories — but ONLY events it witnessed (same room) or that were
    /// public. This witness gate is VOW Mechanism 2: NPCs cannot know what they did not see or were not told.
    /// The gate is a strategy (IPerceptionGate) so the C-M2 ablation can swap in global perception.
    /// Descriptions are written from the agent's perspective ("I saw You give the Elevator Fuse to Kade Mercer").
    /// </summary>
    public class AgentPerception
    {
        private readonly AgentState self;
        private readonly WorldState world;
        private readonly AgentMemoryManager memory;
        private readonly InsightRules insights;
        private readonly IClaimLookup claims;
        private readonly IPerceptionGate gate;

        public AgentPerception(AgentState self, WorldState world, AgentMemoryManager memory, IClaimLookup claims = null,
                               IPerceptionGate gate = null)
        {
            this.self = self;
            this.world = world;
            this.memory = memory;
            this.claims = claims;
            this.gate = gate ?? new WitnessGate();
            insights = new InsightRules(self.AgentId, world, memory);
        }

        private string SelfId => self.AgentId;
        private string BondedId => self.Profile.bondedCharacterId;

        /// <summary>Called for every published WorldEvent. Returns the memory created, or null if not perceived.</summary>
        public AgentMemory Perceive(WorldEvent e)
        {
            if (!gate.Perceives(e, SelfId, out bool witnessed)) return null;   // the knowledge boundary
            if (e.type == WorldEventType.RoundStarted) return null;
            if (e.type == WorldEventType.RoomEntered && !ShouldRememberRoomEntry(e)) return null;

            var m = new AgentMemory
            {
                gameTime = e.gameTime,
                eventType = e.type,
                actorId = e.actorId,
                targetId = e.targetId,
                source = witnessed ? MemorySource.Witnessed : MemorySource.Public,
                confidence = witnessed ? 1f : 0.9f,
                isPublic = e.isPublic,
                relatedEventId = e.eventId,
                witnesses = e.witnesses?.ToList() ?? new System.Collections.Generic.List<string>(),
            };
            m.description = Describe(e, witnessed);
            m.importance = Importance(e);
            m.emotionalImpact = EmotionalImpact(e);
            if (!string.IsNullOrEmpty(e.itemId) && world.GetItem(e.itemId)?.isEvidence == true) m.relatedEvidenceId = e.itemId;
            if (!string.IsNullOrEmpty(e.promiseId)) m.relatedPromiseId = e.promiseId;
            AddTags(m, e);
            SetFact(m, e);

            var stored = memory.Add(m);
            if (stored == m) insights.Evaluate(m);
            return stored;
        }

        // ------------------------------------------------------------------ policy

        private bool ShouldRememberRoomEntry(WorldEvent e)
        {
            if (e.actorId == SelfId) return false; // I know where I am
            if (!string.IsNullOrEmpty(BondedId) && e.actorId == BondedId) return true;
            return memory.Config.watchedRooms.Contains(e.roomId);
        }

        private float Importance(WorldEvent e)
        {
            var cfg = memory.Config;
            float v = cfg.GetImportance(e.type);
            if (Involves(e, SelfId) || (!string.IsNullOrEmpty(BondedId) && Involves(e, BondedId))) v += cfg.involvementBonus;
            if (TouchesObjective(e)) v += cfg.objectiveBonus;
            if (e.type == WorldEventType.ClaimShared && claims?.GetClaim(e.claimId)?.subjectId == SelfId) v += 0.3f; // gossip about me
            return Mathf.Clamp01(v);
        }

        private float EmotionalImpact(WorldEvent e)
        {
            float valence = e.type switch
            {
                WorldEventType.ItemGiven => 0.5f,
                WorldEventType.PromiseFulfilled => 0.6f,
                WorldEventType.PromiseBroken => -0.9f,
                WorldEventType.LieDetected => -0.6f,
                WorldEventType.NPCAccused => -0.6f,
                WorldEventType.RepairCompleted => 0.3f,
                WorldEventType.ElevatorOperational => 0.5f,
                _ => 0f
            };

            // Someone else grabbing the item my private objective needs feels bad.
            if ((e.type == WorldEventType.ItemPickedUp || e.type == WorldEventType.ItemGiven) && e.actorId != SelfId &&
                self.PrivateObjective != null && self.PrivateObjective.predicate == ObjectivePredicate.HoldItemAtEnd &&
                e.itemId == self.PrivateObjective.itemId && e.targetId != SelfId)
                return -0.4f;

            if (e.targetId == SelfId) return valence;                               // it happened to me
            if (!string.IsNullOrEmpty(BondedId) && e.targetId == BondedId) return valence * 0.7f;
            if (e.type == WorldEventType.RepairCompleted || e.type == WorldEventType.ElevatorOperational) return valence;
            return 0f;
        }

        private bool TouchesObjective(WorldEvent e)
        {
            var o = self.PrivateObjective;
            if (o == null) return false;
            return (!string.IsNullOrEmpty(o.itemId) && e.itemId == o.itemId) ||
                   (!string.IsNullOrEmpty(o.taskId) && e.targetId == o.taskId) ||
                   (!string.IsNullOrEmpty(o.characterId) && Involves(e, o.characterId));
        }

        private static bool Involves(WorldEvent e, string id) => e.actorId == id || e.targetId == id;

        // ------------------------------------------------------------------ tags + facts

        private void AddTags(AgentMemory m, WorldEvent e)
        {
            var characters = world.AllCharacters.ToList();
            if (!string.IsNullOrEmpty(e.actorId)) m.tags.Add(MemoryTags.Char(e.actorId));
            if (!string.IsNullOrEmpty(e.targetId))
            {
                if (characters.Contains(e.targetId)) m.tags.Add(MemoryTags.Char(e.targetId));
                else if (e.type == WorldEventType.DoorUnlocked || e.type == WorldEventType.DoorUnlockFailed) m.tags.Add(MemoryTags.Door(e.targetId));
                else m.tags.Add(MemoryTags.Task(e.targetId)); // repair stations / tasks
            }
            if (!string.IsNullOrEmpty(e.itemId)) m.tags.Add(MemoryTags.Item(e.itemId));
            if (!string.IsNullOrEmpty(e.roomId)) m.tags.Add(MemoryTags.Room(e.roomId));
            m.tags.Add(MemoryTags.Event(e.type));
            if (!string.IsNullOrEmpty(e.promiseId)) m.tags.Add(MemoryTags.Promise(e.promiseId));

            var claim = e.type == WorldEventType.ClaimShared ? claims?.GetClaim(e.claimId) : null;
            if (claim != null)
            {
                string subjectTag = MemoryTags.Char(claim.subjectId);
                if (!m.tags.Contains(subjectTag)) m.tags.Add(subjectTag);
                string objectTag = BeliefSystem.ObjectTag(claim.predicate, claim.objectId);
                if (objectTag != null && !m.tags.Contains(objectTag)) m.tags.Add(objectTag);
                m.tags.Add("claim:" + claim.claimId);
            }
        }

        /// <summary>Facts that can go stale get a consolidation key (who holds an item, where someone is...).</summary>
        private static void SetFact(AgentMemory m, WorldEvent e)
        {
            switch (e.type)
            {
                case WorldEventType.ItemPickedUp:
                    m.factKey = "holder:" + e.itemId; m.factValue = e.actorId; break;
                case WorldEventType.ItemGiven:
                    m.factKey = "holder:" + e.itemId; m.factValue = e.targetId; break;
                case WorldEventType.ItemDropped:
                    m.factKey = "holder:" + e.itemId; m.factValue = "room:" + e.roomId; break;
                case WorldEventType.ItemInstalled:
                    m.factKey = "holder:" + e.itemId; m.factValue = "installed:" + e.targetId; break;
                case WorldEventType.DoorUnlocked:
                    m.factKey = "door:" + e.targetId; m.factValue = "unlocked"; break;
                case WorldEventType.RoomEntered:
                    m.factKey = "location:" + e.actorId; m.factValue = e.roomId; break;
            }
        }

        // ------------------------------------------------------------------ first-person descriptions

        private string Describe(WorldEvent e, bool witnessed)
        {
            string itemName = world.GetItem(e.itemId)?.displayName ?? e.itemId;
            string room = RoomZone.DisplayNameOf(e.roomId) ?? e.roomId;
            string target = e.targetId == SelfId ? "me" : world.GetDisplayName(e.targetId);

            if (!string.IsNullOrEmpty(e.promiseId))
            {
                // Promise events carry the commitment in plain words in e.detail.
                string a = e.actorId == SelfId ? "I" : ClaimText.Name(e.actorId, world);
                string t = e.targetId == SelfId ? "me" : ClaimText.Name(e.targetId, world);
                switch (e.type)
                {
                    case WorldEventType.PromiseCreated: return $"{a} promised {t} to {e.detail}.";
                    case WorldEventType.PromiseFulfilled: return $"{a} kept the promise to {t}: {e.detail}.";
                    case WorldEventType.PromiseBroken: return $"{a} broke the promise to {t}: {e.detail}.";
                    case WorldEventType.PromiseImpossible: return $"The promise {a} made to {t} can't be kept any more: {e.detail}.";
                    case WorldEventType.PromiseExpired: return $"{a} never did what was promised to {t}: {e.detail}.";
                    case WorldEventType.PromiseCancelled: return $"The deal between {a} and {t} is off: {e.detail}.";
                }
            }

            if (e.type == WorldEventType.ClaimShared)
            {
                var claim = claims?.GetClaim(e.claimId);
                string text = claim != null ? claims.Describe(claim) : "something";
                string speaker = ClaimText.Name(e.actorId, world), listener = ClaimText.Name(e.targetId, world);
                if (e.actorId == SelfId) return $"I told {listener}: {text}.";
                if (e.targetId == SelfId) return $"{speaker} told me: {text}.";
                return $"I overheard {speaker} telling {listener}: {text}.";
            }

            switch (e.type)
            {
                case WorldEventType.ItemPickedUp:
                    return Phrase(e, witnessed, $"pick up the {itemName} in the {room}", $"picked up the {itemName} in the {room}");
                case WorldEventType.ItemGiven:
                    return Phrase(e, witnessed, $"give the {itemName} to {target}", $"gave the {itemName} to {target}");
                case WorldEventType.ItemDropped:
                    return Phrase(e, witnessed, $"drop the {itemName} in the {room}", $"dropped the {itemName} in the {room}");
                case WorldEventType.ItemInstalled:
                    return Phrase(e, witnessed, $"install the {itemName}", $"installed the {itemName}");
                case WorldEventType.EvidenceDiscovered:
                    return Phrase(e, witnessed, $"find evidence: the {itemName}", $"found evidence: the {itemName}");
                case WorldEventType.DoorUnlocked:
                    return Phrase(e, witnessed, $"unlock the {DoorName(e.targetId)}", $"unlocked the {DoorName(e.targetId)}");
                case WorldEventType.DoorUnlockFailed:
                    return Phrase(e, witnessed, $"try the locked {DoorName(e.targetId)}", $"tried the locked {DoorName(e.targetId)}");
                case WorldEventType.RoomEntered:
                    return Phrase(e, witnessed, $"go into the {room}", $"went into the {room}");
                case WorldEventType.ElevatorOperational:
                    return "The elevator is running again. Only three of us can leave.";
                case WorldEventType.VoteCast:
                    return $"{(e.actorId == SelfId ? "I" : ClaimText.Name(e.actorId, world))} voted {e.detail ?? "?"} for {(e.targetId == SelfId ? "me" : ClaimText.Name(e.targetId, world))}.";
                default:
                    // Engine description, rewritten so my own name becomes "I".
                    string text = e.description ?? e.type.ToString();
                    string mine = world.GetDisplayName(SelfId);
                    return string.IsNullOrEmpty(mine) ? text : text.Replace(mine, "I");
            }
        }

        /// <summary>"I picked up..." / "I saw Marco pick up..." / "Marco picked up..." (heard publicly).</summary>
        private string Phrase(WorldEvent e, bool witnessed, string baseForm, string pastForm)
        {
            if (e.actorId == SelfId) return $"I {pastForm}.";
            string actor = world.GetDisplayName(e.actorId) ?? "Someone";
            return witnessed ? $"I saw {actor} {baseForm}." : $"{actor} {pastForm}.";
        }

        private string DoorName(string doorId) => world.GetDoor(doorId)?.displayName ?? doorId;
    }

    /// <summary>
    /// Deterministic tier-2 insights (an LLM may later reword them, never change the facts):
    ///  - helpful:X   X gave me / my bonded character an item, or completed a repair, at least twice
    ///  - unreliable:X   X broke a promise or was caught lying (events produced in Phases 3-4)
    ///  - hoarding:X  X picked up two or more different key items
    /// </summary>
    public class InsightRules
    {
        private readonly string selfId;
        private readonly WorldState world;
        private readonly AgentMemoryManager memory;

        public InsightRules(string selfId, WorldState world, AgentMemoryManager memory)
        {
            this.selfId = selfId;
            this.world = world;
            this.memory = memory;
        }

        public void Evaluate(AgentMemory latest)
        {
            string x = latest.actorId;
            if (string.IsNullOrEmpty(x) || x == selfId) return;
            string name = world.GetDisplayName(x);

            var helps = memory.All.Where(m => m.tier == MemoryTier.Episodic && m.actorId == x &&
                                              ((m.eventType == WorldEventType.ItemGiven && m.targetId == selfId) ||
                                               m.eventType == WorldEventType.RepairCompleted)).ToList();
            if (helps.Count >= 2 && helps.Contains(latest))
                memory.UpsertInsight("helpful:" + x, $"{name} has helped more than once ({helps.Count} times).", x, 0.7f,
                                     latest.gameTime, helps, "insight:helpful");

            var betrayals = memory.All.Where(m => m.tier == MemoryTier.Episodic && m.actorId == x &&
                                                  (m.eventType == WorldEventType.PromiseBroken || m.eventType == WorldEventType.LieDetected)).ToList();
            if (betrayals.Count >= 1 && betrayals.Contains(latest))
                memory.UpsertInsight("unreliable:" + x, $"{name} cannot be trusted: broke their word or lied.", x, 0.85f,
                                     latest.gameTime, betrayals, "insight:unreliable");

            var pickups = memory.All.Where(m => m.tier == MemoryTier.Episodic && m.actorId == x &&
                                                m.eventType == WorldEventType.ItemPickedUp).ToList();
            int distinctItems = pickups.Select(m => m.tags.FirstOrDefault(t => t.StartsWith("item:"))).Distinct().Count();
            if (distinctItems >= 2 && pickups.Contains(latest))
                memory.UpsertInsight("hoarding:" + x, $"{name} keeps collecting key items ({distinctItems} so far).", x, 0.6f,
                                     latest.gameTime, pickups, "insight:hoarding");
        }
    }
}

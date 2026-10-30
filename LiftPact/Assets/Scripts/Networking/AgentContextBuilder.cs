using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Networking
{
    /// <summary>Per-round session facts sent with every context (who runs, under which condition and framing).</summary>
    public class LlmSession
    {
        public string sessionId = "session";
        public string runId = "";
        public string runKind = "gameplay";
        public string modelTier = "gameplay";
        public string condition = "C";
        public string promiseFraming = "verified";
    }

    /// <summary>
    /// Builds the AgentContext for ONE agent from ITS OWN mind (Epistemic Leakage Rate = 0 by construction in C):
    ///   * memories: the ones the retriever chose for this decision, kept only if AgentKnowledge.CanKnow allows them;
    ///     a memory of an event the agent did not witness (only possible under the C−M2 GlobalGate) is labelled
    ///     "global" so the backend can gate it per condition;
    ///   * beliefs, trust and suspicion: the agent's own Subjective-Logic state;
    ///   * promises: only pacts the agent is party to or saw being made; a verdict is shown only if this agent was
    ///     informed of it (PromiseSystem's observability rule), otherwise the pact still looks Active;
    ///   * observation: who and what is visible in its room right now; inventory from WorldState (its own items);
    ///   * legal actions: AgentActionValidator.LegalActions() (the LLM may only name these ids).
    /// The player is called "the player" everywhere (never "You", which the LLM would take as itself).
    /// </summary>
    public static class AgentContextBuilder
    {
        public const string Player = CharacterIdentity.PlayerId;

        public static AgentContext Build(AgentMind mind, ToolContext tools, IList<AgentActionRequest> legal,
                                         IEnumerable<string> memoryIds, IEnumerable<DialogueLine> dialogue, LlmSession session,
                                         string trigger, int maxBeliefs = 8, int maxPromises = 8, string tone = null)
        {
            var world = tools.world;
            string self = mind.AgentId;
            string room = world.GetCharacterRoom(self);
            var profile = mind.State.Profile;

            var ctx = new AgentContext
            {
                sessionId = session.sessionId, runId = session.runId ?? "", runKind = session.runKind, modelTier = session.modelTier,
                agentId = self, condition = session.condition, promiseFraming = session.promiseFraming,
                gameTime = tools.clock != null ? tools.clock() : 0f,
                room = room != null ? (RoomZone.DisplayNameOf(room) ?? room) : "",
                profile = new Profile
                {
                    agentId = self, displayName = profile.displayName,
                    role = Role(profile), speakingStyle = profile.conversationStyle ?? "",
                    loyalty = profile.loyalty, truthfulness = profile.truthfulness, riskTolerance = profile.riskTolerance,
                },
                privateObjective = mind.State.PrivateObjective != null ? mind.State.PrivateObjective.description ?? "" : "",
                isSaboteur = mind.State.IsSaboteur,
                currentGoal = Normalise(mind.State.CurrentGoal?.targetId ?? ""),
                observation = Observation(mind, world, room, trigger, tone),
            };

            foreach (var item in world.GetItemsHeldBy(self)) ctx.inventory.Add($"{item.displayName} ({item.itemId})");
            ctx.memories = Memories(mind, tools, memoryIds);
            ctx.beliefs = Beliefs(mind, maxBeliefs);
            foreach (var id in world.AllCharacters.Where(id => id != self).OrderBy(id => id, StringComparer.Ordinal))
            {
                var op = mind.Relationships.Trust(id);
                ctx.relationships.Add(new RelationshipView
                {
                    characterId = id, displayName = Name(id, world), trust = Math.Max(-100, Math.Min(100, op.TrustScore)),
                    uncertainty = Clamp01(op.u), suspicion = Math.Max(0f, Math.Min(100f, mind.Relationships.Suspicion(id))),
                });
            }
            ctx.promises = Promises(mind, tools, maxPromises);
            foreach (var a in legal) ctx.legalActions.Add(new LegalAction { id = a.legalActionId, description = Describe(a, mind, tools) });
            if (dialogue != null) ctx.recentDialogue = dialogue.Reverse().Take(6).Reverse().ToList();
            return ctx;
        }

        // ------------------------------------------------------------------ parts

        public static List<MemoryView> Memories(AgentMind mind, ToolContext tools, IEnumerable<string> ids)
        {
            var list = new List<MemoryView>();
            if (ids == null) return list;
            foreach (var id in ids)
            {
                var m = mind.Memory.Get(id);
                if (m == null || m.isArchived) continue;
                // The knowledge boundary: an event-backed memory is sent only if this agent may know that event.
                if (!string.IsNullOrEmpty(m.relatedEventId) && !mind.Knowledge.CanKnow(m.relatedEventId)) continue;
                list.Add(new MemoryView
                {
                    id = m.memoryId, text = Normalise(m.description), source = SourceOf(m, mind.AgentId, tools),
                    confidence = Clamp01(m.confidence), gameTime = m.gameTime,
                });
            }
            return list;
        }

        private static string SourceOf(AgentMemory m, string self, ToolContext tools)
        {
            if (m.source == MemorySource.ToldBy) return "told";
            if (m.source == MemorySource.Inferred) return "inferred";
            if (!string.IsNullOrEmpty(m.relatedEventId) && tools.bus != null)
            {
                var e = tools.bus.History.FirstOrDefault(x => x.eventId == m.relatedEventId);
                if (e != null && !e.isPublic && !e.witnesses.Contains(self)) return "global"; // only under the C−M2 GlobalGate
            }
            return m.source == MemorySource.Public ? "public" : "witnessed";
        }

        public static List<BeliefView> Beliefs(AgentMind mind, int max)
        {
            return mind.Beliefs.All
                .Where(b => !b.publicKnowledge && (b.adopted || b.fromDirectEvidence || b.Expectation >= 0.45f || b.contradictingEvidence.Count > 0))
                .OrderByDescending(b => b.adopted || b.fromDirectEvidence).ThenByDescending(b => Math.Abs(b.Expectation - 0.5f))
                .ThenByDescending(b => b.lastUpdated).ThenBy(b => b.key, StringComparer.Ordinal)
                .Take(max)
                .Select(b => new BeliefView
                {
                    subject = b.subjectId, predicate = b.predicate.ToString(), @object = b.objectId ?? "",
                    expectation = Clamp01(b.Expectation), uncertainty = Clamp01(b.opinion.u),
                    provenance = new List<string>(b.primaryChain),
                }).ToList();
        }

        public static List<PromiseView> Promises(AgentMind mind, ToolContext tools, int max)
        {
            var list = new List<PromiseView>();
            if (tools.promises == null) return list;
            string self = mind.AgentId;
            var world = tools.world;
            foreach (var p in tools.promises.All.Where(p => Knows(p, self)).Reverse().Take(max).Reverse())
            {
                string role = p.promisorId == self ? "promisor" : p.promiseeId == self ? "promisee" : "witness";
                // A verdict reaches only the characters the observability rule informed; to everyone else the pact
                // still looks Active.
                bool knowsVerdict = !p.IsResolved || p.informedOfVerdict.Contains(self);
                list.Add(new PromiseView
                {
                    id = p.promiseId,
                    plainText = Normalise($"{Name(p.promisorId, world)} promised {Name(p.promiseeId, world)}: {tools.promises.Plain(p)}"),
                    dsl = p.verifiability == Verifiability.Verifiable ? p.Dsl : "",
                    status = knowsVerdict ? p.status.ToString() : "Active",
                    role = role,
                    verifiability = p.verifiability == Verifiability.Verifiable ? "verifiable" : "unverifiable",
                    counterpartId = role == "promisor" ? p.promiseeId : p.promisorId,
                });
            }
            return list;
        }

        /// <summary>Party to it, or saw it being made. Open proposals are known to the two parties only.</summary>
        public static bool Knows(PromiseRecord p, string self) =>
            p.promisorId == self || p.promiseeId == self || (p.status != PromiseStatus.Proposed && p.status != PromiseStatus.Rejected && p.witnesses.Contains(self));

        private static string Observation(AgentMind mind, WorldState world, string room, string trigger, string tone)
        {
            var parts = new List<string>();
            string self = mind.AgentId;
            if (room != null)
            {
                var people = world.GetCharactersInRoom(room).Where(id => id != self).Select(id => Name(id, world)).ToList();
                string place = RoomZone.DisplayNameOf(room) ?? room;
                parts.Add(people.Count > 0 ? $"You are in the {place} with {string.Join(", ", people)}." : $"You are alone in the {place}.");
                var lying = world.AllItems.Where(i => i.holderId == null && i.installedIn == null && i.roomId == room).Select(i => i.displayName).ToList();
                if (lying.Count > 0) parts.Add($"Lying here: {string.Join(", ", lying)}.");
            }
            if (!string.IsNullOrEmpty(trigger))
            {
                if (trigger.StartsWith("conversation")) parts.Add("You are talking with the player.");
                else
                {
                    int colon = trigger.IndexOf(':');
                    parts.Add("Just now: " + Normalise(colon >= 0 ? trigger.Substring(colon + 1).Trim() : trigger));
                }
            }
            if (!string.IsNullOrEmpty(tone)) parts.Add($"The player's tone is {tone}.");
            return string.Join(" ", parts);
        }

        /// <summary>A plain description of one legal action for the model (it answers with the id).</summary>
        public static string Describe(AgentActionRequest a, AgentMind mind, ToolContext tools)
        {
            var world = tools.world;
            string Item(string id) => world.GetItem(id)?.displayName ?? id;
            switch (a.tool)
            {
                case AgentTool.MoveTo:
                    return a.roomId != null ? $"Walk to the {RoomZone.DisplayNameOf(a.roomId) ?? a.roomId}" : $"Walk over to {Name(a.targetId, world)}";
                case AgentTool.PickUp: return $"Pick up the {Item(a.itemId)}";
                case AgentTool.DropItem: return $"Put the {Item(a.itemId)} down here";
                case AgentTool.GiveItem: return $"Give the {Item(a.itemId)} to {Name(a.targetId, world)}";
                case AgentTool.RequestItem: return $"Ask {Name(a.targetId, world)} for the {Item(a.itemId)}";
                case AgentTool.ShareInformation:
                    return $"Tell {Name(a.targetId, world)} something you believe (put it in claimsMade with toCharacterId \"{a.targetId}\")";
                case AgentTool.OperateInteractable:
                {
                    var entry = tools.registry?.OperableEntry(a.targetId);
                    if (entry != null && entry.kind == WorldObjectRegistry.Door) return $"Unlock the {world.GetDoor(a.targetId)?.displayName ?? a.targetId}";
                    string prompt = null;
                    try { prompt = entry?.operable?.GetPrompt(mind.AgentId); } catch (Exception) { }
                    return $"Work on the repair '{a.targetId}'" + (string.IsNullOrEmpty(prompt) ? "" : $" ({prompt})");
                }
                case AgentTool.AcceptPromise:
                case AgentTool.RejectPromise:
                {
                    var p = tools.promises?.Get(a.promiseId);
                    string what = p != null ? Normalise($"{Name(p.promisorId, world)} offers: {tools.promises.Plain(p)}") : a.promiseId;
                    return (a.tool == AgentTool.AcceptPromise ? "Accept the pact " : "Turn down the pact ") + $"{a.promiseId} ({what})";
                }
                case AgentTool.Vote: return $"Vote {a.vote} for {Name(a.targetId, world)}";
                case AgentTool.Speak: return "Say something (write it in spokenDialogue)";
                case AgentTool.Wait: return "Wait a few seconds";
                case AgentTool.Inspect: return $"Look at {a.targetId}";
            }
            return a.tool.ToString();
        }

        // ------------------------------------------------------------------ text helpers

        public static string Name(string id, WorldState world) =>
            id == Player ? "the player" : (world.GetDisplayName(id) ?? id);

        private static readonly Regex YouWord = new Regex(@"\bYou\b");

        /// <summary>Game texts call the player "You"; to the LLM that would mean itself.</summary>
        public static string Normalise(string text) => string.IsNullOrEmpty(text) ? text ?? "" : YouWord.Replace(text, "the player");

        private static string Role(AgentProfile p)
        {
            string bio = string.IsNullOrEmpty(p.shortBio) ? "" : p.shortBio.Split('.')[0].Trim();
            string traits = p.personalityTraits != null && p.personalityTraits.Length > 0 ? string.Join(", ", p.personalityTraits) : "";
            return string.Join("; ", new[] { p.archetype.ToString().ToLowerInvariant(), bio, traits }.Where(s => !string.IsNullOrEmpty(s)));
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}

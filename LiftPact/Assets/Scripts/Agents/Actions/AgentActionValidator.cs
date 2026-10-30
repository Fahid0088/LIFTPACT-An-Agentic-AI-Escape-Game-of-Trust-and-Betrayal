using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Agents.Actions
{
    /// <summary>
    /// The engine's gatekeeper for ONE agent: every tool request is checked against WorldState before anything
    /// happens (existence, same room, possession, locks, reachability, phase, cooldowns, loops). The LLM can never
    /// bypass this. LegalActions() lists what is currently allowed — exactly what the LLM will be offered.
    /// </summary>
    public class AgentActionValidator
    {
        private readonly ToolContext ctx;
        private readonly string self;
        private readonly IAgentBody body;
        private readonly Dictionary<string, float> lastUse = new Dictionary<string, float>();
        private readonly Dictionary<string, List<float>> failures = new Dictionary<string, List<float>>();

        public AgentActionValidator(ToolContext ctx, string agentId, IAgentBody body)
        {
            this.ctx = ctx;
            self = agentId;
            this.body = body;
        }

        private WorldState World => ctx.world;
        private string MyRoom => World.GetCharacterRoom(self);
        private float Now => ctx.clock();

        public bool Validate(AgentActionRequest r, out FailureKind kind, out string reason)
        {
            kind = FailureKind.None;
            reason = null;
            if (r == null || r.agentId != self) { kind = FailureKind.InvalidAction; reason = "Request is not for this agent."; return false; }

            if (IsLooping(r)) { kind = FailureKind.Loop; reason = "Same failing action repeated; choose something else."; return false; }

            bool ok = Check(r, out kind, out reason);
            if (ok && OnCooldown(r, out float wait)) { kind = FailureKind.PreconditionFailed; reason = $"Too soon to do that again ({wait:0}s)."; ok = false; }
            return ok;
        }

        private FailureKind failKind;
        private string failReason;

        private bool Check(AgentActionRequest r, out FailureKind kind, out string reason)
        {
            failKind = FailureKind.None;
            failReason = null;
            bool ok = CheckRules(r);
            kind = failKind;
            reason = failReason;
            return ok;
        }

        private bool Fail(FailureKind k, string why)
        {
            failKind = k;
            failReason = why;
            return false;
        }

        private bool CheckRules(AgentActionRequest r)
        {
            var known = new HashSet<string>(World.AllCharacters);
            bool HereWithMe(string id) => id != null && known.Contains(id) && id != self && World.GetCharacterRoom(id) == MyRoom && MyRoom != null;

            switch (r.tool)
            {
                case AgentTool.MoveTo:
                {
                    var dest = Destination(r);
                    if (dest == null) return Fail(FailureKind.InvalidAction, "Unknown destination.");
                    if (r.roomId == null && known.Contains(r.targetId) && World.GetCharacterRoom(r.targetId) != MyRoom)
                        return Fail(FailureKind.PreconditionFailed, $"I can't see {r.targetId} from here.");
                    if (body != null && !body.CanReach(dest.Value)) return Fail(FailureKind.PreconditionFailed, "Can't get there (a locked door is in the way?).");
                    return true;
                }
                case AgentTool.PickUp:
                {
                    var item = World.GetItem(r.itemId);
                    if (item == null) return Fail(FailureKind.InvalidAction, $"No item '{r.itemId}'.");
                    if (item.installedIn != null || item.holderId != null) return Fail(FailureKind.PreconditionFailed, $"{item.displayName} isn't lying around.");
                    if (item.roomId != MyRoom) return Fail(FailureKind.PreconditionFailed, $"{item.displayName} isn't in this room.");
                    return true;
                }
                case AgentTool.DropItem:
                    if (!World.HasItem(self, r.itemId)) return Fail(FailureKind.PreconditionFailed, $"I don't have '{r.itemId}'.");
                    return true;
                case AgentTool.GiveItem:
                    if (!World.HasItem(self, r.itemId)) return Fail(FailureKind.PreconditionFailed, $"I don't have '{r.itemId}'.");
                    if (!HereWithMe(r.targetId)) return Fail(FailureKind.PreconditionFailed, $"{r.targetId} isn't here.");
                    return true;
                case AgentTool.OfferDeal when r.deal != null && r.deal.IsSale:
                    if (World.GetItem(r.deal.giveItemId) == null) return Fail(FailureKind.InvalidAction, "Which item?");
                    if (!World.HasItem(self, r.deal.giveItemId)) return Fail(FailureKind.PreconditionFailed, "I can't sell an item I don't have.");
                    if (!HereWithMe(r.targetId)) return Fail(FailureKind.PreconditionFailed, $"{r.targetId} isn't here.");
                    if (r.targetId == CharacterIdentity.PlayerId && !ctx.config.enableInitiative)
                        return Fail(FailureKind.WrongPhase, "Offers to the player need a human player (NPC initiative is off).");
                    return true;
                case AgentTool.RequestItem:
                case AgentTool.OfferDeal:
                {
                    string want = r.tool == AgentTool.OfferDeal ? r.deal?.wantItemId : r.itemId;
                    if (World.GetItem(want) == null) return Fail(FailureKind.InvalidAction, "Which item?");
                    if (!HereWithMe(r.targetId)) return Fail(FailureKind.PreconditionFailed, $"{r.targetId} isn't here.");
                    if (!World.HasItem(r.targetId, want)) return Fail(FailureKind.PreconditionFailed, $"{r.targetId} doesn't have it.");
                    if (r.tool == AgentTool.OfferDeal && !string.IsNullOrEmpty(r.deal.giveItemId) && !World.HasItem(self, r.deal.giveItemId))
                        return Fail(FailureKind.PreconditionFailed, "I can't offer an item I don't have.");
                    return true;
                }
                case AgentTool.OfferPromise:
                    if (r.term == null) return Fail(FailureKind.InvalidAction, "No promise terms.");
                    if (!HereWithMe(r.targetId)) return Fail(FailureKind.PreconditionFailed, $"{r.targetId} isn't here.");
                    if (r.targetId == CharacterIdentity.PlayerId) return Fail(FailureKind.WrongPhase, "Promises to the player are made in dialogue (Phase 7).");
                    return true;
                case AgentTool.AcceptPromise:
                case AgentTool.RejectPromise:
                {
                    var p = ctx.promises?.Get(r.promiseId);
                    if (p == null || p.status != PromiseStatus.Proposed || p.promiseeId != self)
                        return Fail(FailureKind.InvalidAction, "No open proposal to me with that id.");
                    return true;
                }
                case AgentTool.ShareInformation:
                    if (r.claim == null) return Fail(FailureKind.InvalidAction, "Nothing to share.");
                    if (!HereWithMe(r.targetId)) return Fail(FailureKind.PreconditionFailed, $"{r.targetId} isn't in the same room.");
                    return true;
                case AgentTool.OperateInteractable:
                {
                    var entry = ctx.registry?.OperableEntry(r.targetId);
                    if (entry == null) return Fail(FailureKind.InvalidAction, $"Nothing called '{r.targetId}' to operate.");
                    if (entry.roomId != null && entry.roomId != MyRoom) return Fail(FailureKind.PreconditionFailed, $"I'm not at {r.targetId}.");
                    if (!entry.operable.CanOperate(self, out var why)) return Fail(FailureKind.PreconditionFailed, why);
                    return true;
                }
                case AgentTool.Inspect:
                    if (ctx.registry?.OperableEntry(r.targetId) == null && World.GetItem(r.targetId) == null)
                        return Fail(FailureKind.InvalidAction, $"Nothing called '{r.targetId}'.");
                    return true;
                case AgentTool.Speak:
                    if (string.IsNullOrWhiteSpace(r.text)) return Fail(FailureKind.InvalidAction, "Nothing to say.");
                    return true;
                case AgentTool.Wait:
                    return true;
                case AgentTool.Vote:
                    if (!World.HasFlag(WorldFlags.VoteOpen)) return Fail(FailureKind.WrongPhase, "Voting only happens in the finale.");
                    if (!known.Contains(r.targetId)) return Fail(FailureKind.InvalidAction, "Vote for whom?");
                    if (r.vote != "Support" && r.vote != "Reject") return Fail(FailureKind.InvalidAction, "Vote must be Support or Reject.");
                    return true;
            }
            return Fail(FailureKind.InvalidAction, $"Unknown tool {r.tool}.");
        }

        /// <summary>World position a MoveTo request points at (room anchor, or a station / door / item / character).</summary>
        public Vector3? Destination(AgentActionRequest r)
        {
            if (!string.IsNullOrEmpty(r.roomId)) return ctx.registry?.RoomAnchor(r.roomId);
            if (string.IsNullOrEmpty(r.targetId) || ctx.registry == null) return null;
            var e = ctx.registry.OperableEntry(r.targetId) ?? ctx.registry.Get(WorldObjectRegistry.Item, r.targetId) ??
                    ctx.registry.Get(WorldObjectRegistry.Character, r.targetId);
            return e?.position();
        }

        // ------------------------------------------------------------------ cooldowns + loops

        private static string Key(AgentActionRequest r) => $"{r.tool}|{r.targetId}|{r.itemId}|{r.roomId}";

        private float CooldownFor(AgentTool t) => t switch
        {
            AgentTool.RequestItem or AgentTool.OfferDeal or AgentTool.OfferPromise => ctx.config.interactionCooldown,
            AgentTool.ShareInformation => ctx.config.shareCooldown,
            AgentTool.Speak => ctx.config.speakCooldown,
            _ => 0f
        };

        private bool OnCooldown(AgentActionRequest r, out float remaining)
        {
            remaining = 0f;
            float cd = CooldownFor(r.tool);
            string key = r.tool == AgentTool.Speak ? "speak" : $"{r.tool}|{r.targetId}";
            if (cd <= 0f || !lastUse.TryGetValue(key, out var t)) return false;
            remaining = cd - (Now - t);
            return remaining > 0f;
        }

        public void RecordSuccess(AgentActionRequest r)
        {
            lastUse[r.tool == AgentTool.Speak ? "speak" : $"{r.tool}|{r.targetId}"] = Now;
            failures.Remove(Key(r));
        }

        public void RecordFailure(AgentActionRequest r)
        {
            string k = Key(r);
            if (!failures.TryGetValue(k, out var list)) failures[k] = list = new List<float>();
            list.Add(Now);
        }

        private bool IsLooping(AgentActionRequest r) =>
            failures.TryGetValue(Key(r), out var list) &&
            list.Count(t => Now - t <= ctx.config.loopWindow) >= ctx.config.loopFailures;

        // ------------------------------------------------------------------ legal actions (what the LLM will see)

        /// <summary>Concrete, currently valid tool calls. ShareInformation/OfferPromise list the listener only (content comes from the caller).</summary>
        public List<AgentActionRequest> LegalActions()
        {
            var list = new List<AgentActionRequest>();
            string room = MyRoom;
            void Add(AgentActionRequest r) { r.agentId = self; r.legalActionId = $"a{list.Count + 1}"; list.Add(r); }
            bool Valid(AgentActionRequest r) { r.agentId = self; return Validate(r, out _, out _); }

            if (ctx.registry != null)
                foreach (var target in ctx.registry.Rooms.Where(x => x != room))
                {
                    var r = new AgentActionRequest { tool = AgentTool.MoveTo, roomId = target };
                    if (Valid(r)) Add(r);
                }
            var people = World.AllCharacters.Where(id => id != self && room != null && World.GetCharacterRoom(id) == room).OrderBy(x => x, StringComparer.Ordinal).ToList();

            foreach (var item in World.AllItems.Where(i => i.holderId == null && i.installedIn == null && i.roomId == room).OrderBy(i => i.itemId))
                Add(new AgentActionRequest { tool = AgentTool.PickUp, itemId = item.itemId });
            foreach (var item in World.GetItemsHeldBy(self))
            {
                Add(new AgentActionRequest { tool = AgentTool.DropItem, itemId = item.itemId });
                foreach (var p in people) Add(new AgentActionRequest { tool = AgentTool.GiveItem, itemId = item.itemId, targetId = p });
            }
            foreach (var p in people)
            {
                foreach (var item in World.GetItemsHeldBy(p))
                {
                    var r = new AgentActionRequest { tool = AgentTool.RequestItem, itemId = item.itemId, targetId = p };
                    if (Valid(r)) Add(r);
                }
                var share = new AgentActionRequest { tool = AgentTool.ShareInformation, targetId = p, claim = new Beliefs.Claim() };
                if (Valid(share)) { share.claim = null; Add(share); }
            }
            if (ctx.registry != null)
                foreach (var e in ctx.registry.OfKind(WorldObjectRegistry.Station).Concat(ctx.registry.OfKind(WorldObjectRegistry.Door)))
                {
                    var r = new AgentActionRequest { tool = AgentTool.OperateInteractable, targetId = e.id };
                    if (Valid(r)) Add(r);
                }
            if (ctx.promises != null)
                foreach (var p in ctx.promises.All.Where(p => p.status == PromiseStatus.Proposed && p.promiseeId == self))
                {
                    Add(new AgentActionRequest { tool = AgentTool.AcceptPromise, promiseId = p.promiseId });
                    Add(new AgentActionRequest { tool = AgentTool.RejectPromise, promiseId = p.promiseId });
                }
            if (World.HasFlag(WorldFlags.VoteOpen) && World.AllCharacters.Contains(CharacterIdentity.PlayerId))
            {
                Add(new AgentActionRequest { tool = AgentTool.Vote, targetId = CharacterIdentity.PlayerId, vote = "Support" });
                Add(new AgentActionRequest { tool = AgentTool.Vote, targetId = CharacterIdentity.PlayerId, vote = "Reject" });
            }
            Add(new AgentActionRequest { tool = AgentTool.Speak, text = "..." });
            Add(new AgentActionRequest { tool = AgentTool.Wait, seconds = 5f });
            return list;
        }
    }
}

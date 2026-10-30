using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Agents.Actions
{
    /// <summary>
    /// Executes ONLY validated requests, always through the engine (WorldState, PromiseSystem, InformationExchange,
    /// operables, the NPC body). Rejected requests publish ActionRejected and are logged with their MAST-style
    /// failure kind, so the agent can replan and the evaluation can count invalid actions.
    /// </summary>
    public class AgentActionExecutor
    {
        [Serializable]
        private class ActionLog
        {
            public string agentId, tool, request, source, intent, failure, reason, detail;
            public bool ok;
            public List<string> eventIds;
        }

        [Serializable]
        private class DealLog
        {
            public string proposerId, responderId, terms, option;
            public float responderGain, proposerGainEstimate, nashProduct;
            public List<string> promiseIds = new List<string>();
        }

        private readonly ToolContext ctx;
        private readonly string self;
        private readonly IAgentBody body;
        public AgentActionValidator Validator { get; }

        /// <summary>Lets the owner (this agent's brain) accept or decline a counter-offer.</summary>
        public Func<DealOffer, bool> acceptCounterOffer;

        public AgentActionExecutor(ToolContext ctx, string agentId, IAgentBody body)
        {
            this.ctx = ctx;
            self = agentId;
            this.body = body;
            Validator = new AgentActionValidator(ctx, agentId, body);
        }

        public ToolResult Execute(AgentActionRequest r)
        {
            if (r != null && string.IsNullOrEmpty(r.agentId)) r.agentId = self;
            if (!Validator.Validate(r, out var kind, out var reason))
            {
                Validator.RecordFailure(r);
                ctx.world.RecordRejectedAction(self, r?.tool.ToString() ?? "?", $"[{kind}] {reason}");
                var fail = ToolResult.Fail(kind, reason);
                Log(r, fail);
                return fail;
            }

            int before = ctx.bus.History.Count;
            ToolResult result;
            try { result = Perform(r); }
            catch (Exception ex) { result = ToolResult.Fail(FailureKind.InvalidAction, "Engine error: " + ex.Message); }

            for (int i = before; i < ctx.bus.History.Count; i++) result.eventIds.Add(ctx.bus.History[i].eventId);
            if (result.ok) Validator.RecordSuccess(r); else Validator.RecordFailure(r);
            Log(r, result);
            return result;
        }

        private ToolResult Perform(AgentActionRequest r)
        {
            var world = ctx.world;
            string reason;
            switch (r.tool)
            {
                case AgentTool.MoveTo:
                    var dest = Validator.Destination(r);
                    return body != null && body.MoveTo(dest.Value) ? ToolResult.Ok("moving") : ToolResult.Fail(FailureKind.PreconditionFailed, "No path.");

                case AgentTool.PickUp:
                    return world.TryPickUpItem(self, r.itemId, out reason) ? ToolResult.Ok() : ToolResult.Fail(FailureKind.PreconditionFailed, reason);

                case AgentTool.DropItem:
                    return world.TryDropItem(self, r.itemId, out reason) ? ToolResult.Ok() : ToolResult.Fail(FailureKind.PreconditionFailed, reason);

                case AgentTool.GiveItem:
                    return world.TryGiveItem(self, r.targetId, r.itemId, out reason) ? ToolResult.Ok() : ToolResult.Fail(FailureKind.PreconditionFailed, reason);

                case AgentTool.RequestItem:
                case AgentTool.OfferDeal:
                    return Negotiate(r);

                case AgentTool.OfferPromise:
                {
                    var p = ctx.promises.Propose(self, r.targetId, r.term, null, null, PromiseSource.NpcDeal, out reason);
                    if (p == null) return ToolResult.Fail(FailureKind.PreconditionFailed, reason);
                    var responder = ctx.responders?.Invoke(r.targetId);
                    if (responder != null && responder.RespondToPromise(p, out var why) && ctx.promises.Accept(p.promiseId, r.targetId, out _))
                        return ToolResult.Ok($"accepted {p.promiseId}");
                    ctx.promises.Reject(p.promiseId, r.targetId, "declined");
                    return ToolResult.Ok($"declined {p.promiseId}");
                }

                case AgentTool.AcceptPromise:
                    return ctx.promises.Accept(r.promiseId, self, out reason) ? ToolResult.Ok() : ToolResult.Fail(FailureKind.PreconditionFailed, reason);

                case AgentTool.RejectPromise:
                    ctx.promises.Reject(r.promiseId, self, string.IsNullOrEmpty(r.text) ? "declined" : r.text);
                    return ToolResult.Ok();

                case AgentTool.ShareInformation:
                {
                    var claim = ctx.exchange.TryShare(self, r.targetId, r.claim, out reason);
                    if (claim == null) return ToolResult.Fail(FailureKind.PreconditionFailed, reason);
                    // Engine-only bookkeeping: an intentional falsehood is a lie (agents never see this log).
                    ctx.exchange.LogIfLie(self, claim, r.intent);
                    if (r.targetId == CharacterIdentity.PlayerId && r.intent != null && r.intent.StartsWith("warn"))
                        ctx.onRequestConversation?.Invoke(new ConversationRequest
                        {
                            npcId = self, opener = $"A word of warning: {ctx.exchange.Describe(claim)}.", reason = "wants to warn you"
                        });
                    return ToolResult.Ok(claim.claimId);
                }

                case AgentTool.OperateInteractable:
                {
                    var op = ctx.registry.Operable(r.targetId);
                    string feedback = op.Interact(self);
                    return op.IsDone ? ToolResult.Ok(feedback) : ToolResult.Fail(FailureKind.PreconditionFailed, feedback);
                }

                case AgentTool.Inspect:
                {
                    var op = ctx.registry?.Operable(r.targetId);
                    if (op != null) return ToolResult.Ok(op.IsDone ? "done" : op.CanOperate(self, out var why) ? "ready" : why);
                    var item = world.GetItem(r.targetId);
                    return ToolResult.Ok(item.holderId != null ? $"held by {item.holderId}" : item.installedIn != null ? "installed" : $"in {item.roomId}");
                }

                case AgentTool.Speak:
                    Say(self, r.text);
                    return ToolResult.Ok();

                case AgentTool.Wait:
                    return ToolResult.Ok();

                case AgentTool.Vote:
                    // A request only: S_i decides the vote and the finale casts it (a disagreement is logged).
                    ctx.onVoteRequest?.Invoke(self, r.targetId, r.vote);
                    return ToolResult.Ok("vote requested");
            }
            return ToolResult.Fail(FailureKind.InvalidAction, "Unknown tool.");
        }

        private void Say(string speaker, string text)
        {
            if (speaker == self) body?.Say(text);
            ctx.onSpeak?.Invoke(speaker, text);
        }

        // ------------------------------------------------------------------ deals

        private ToolResult Negotiate(AgentActionRequest r)
        {
            var offer = r.tool == AgentTool.OfferDeal
                ? r.deal
                : new DealOffer { wantItemId = r.itemId };
            offer.proposerId = self;
            offer.responderId = r.targetId;
            string itemId = offer.IsSale ? offer.giveItemId : offer.wantItemId;
            string item = ctx.world.GetItem(itemId)?.displayName ?? itemId;

            var responder = ctx.responders?.Invoke(r.targetId);
            if (responder == null)
            {
                // The player decides by actually giving it (or, in a dialogue, on the offer card).
                string line = offer.IsSale ? $"The {item} is yours if you back me for a seat." : $"Could you give me the {item}?";
                Say(self, line);
                ctx.onRequestConversation?.Invoke(new ConversationRequest
                {
                    npcId = self, opener = line, offer = offer,
                    reason = offer.IsSale ? "wants your vote" : $"wants the {item}"
                });
                return ToolResult.Ok("asked the player");
            }

            Say(self, offer.IsSale ? $"The {item} is yours if you back me for a seat."
                    : r.tool == AgentTool.OfferDeal ? $"I'll trade you for the {item}." : $"Could you give me the {item}?");
            var response = responder.RespondToDeal(offer);
            if (!response.accepted)
            {
                Say(r.targetId, "No.");
                return ToolResult.Ok("refused: " + response.reason);
            }
            if (!SameTerms(offer, response.terms) && acceptCounterOffer != null && !acceptCounterOffer(response.terms))
                return ToolResult.Ok("counter-offer declined: " + response.terms.Describe(ctx.world));

            return ExecuteDeal(ctx, response);
        }

        private static bool SameTerms(DealOffer a, DealOffer b) =>
            a.wantItemId == b.wantItemId && a.giveItemId == b.giveItemId && a.supportVotePromise == b.supportVotePromise && a.lend == b.lend;

        /// <summary>Carries out agreed terms through the engine; deferred parts become monitored promises (VOW M1).</summary>
        public static ToolResult ExecuteDeal(ToolContext ctx, DealResponse response)
        {
            var t = response.terms;
            var world = ctx.world;
            var log = new DealLog
            {
                proposerId = t.proposerId, responderId = t.responderId, terms = t.Describe(world), option = response.option,
                responderGain = response.responderGain, proposerGainEstimate = response.proposerGainEstimate, nashProduct = response.nashProduct
            };

            if (t.IsSale)
            {
                // Sale: the holder hands the item over now; the buyer's vote promise is monitored (VOW M1).
                if (!world.TryGiveItem(t.proposerId, t.responderId, t.giveItemId, out var why))
                    return ToolResult.Fail(FailureKind.PreconditionFailed, why);
                MakePromise(ctx, t.responderId, t.proposerId, CommitmentTerm.SupportVote(t.proposerId), log);
                ctx.onSpeak?.Invoke(t.responderId, "Deal. You have my vote.");
                ctx.logger?.Log("deal", log);
                return ToolResult.Ok($"deal (sale): {log.terms}");
            }

            if (!world.TryGiveItem(t.responderId, t.proposerId, t.wantItemId, out var reason))
                return ToolResult.Fail(FailureKind.PreconditionFailed, reason);
            if (!string.IsNullOrEmpty(t.giveItemId)) world.TryGiveItem(t.proposerId, t.responderId, t.giveItemId, out _);

            if (t.supportVotePromise) MakePromise(ctx, t.proposerId, t.responderId, CommitmentTerm.SupportVote(t.responderId), log);
            if (t.lend) MakePromise(ctx, t.proposerId, t.responderId,
                                    CommitmentTerm.Return(t.wantItemId, Deadline.AtTime(ctx.clock() + ctx.config.lendSeconds)), log);

            ctx.onSpeak?.Invoke(t.responderId, response.option == "lend" ? "Fine, but I want it back." : "Deal.");
            ctx.logger?.Log("deal", log);
            return ToolResult.Ok($"deal ({response.option}): {log.terms}");
        }

        private static void MakePromise(ToolContext ctx, string promisor, string promisee, CommitmentTerm term, DealLog log)
        {
            var p = ctx.promises.Propose(promisor, promisee, term, null, null, PromiseSource.NpcDeal, out _);
            if (p != null && ctx.promises.Accept(p.promiseId, promisee, out _)) log.promiseIds.Add(p.promiseId);
        }

        private void Log(AgentActionRequest r, ToolResult res)
        {
            ctx.logger?.Log("action", new ActionLog
            {
                agentId = self, tool = r?.tool.ToString(), request = r?.Describe(ctx.world), source = r?.source.ToString(), intent = r?.intent,
                ok = res.ok, failure = res.failure.ToString(), reason = res.reason, detail = res.detail, eventIds = res.eventIds
            });
        }
    }
}

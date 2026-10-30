using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Actions;
using LiftPact.World;

namespace LiftPact.Agents.Decision
{
    /// <summary>
    /// Deals as Nash bargaining (Nash 1950) and lending as a Trust Game (Berg, Dickhaut & McCabe 1995).
    /// The responder scores each option with ITS OWN item values and trust, estimates the proposer's gain from
    /// public values only, and picks the option maximising the Nash product (gain_R − d)(gain_P − d).
    /// A promise of support is worth more when it is engine-verifiable (VOW): credibility = trust + bonus.
    /// </summary>
    public static class DealEvaluator
    {
        /// <summary>Is the item still needed by an unfinished repair?</summary>
        public static bool NeededForRepair(string itemId, WorldObjectRegistry registry)
        {
            if (registry == null || string.IsNullOrEmpty(itemId)) return false;
            return registry.OfKind(WorldObjectRegistry.Station).Concat(registry.OfKind(WorldObjectRegistry.Door))
                           .Any(e => e.operable != null && !e.operable.IsDone && e.operable.RequiredItemId == itemId);
        }

        /// <summary>Value anyone can see: base + "it's needed for the lift".</summary>
        public static float PublicValue(string itemId, ToolContext ctx) =>
            ctx.config.itemBaseValue + (NeededForRepair(itemId, ctx.registry) ? ctx.config.itemRepairValue : 0f);

        /// <summary>My private value of an item: public value + my objective + (if I'm an active saboteur) keeping it away.</summary>
        public static float PrivateValue(AgentMind mind, string itemId, ToolContext ctx, bool sabotageActive)
        {
            float v = PublicValue(itemId, ctx);
            var obj = mind.State.PrivateObjective;
            if (obj != null && obj.predicate == ObjectivePredicate.HoldItemAtEnd && obj.itemId == itemId) v += ctx.config.itemObjectiveValue;
            if (sabotageActive && NeededForRepair(itemId, ctx.registry)) v += ctx.config.itemSabotageValue;
            return v;
        }

        /// <summary>Trust Game: lend iff P(trustworthy)·V_return − (1 − P)·V_loss > 0.</summary>
        public static float LendValue(float pTrust, float valueIfReturned, float valueLost) =>
            pTrust * valueIfReturned - (1f - pTrust) * valueLost;

        public static DealResponse Respond(AgentMind responder, DealOffer offer, ToolContext ctx, bool sabotageActive)
        {
            if (offer.IsSale) return RespondToSale(responder, offer, ctx, sabotageActive);
            var c = ctx.config;
            string want = offer.wantItemId;
            float trust = responder.Relationships.Trust(offer.proposerId).Expectation;
            float vWant = PrivateValue(responder, want, ctx, sabotageActive);
            // Giving away something the lift needs helps everyone escape — unless I'm sabotaging.
            float group = NeededForRepair(want, ctx.registry) ? (sabotageActive ? -c.groupBenefit : c.groupBenefit) : 0f;
            float goodwill = c.goodwill * trust;
            float pubWant = PublicValue(want, ctx);

            var options = new List<(string name, DealOffer terms, float gR, float gP)>();
            DealOffer Terms(string give = null, bool vote = false, bool lend = false) => new DealOffer
            {
                proposerId = offer.proposerId, responderId = offer.responderId, wantItemId = want,
                giveItemId = give, supportVotePromise = vote, lend = lend
            };

            bool explicitOffer = !string.IsNullOrEmpty(offer.giveItemId) || offer.supportVotePromise || offer.lend;
            if (explicitOffer)
            {
                float gR = -vWant + group + goodwill;
                float gP = pubWant;
                if (!string.IsNullOrEmpty(offer.giveItemId)) { gR += PrivateValue(responder, offer.giveItemId, ctx, sabotageActive); gP -= PublicValue(offer.giveItemId, ctx); }
                if (offer.supportVotePromise) { gR += c.supportVoteValue * (trust + c.verifiablePromiseBonus); gP -= 0.1f; }
                if (offer.lend) { gR = LendValue(trust, goodwill + group, vWant); gP -= 0.05f; }
                options.Add(("as_offered", Terms(offer.giveItemId, offer.supportVotePromise, offer.lend), gR, gP));
            }

            // Counter-offers from a small set.
            options.Add(("gift", Terms(), -vWant + group + goodwill, pubWant));
            options.Add(("lend", Terms(lend: true), LendValue(trust, goodwill + group, vWant), pubWant - 0.05f));
            options.Add(("vote_promise", Terms(vote: true), -vWant + group + goodwill * 0.5f + c.supportVoteValue * (trust + c.verifiablePromiseBonus), pubWant - 0.1f));
            foreach (var item in ctx.world.GetItemsHeldBy(offer.proposerId).Where(i => i.itemId != want))
                options.Add(("swap", Terms(give: item.itemId),
                             PrivateValue(responder, item.itemId, ctx, sabotageActive) - vWant + group, pubWant - PublicValue(item.itemId, ctx)));

            float d = c.dealMinGain;
            var best = options.Where(o => o.gR > d && o.gP > d)
                              .Select(o => (o, nash: (o.gR - d) * (o.gP - d)))
                              .OrderByDescending(x => x.nash).ThenBy(x => x.o.name)
                              .FirstOrDefault();
            if (best.o.terms == null)
            {
                var top = options.OrderByDescending(o => o.gR).First();
                return new DealResponse
                {
                    accepted = false, terms = offer, responderGain = top.gR, proposerGainEstimate = top.gP,
                    reason = vWant >= c.itemObjectiveValue ? "I need it myself" : trust < 0.45f ? "I don't trust you" : "not worth it to me"
                };
            }
            return new DealResponse
            {
                accepted = true, terms = best.o.terms, option = best.o.name, responderGain = best.o.gR,
                proposerGainEstimate = best.o.gP, nashProduct = best.nash, reason = best.o.name
            };
        }

        /// <summary>
        /// A holder offers an item for my promise to back them in the vote (game-theory doc §2 row 5). Same Nash rule:
        /// my gain = my value of the item (+ group benefit) − what a vote promise costs me; the seller's gain is
        /// estimated from public values only (a vote is worth supportVoteValue; the item counts at a discount, since
        /// the seller can't use it yet). There is a single option, so no counter-offer.
        /// </summary>
        public static DealResponse RespondToSale(AgentMind buyer, DealOffer offer, ToolContext ctx, bool sabotageActive)
        {
            var c = ctx.config;
            string item = offer.giveItemId;
            float group = NeededForRepair(item, ctx.registry) ? (sabotageActive ? 0f : c.groupBenefit) : 0f;
            float voteCost = 0.1f + 0.2f * buyer.State.Profile.loyalty;   // loyal agents take vote promises seriously
            float gR = PrivateValue(buyer, item, ctx, sabotageActive) + group - voteCost;
            float gP = c.supportVoteValue - PublicValue(item, ctx) * c.saleItemDiscount;
            float d = c.dealMinGain;
            var terms = new DealOffer
            {
                proposerId = offer.proposerId, responderId = offer.responderId, giveItemId = item, buyerPromisesSupport = true
            };
            if (gR > d && gP > d)
                return new DealResponse { accepted = true, terms = terms, option = "sale", responderGain = gR, proposerGainEstimate = gP,
                                          nashProduct = (gR - d) * (gP - d), reason = "sale" };
            return new DealResponse { accepted = false, terms = terms, option = "sale", responderGain = gR, proposerGainEstimate = gP,
                                      reason = gR <= d ? "not worth a vote to me" : "you'd lose out" };
        }

        /// <summary>Can I use this item soon? Needed by an open repair whose prerequisites are already met.</summary>
        public static bool UsableNow(string itemId, ToolContext ctx)
        {
            if (ctx.registry == null) return false;
            return ctx.registry.OfKind(WorldObjectRegistry.Station).Concat(ctx.registry.OfKind(WorldObjectRegistry.Door))
                      .Any(e => e.operable != null && !e.operable.IsDone && e.operable.RequiredItemId == itemId &&
                                (e.operable.Prerequisites == null || e.operable.Prerequisites.All(ctx.world.HasFlag)));
        }

        // ------------------------------------------------------------------ pacts (Phase 7: utility-based acceptance)

        /// <summary>
        /// My gain from accepting promise p as its creditor: value of the consequent to me × credibility (my trust in the
        /// promisor, + the verifiability bonus, which is 0 in experiments) − my cost of the antecedent, if I must act
        /// first, + a little goodwill. Uses only my own values and trust (no engine truth).
        /// </summary>
        public static float PromiseGain(AgentMind me, Promises.PromiseRecord p, ToolContext ctx, bool sabotageActive)
        {
            var c = ctx.config;
            float trust = me.Relationships.Trust(p.promisorId).Expectation;
            float credibility = Mathf.Clamp01(trust + (p.verifiability == Promises.Verifiability.Verifiable ? c.verifiablePromiseBonus : 0f));
            float value = TermValueToCreditor(me, p.consequent, p.promisorId, ctx, sabotageActive) * credibility;
            float cost = p.hasAntecedent ? TermCostToDebtor(me, p.antecedent, p.promisorId, ctx, sabotageActive) : 0f;
            return value - cost + 0.5f * c.goodwill * trust;
        }

        /// <summary>
        /// My gain from making promise (consequent, if the promisee does antecedent first) to promiseeId: what their
        /// part is worth to me × my trust in them − what my part costs me. Gates promises an LLM line proposes.
        /// </summary>
        public static float PromisorGain(AgentMind me, Promises.CommitmentTerm consequent, Promises.CommitmentTerm antecedent,
                                         string promiseeId, ToolContext ctx, bool sabotageActive)
        {
            float trust = me.Relationships.Trust(promiseeId).Expectation;
            float value = antecedent != null ? TermValueToCreditor(me, antecedent, promiseeId, ctx, sabotageActive) * trust : 0f;
            return value - TermCostToDebtor(me, consequent, promiseeId, ctx, sabotageActive) + 0.5f * ctx.config.goodwill * trust;
        }

        /// <summary>What it is worth to ME that someone else performs term t (I am the creditor; other = the debtor).</summary>
        public static float TermValueToCreditor(AgentMind me, Promises.CommitmentTerm t, string other, ToolContext ctx, bool sabotageActive)
        {
            var c = ctx.config;
            string self = me.AgentId;
            bool toMe = string.IsNullOrEmpty(t.targetCharacterId) || t.targetCharacterId == self;
            float Repair(float v) => sabotageActive ? -v : v;
            switch (t.type)
            {
                case Promises.CommitmentType.GIVE:
                case Promises.CommitmentType.RETURN:
                {
                    float group = NeededForRepair(t.itemId, ctx.registry) ? Repair(c.groupBenefit) : 0f;
                    return toMe ? PrivateValue(me, t.itemId, ctx, sabotageActive) + group : group;
                }
                case Promises.CommitmentType.NOT_GIVE: return 0.3f * PrivateValue(me, t.itemId, ctx, sabotageActive);
                case Promises.CommitmentType.SUPPORT_VOTE:
                    return toMe ? c.supportVoteValue : t.targetCharacterId == me.State.Profile.bondedCharacterId ? 0.5f * c.supportVoteValue : 0f;
                case Promises.CommitmentType.REJECT_VOTE:
                    if (t.targetCharacterId == self) return -c.supportVoteValue;
                    return me.Relationships.Trust(t.targetCharacterId).Expectation < 0.45f ? 0.1f : -0.05f;
                case Promises.CommitmentType.DO_TASK: return Repair(c.escapeOperate * c.wEscape);
                case Promises.CommitmentType.UNLOCK_FOR: return Repair(c.escapeFetch);
                case Promises.CommitmentType.NOT_REVEAL: return 0.2f;
                case Promises.CommitmentType.MEET: return 0.05f;
            }
            return 0f;
        }

        /// <summary>What it costs ME to perform term t for the creditor `other` (I am the debtor).</summary>
        public static float TermCostToDebtor(AgentMind me, Promises.CommitmentTerm t, string other, ToolContext ctx, bool sabotageActive)
        {
            var c = ctx.config;
            switch (t.type)
            {
                case Promises.CommitmentType.GIVE:
                case Promises.CommitmentType.RETURN:
                {
                    // Handing over a repair item to someone who will use it helps everyone (unless I'm sabotaging).
                    float group = NeededForRepair(t.itemId, ctx.registry) ? (sabotageActive ? -c.groupBenefit : c.groupBenefit) : 0f;
                    return PrivateValue(me, t.itemId, ctx, sabotageActive) - group;
                }
                case Promises.CommitmentType.SUPPORT_VOTE: return 0.1f + 0.2f * me.State.Profile.loyalty;
                case Promises.CommitmentType.REJECT_VOTE: return 0.15f;
                case Promises.CommitmentType.DO_TASK: return sabotageActive ? c.escapeOperate : 0.15f;
                case Promises.CommitmentType.UNLOCK_FOR: return sabotageActive ? c.escapeFetch : 0.05f;
                case Promises.CommitmentType.NOT_GIVE: return 0.1f;
                case Promises.CommitmentType.NOT_REVEAL: return 0.1f;
                case Promises.CommitmentType.MEET: return 0.05f;
            }
            return 0.1f;
        }

        /// <summary>The proposer's own view of agreed terms (used to accept or decline a counter-offer).</summary>
        public static float ProposerGain(AgentMind proposer, DealOffer t, ToolContext ctx, bool sabotageActive)
        {
            float gain = PrivateValue(proposer, t.wantItemId, ctx, sabotageActive);
            if (!string.IsNullOrEmpty(t.giveItemId)) gain -= PrivateValue(proposer, t.giveItemId, ctx, sabotageActive);
            if (t.supportVotePromise) gain -= 0.1f + 0.2f * proposer.State.Profile.loyalty; // loyal agents take vote promises seriously
            if (t.lend) gain -= 0.05f;
            return gain;
        }
    }
}

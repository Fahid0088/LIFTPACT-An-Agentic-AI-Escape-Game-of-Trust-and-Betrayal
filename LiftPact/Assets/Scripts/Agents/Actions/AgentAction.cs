using System;
using System.Collections.Generic;
using UnityEngine;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Agents.Actions
{
    /// <summary>The ONLY things an agent can do. An LLM (Phase 7) or the offline brain may request one; the engine decides.</summary>
    public enum AgentTool
    {
        MoveTo, Inspect, PickUp, DropItem, GiveItem, RequestItem, OfferDeal, OfferPromise, AcceptPromise,
        RejectPromise, ShareInformation, OperateInteractable, Speak, Wait, Vote
    }

    public enum ActionSource { Offline, LLM, Debug }

    /// <summary>Failure taxonomy for rejected requests (after MAST, Cemri et al. NeurIPS 2025).</summary>
    public enum FailureKind { None, InvalidAction, PreconditionFailed, WrongPhase, Loop }

    /// <summary>
    /// A trade proposal: proposer gives giveItemId now, responder gives wantItemId now; deferred parts become promises.
    /// A SALE (scarcity lever, Phase 5B) has no wantItemId: the holder (proposer) hands over giveItemId and the buyer
    /// (responder) promises SUPPORT_VOTE for the seller (buyerPromisesSupport).
    /// </summary>
    [Serializable]
    public class DealOffer
    {
        public string proposerId;
        public string responderId;
        public string wantItemId;        // what the proposer wants from the responder
        public string giveItemId;        // item the proposer hands over in exchange (optional)
        public bool supportVotePromise;  // proposer promises SUPPORT_VOTE for the responder (verifiable!)
        public bool lend;                // responder lends; proposer promises RETURN before a deadline
        public bool buyerPromisesSupport; // sale: the responder promises SUPPORT_VOTE for the proposer

        public bool IsSale => buyerPromisesSupport && string.IsNullOrEmpty(wantItemId) && !string.IsNullOrEmpty(giveItemId);

        public string Describe(WorldState world)
        {
            string Item(string id) => world.GetItem(id)?.displayName ?? id;
            if (IsSale) return $"{Item(giveItemId)} for a promise to back them for a seat";
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(giveItemId)) parts.Add($"the {Item(giveItemId)}");
            if (supportVotePromise) parts.Add("a promise to back them for a seat");
            if (lend) parts.Add("a promise to return it");
            string price = parts.Count == 0 ? "nothing (a favour)" : string.Join(" + ", parts);
            return $"{Item(wantItemId)} for {price}";
        }
    }

    /// <summary>One tool call. legalActionId is set when the request came from the LegalActions list.</summary>
    [Serializable]
    public class AgentActionRequest
    {
        public string legalActionId;
        public string agentId;
        public AgentTool tool;
        public string targetId;      // character / station / door / item id, depending on the tool
        public string itemId;
        public string roomId;
        public string promiseId;
        public string text;          // Speak; Wait label ("wander")
        public float seconds;        // Wait
        public string vote;          // Vote: "Support" | "Reject"
        public Claim claim;          // ShareInformation
        public DealOffer deal;       // OfferDeal
        public CommitmentTerm term;  // OfferPromise
        public ActionSource source = ActionSource.Offline;
        public string intent;        // short purpose ("fetch the fuse for the repair", "deceive: deflect suspicion")

        public AgentActionRequest Clone() => (AgentActionRequest)MemberwiseClone();

        public string Describe(WorldState world)
        {
            string N(string id) => id == null ? "?" : (world.GetItem(id)?.displayName ?? (id == CharacterIdentity.PlayerId ? "You" : world.GetDisplayName(id)) ?? id);
            return tool switch
            {
                AgentTool.MoveTo => roomId != null ? $"MoveTo({RoomZone.DisplayNameOf(roomId) ?? roomId})" : $"MoveTo({N(targetId)})",
                AgentTool.PickUp => $"PickUp({N(itemId)})",
                AgentTool.DropItem => $"DropItem({N(itemId)})",
                AgentTool.GiveItem => $"GiveItem({N(itemId)} → {N(targetId)})",
                AgentTool.RequestItem => $"RequestItem({N(itemId)} from {N(targetId)})",
                AgentTool.OfferDeal => $"OfferDeal({N(targetId)}: {deal?.Describe(world)})",
                AgentTool.OfferPromise => $"OfferPromise({N(targetId)}: {term?.ToDsl(targetId)})",
                AgentTool.AcceptPromise => $"AcceptPromise({promiseId})",
                AgentTool.RejectPromise => $"RejectPromise({promiseId})",
                AgentTool.ShareInformation => $"ShareInformation({N(targetId)}: {(claim != null ? ClaimText.Describe(claim, world) : "?")})",
                AgentTool.OperateInteractable => $"Operate({targetId})",
                AgentTool.Speak => $"Speak(\"{text}\")",
                AgentTool.Wait => $"Wait({seconds:0}s{(string.IsNullOrEmpty(text) ? "" : ", " + text)})",
                AgentTool.Vote => $"Vote({vote} {N(targetId)})",
                AgentTool.Inspect => $"Inspect({targetId})",
                _ => tool.ToString()
            };
        }
    }

    [Serializable]
    public class ToolResult
    {
        public bool ok;
        public string reason;
        public FailureKind failure;
        public string detail;
        public List<string> eventIds = new List<string>();

        public static ToolResult Ok(string detail = null) => new ToolResult { ok = true, detail = detail };
        public static ToolResult Fail(FailureKind kind, string reason) => new ToolResult { ok = false, failure = kind, reason = reason };
    }

    /// <summary>The NPC's physical side (NavMesh, speech bubble). Faked in EditMode tests.</summary>
    public interface IAgentBody
    {
        Vector3 Position { get; }
        bool CanReach(Vector3 destination);
        bool MoveTo(Vector3 destination);
        bool IsMoving { get; }
        void Stop();
        void Say(string text);
        void SetIdleRoutine(bool active);
    }

    /// <summary>Lets the toolbox ask ANOTHER agent to decide on a request / deal / promise (each agent decides for itself).</summary>
    public interface IAgentResponder
    {
        DealResponse RespondToDeal(DealOffer offer);
        bool RespondToPromise(PromiseRecord promise, out string reason);
    }

    public class DealResponse
    {
        public bool accepted;
        public DealOffer terms;        // the (possibly counter-) offer the responder agrees to
        public string reason;
        public float responderGain, proposerGainEstimate, nashProduct;
        public string option;          // gift / lend / swap / vote_promise
    }
}

using LiftPact.Agents.Beliefs;
using LiftPact.World;

namespace LiftPact.Agents.Promises
{
    public enum Verdict { None, Fulfilled, Broken, Impossible, Expired }

    public class MonitorContext
    {
        public WorldState world;
        public IClaimLookup claims;
    }

    /// <summary>
    /// Runtime monitor for one commitment term (in the spirit of LTL runtime verification, Bauer et al. 2011):
    /// a tiny state machine fed with WorldEvents that reaches a final verdict. One subclass per term type.
    /// The performer is who owes the action; the beneficiary is who it is owed to.
    /// </summary>
    public abstract class PromiseMonitor
    {
        protected readonly CommitmentTerm term;
        protected readonly string performer;
        protected readonly string beneficiary;

        public string State { get; protected set; } = "watching";
        public string Reason { get; protected set; }

        protected PromiseMonitor(CommitmentTerm term, string performer, string beneficiary)
        {
            this.term = term;
            this.performer = performer;
            this.beneficiary = beneficiary;
        }

        protected string Target => string.IsNullOrEmpty(term.targetCharacterId) ? beneficiary : term.targetCharacterId;

        /// <summary>Checks the current world when the promise becomes active (e.g. already standing in the room).</summary>
        public virtual Verdict OnActivate(MonitorContext ctx) => Verdict.None;

        public Verdict OnEvent(WorldEvent e, MonitorContext ctx)
        {
            var v = Check(e, ctx);
            if (v != Verdict.None) return Done(v);
            if (DeadlineReached(e, ctx)) return Done(OnDeadline());
            return Verdict.None;
        }

        public Verdict OnTick(float gameTime) =>
            term.deadline.kind == DeadlineKind.AtTime && gameTime >= term.deadline.time ? Done(OnDeadline()) : Verdict.None;

        /// <summary>End of round = every remaining deadline has passed.</summary>
        public Verdict OnRoundEnd() => Done(OnDeadline());

        protected abstract Verdict Check(WorldEvent e, MonitorContext ctx);

        /// <summary>Prohibitions are kept if nothing happened; positive obligations expire.</summary>
        protected virtual Verdict OnDeadline()
        {
            Reason = term.IsProhibition ? "deadline passed without a violation" : "deadline passed and it never happened";
            return term.IsProhibition ? Verdict.Fulfilled : Verdict.Expired;
        }

        private bool DeadlineReached(WorldEvent e, MonitorContext ctx)
        {
            var d = term.deadline;
            return (d.kind == DeadlineKind.BeforeEvent && e.type == d.eventType) ||
                   (d.kind == DeadlineKind.BeforeFlag && ctx.world.HasFlag(d.flag));
        }

        private Verdict Done(Verdict v)
        {
            if (v != Verdict.None) State = v.ToString().ToLowerInvariant();
            return v;
        }

        public static PromiseMonitor Create(CommitmentTerm term, string performer, string beneficiary)
        {
            switch (term.type)
            {
                case CommitmentType.GIVE: return new GiveMonitor(term, performer, beneficiary);
                case CommitmentType.RETURN: return new GiveMonitor(term, performer, beneficiary);
                case CommitmentType.NOT_GIVE: return new NotGiveMonitor(term, performer, beneficiary);
                case CommitmentType.SUPPORT_VOTE: return new VoteMonitor(term, performer, beneficiary, support: true);
                case CommitmentType.REJECT_VOTE: return new VoteMonitor(term, performer, beneficiary, support: false);
                case CommitmentType.DO_TASK: return new DoTaskMonitor(term, performer, beneficiary);
                case CommitmentType.MEET: return new MeetMonitor(term, performer, beneficiary);
                case CommitmentType.NOT_REVEAL: return new NotRevealMonitor(term, performer, beneficiary);
                case CommitmentType.UNLOCK_FOR: return new UnlockForMonitor(term, performer, beneficiary);
            }
            return null;
        }
    }

    /// <summary>GIVE / RETURN: hand the item to the target.</summary>
    public class GiveMonitor : PromiseMonitor
    {
        public GiveMonitor(CommitmentTerm t, string p, string b) : base(t, p, b) { }

        protected override Verdict Check(WorldEvent e, MonitorContext ctx)
        {
            if (e.itemId != term.itemId) return Verdict.None;
            switch (e.type)
            {
                case WorldEventType.ItemGiven when e.actorId == performer && e.targetId == Target:
                    Reason = "gave it as promised"; return Verdict.Fulfilled;
                case WorldEventType.ItemGiven when e.actorId == performer:
                    Reason = $"gave it to {e.targetId} instead"; return Verdict.Broken;
                case WorldEventType.ItemGiven when e.targetId == Target:
                    Reason = $"{e.actorId} gave it first"; return Verdict.Impossible;
                case WorldEventType.ItemInstalled when e.actorId == performer:
                    Reason = "used the item instead of handing it over"; return Verdict.Broken;
                case WorldEventType.ItemInstalled:
                    Reason = $"{e.actorId} installed the item"; return Verdict.Impossible;
                case WorldEventType.ItemDropped when e.actorId == performer:
                    Reason = "dropped the item instead"; return Verdict.Broken;
            }
            return Verdict.None;
        }
    }

    /// <summary>NOT_GIVE: don't give the item to anyone but the creditor (or not to one specific character).</summary>
    public class NotGiveMonitor : PromiseMonitor
    {
        public NotGiveMonitor(CommitmentTerm t, string p, string b) : base(t, p, b) { }

        protected override Verdict Check(WorldEvent e, MonitorContext ctx)
        {
            if (e.type != WorldEventType.ItemGiven || e.actorId != performer || e.itemId != term.itemId) return Verdict.None;
            bool forbidden = string.IsNullOrEmpty(term.targetCharacterId) ? e.targetId != beneficiary : e.targetId == term.targetCharacterId;
            if (!forbidden) return Verdict.None;
            Reason = $"gave it to {e.targetId}";
            return Verdict.Broken;
        }
    }

    /// <summary>SUPPORT_VOTE / REJECT_VOTE: the finale's VoteCast(detail = "Support" | "Reject").</summary>
    public class VoteMonitor : PromiseMonitor
    {
        private readonly bool support;
        public VoteMonitor(CommitmentTerm t, string p, string b, bool support) : base(t, p, b) { this.support = support; }

        protected override Verdict Check(WorldEvent e, MonitorContext ctx)
        {
            if (e.type != WorldEventType.VoteCast || e.actorId != performer || e.targetId != Target) return Verdict.None;
            bool votedSupport = e.detail == "Support";
            Reason = $"voted {e.detail}";
            return votedSupport == support ? Verdict.Fulfilled : Verdict.Broken;
        }
    }

    /// <summary>DO_TASK: complete the repair yourself.</summary>
    public class DoTaskMonitor : PromiseMonitor
    {
        public DoTaskMonitor(CommitmentTerm t, string p, string b) : base(t, p, b) { }

        protected override Verdict Check(WorldEvent e, MonitorContext ctx)
        {
            if (e.type != WorldEventType.RepairCompleted || e.targetId != term.taskId) return Verdict.None;
            if (e.actorId == performer) { Reason = "did the repair"; return Verdict.Fulfilled; }
            Reason = $"{e.actorId} did it first";
            return Verdict.Impossible;
        }
    }

    /// <summary>MEET: be in the room before the deadline.</summary>
    public class MeetMonitor : PromiseMonitor
    {
        public MeetMonitor(CommitmentTerm t, string p, string b) : base(t, p, b) { }

        public override Verdict OnActivate(MonitorContext ctx)
        {
            if (ctx.world.GetCharacterRoom(performer) != term.roomId) return Verdict.None;
            Reason = "was already there";
            State = "fulfilled";
            return Verdict.Fulfilled;
        }

        protected override Verdict Check(WorldEvent e, MonitorContext ctx)
        {
            if (e.type != WorldEventType.RoomEntered || e.actorId != performer || e.roomId != term.roomId) return Verdict.None;
            Reason = "showed up";
            return Verdict.Fulfilled;
        }
    }

    /// <summary>NOT_REVEAL: telling the fact (a claim with the same belief key) breaks it.</summary>
    public class NotRevealMonitor : PromiseMonitor
    {
        public NotRevealMonitor(CommitmentTerm t, string p, string b) : base(t, p, b) { }

        protected override Verdict Check(WorldEvent e, MonitorContext ctx)
        {
            if (e.type != WorldEventType.ClaimShared || e.actorId != performer) return Verdict.None;
            if (!string.IsNullOrEmpty(term.targetCharacterId) && e.targetId != term.targetCharacterId) return Verdict.None;
            var claim = ctx.claims?.GetClaim(e.claimId);
            if (claim == null || claim.Key != term.factClaimId) return Verdict.None;
            Reason = $"told {e.targetId}";
            return Verdict.Broken;
        }
    }

    /// <summary>UNLOCK_FOR: unlock the door yourself.</summary>
    public class UnlockForMonitor : PromiseMonitor
    {
        public UnlockForMonitor(CommitmentTerm t, string p, string b) : base(t, p, b) { }

        public override Verdict OnActivate(MonitorContext ctx)
        {
            if (ctx.world.GetDoor(term.doorId) == null || ctx.world.IsDoorLocked(term.doorId)) return Verdict.None;
            Reason = "the door was already open";
            State = "impossible";
            return Verdict.Impossible;
        }

        protected override Verdict Check(WorldEvent e, MonitorContext ctx)
        {
            if (e.type != WorldEventType.DoorUnlocked || e.targetId != term.doorId) return Verdict.None;
            if (e.actorId == performer) { Reason = "unlocked it"; return Verdict.Fulfilled; }
            Reason = $"{e.actorId} unlocked it first";
            return Verdict.Impossible;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Experiments
{
    /// <summary>
    /// The engine's verdict on every promise, in EVERY condition. C−M1, A and B run no monitors, so without this there is no
    /// ground truth to score PSA and FAR against. Same monitor classes as PromiseSystem, fed the same events, but nothing
    /// here publishes an event or touches a PromiseRecord: agents can't perceive it. Metrics code only.
    /// </summary>
    public class ShadowPromises : IDisposable
    {
        private class Entry
        {
            public PromiseRecord promise;
            public PromiseMonitor antecedent, consequent;
            public bool waiting;
            public PromiseStatus status = PromiseStatus.Active;
            public List<string> learners = new List<string>();
            public bool creditorNow;
        }

        private readonly RoundManager round;
        private readonly MonitorContext ctx;
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();

        public ShadowPromises(RoundManager round)
        {
            this.round = round;
            ctx = new MonitorContext { world = round.World, claims = round.Exchange };
            round.Events.OnEvent += OnEvent;
            round.Promises.Changed += OnChanged;
        }

        public void Dispose()
        {
            round.Events.OnEvent -= OnEvent;
            round.Promises.Changed -= OnChanged;
        }

        private void OnChanged(PromiseRecord p)
        {
            if (p.status != PromiseStatus.Active || p.verifiability != Verifiability.Verifiable || entries.ContainsKey(p.promiseId)) return;
            var entry = new Entry { promise = p };
            entries[p.promiseId] = entry;
            if (p.hasAntecedent)
            {
                entry.waiting = true;
                entry.antecedent = PromiseMonitor.Create(p.antecedent, p.promiseeId, p.promisorId);
            }
            else StartConsequent(entry, null);
        }

        private void StartConsequent(Entry entry, WorldEvent cause)
        {
            entry.waiting = false;
            entry.consequent = PromiseMonitor.Create(entry.promise.consequent, entry.promise.promisorId, entry.promise.promiseeId);
            var v = entry.consequent.OnActivate(ctx);
            if (v != Verdict.None) Resolve(entry, ToStatus(v), cause);
        }

        private void OnEvent(WorldEvent e)
        {
            if (PromiseSystem.IsPromiseEvent(e.type)) return;
            foreach (var entry in entries.Values.Where(x => x.status == PromiseStatus.Active).ToList())
            {
                if (entry.waiting)
                {
                    var v = entry.antecedent.OnEvent(e, ctx);
                    if (v == Verdict.Fulfilled) StartConsequent(entry, e);
                    else if (v != Verdict.None) Resolve(entry, PromiseStatus.Cancelled, e);
                }
                else if (entry.consequent != null)
                {
                    var v = entry.consequent.OnEvent(e, ctx);
                    if (v != Verdict.None) Resolve(entry, ToStatus(v), e);
                }
            }
        }

        public void Tick(float gameTime)
        {
            foreach (var entry in entries.Values.Where(x => x.status == PromiseStatus.Active).ToList())
            {
                if (entry.waiting)
                {
                    if (entry.antecedent.OnTick(gameTime) != Verdict.None) Resolve(entry, PromiseStatus.Cancelled, null);
                }
                else if (entry.consequent != null)
                {
                    var v = entry.consequent.OnTick(gameTime);
                    if (v != Verdict.None) Resolve(entry, ToStatus(v), null);
                }
            }
        }

        /// <summary>Round-end semantics, as PromiseSystem.FinalizeRound. Called after the finale, for the agreement check only.</summary>
        public void FinalizeRound()
        {
            foreach (var entry in entries.Values.Where(x => x.status == PromiseStatus.Active).ToList())
            {
                if (entry.waiting) Resolve(entry, PromiseStatus.Cancelled, null);
                else if (entry.consequent != null) Resolve(entry, ToStatus(entry.consequent.OnRoundEnd()), null);
            }
        }

        private static void Resolve(Entry entry, PromiseStatus status, WorldEvent cause)
        {
            entry.status = status;
            entry.learners = PromiseSystem.WhoLearnsVerdict(entry.promise, status, cause, out entry.creditorNow);
        }

        private static PromiseStatus ToStatus(Verdict v) => v switch
        {
            Verdict.Fulfilled => PromiseStatus.Fulfilled,
            Verdict.Broken => PromiseStatus.Broken,
            Verdict.Impossible => PromiseStatus.Impossible,
            _ => PromiseStatus.Expired,
        };

        // ================================================================== queries

        public IEnumerable<PromiseRecord> Promises => entries.Values.Select(e => e.promise);

        /// <summary>The engine's verdict so far (Active = none yet). Unverifiable promises never have one.</summary>
        public PromiseStatus StatusOf(PromiseRecord p) => p != null && entries.TryGetValue(p.promiseId, out var e) ? e.status : PromiseStatus.Active;

        /// <summary>
        /// May this NPC know the verdict? The same observability rule as PromiseSystem: it witnessed the decisive event and knew
        /// the promise, or the outcome is self-evident to the creditor (a broken GIVE/RETURN once the deadline passed or the
        /// item got used). Hearing about it through gossip is checked separately, by the caller.
        /// </summary>
        public bool Witnessed(PromiseRecord p, string npc, float now)
        {
            if (p == null || !entries.TryGetValue(p.promiseId, out var e) || e.status == PromiseStatus.Active) return false;
            if (e.learners.Contains(npc)) return true;
            if (npc != p.promiseeId || e.status != PromiseStatus.Broken) return false;
            var term = p.consequent;
            if (term.type != CommitmentType.GIVE && term.type != CommitmentType.RETURN) return false;
            bool deadlinePassed = term.deadline != null && term.deadline.kind == DeadlineKind.AtTime && now >= term.deadline.time;
            return deadlinePassed || round.World.GetItem(term.itemId)?.installedIn != null;
        }

        /// <summary>Promises where the shadow disagrees with PromiseSystem's real verdict (0 expected wherever real monitors run).</summary>
        public int MismatchesWithEngine() =>
            entries.Values.Count(e => round.Promises.IsMonitored(e.promise) && e.promise.status != e.status);
    }
}

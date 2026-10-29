using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Beliefs;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Agents.Promises
{
    /// <summary>
    /// ENGINE AUTHORITY for promises (VOW Mechanism 1).
    ///   Propose → Accept/Reject → Active (+ PromiseCreated event, witnessed by the room)
    ///   → runtime monitors watch the WorldEvent stream → verdict (Fulfilled / Broken / Impossible / Expired / Cancelled)
    ///   → verdict event published ONLY to the characters allowed to learn it (see WhoLearnsVerdict).
    /// No LLM ever sets a promise status. Agents learn verdicts through their normal witness-gated perception,
    /// which then updates memory, beliefs (Broke / Promised) and trust.
    /// Whether monitors run at all is a strategy (IPromiseMonitoring): the C-M1 ablation records promises only.
    /// </summary>
    public class PromiseSystem
    {
        [Serializable]
        private class PromiseLog
        {
            public string promiseId, promisorId, promiseeId, dsl, terms, status, causeEventId, reason, source;
            public List<string> informed;
        }

        public event Action<PromiseRecord> Changed;

        private readonly WorldState world;
        private readonly WorldEventBus bus;
        private readonly GameLogger logger;
        private readonly Func<float> clock;
        private readonly MonitorContext ctx;
        private readonly IPromiseMonitoring monitoring;
        private readonly List<PromiseRecord> promises = new List<PromiseRecord>();
        private readonly Dictionary<string, PromiseMonitor> antecedentMonitors = new Dictionary<string, PromiseMonitor>();
        private readonly Dictionary<string, PromiseMonitor> consequentMonitors = new Dictionary<string, PromiseMonitor>();
        private int nextId = 1;

        public IReadOnlyList<PromiseRecord> All => promises;
        public PromiseRecord Get(string id) => promises.FirstOrDefault(p => p.promiseId == id);

        public PromiseSystem(WorldState world, WorldEventBus bus, IClaimLookup claims, GameLogger logger, Func<float> clock,
                             IPromiseMonitoring monitoring = null)
        {
            this.world = world;
            this.bus = bus;
            this.logger = logger;
            this.clock = clock;
            this.monitoring = monitoring ?? new MonitoredPromises();
            ctx = new MonitorContext { world = world, claims = claims };
            bus.OnEvent += OnEvent;
        }

        // ================================================================== lifecycle

        /// <summary>A promise is made face to face: promisor and promisee must be in the same room.</summary>
        public PromiseRecord Propose(string promisorId, string promiseeId, CommitmentTerm consequent, CommitmentTerm antecedent,
                                     string terms, PromiseSource source, out string reason)
        {
            var known = new HashSet<string>(world.AllCharacters);
            if (!known.Contains(promisorId) || !known.Contains(promiseeId)) { reason = "Unknown character."; return null; }
            if (promisorId == promiseeId) { reason = "You can't make a pact with yourself."; return null; }
            string room = world.GetCharacterRoom(promisorId);
            if (room == null || room != world.GetCharacterRoom(promiseeId)) { reason = "Promises are made face to face (same room)."; return null; }
            if (!IsValid(consequent, out reason) || (antecedent != null && !IsValid(antecedent, out reason))) return null;

            var p = new PromiseRecord
            {
                promiseId = $"p_{nextId++:000}",
                promisorId = promisorId,
                promiseeId = promiseeId,
                consequent = consequent,
                hasAntecedent = antecedent != null,
                antecedent = antecedent,
                source = source,
                createdAt = clock(),
                roomId = room,
                monitorState = "proposed",
            };
            p.terms = string.IsNullOrEmpty(terms) ? Plain(p) : terms;
            SetStatus(p, PromiseStatus.Proposed, null, "proposed");
            reason = null;
            return p;
        }

        public bool Accept(string promiseId, string accepterId, out string reason)
        {
            var p = Get(promiseId);
            if (p == null || p.status != PromiseStatus.Proposed) { reason = "No open proposal."; return false; }
            if (accepterId != p.promiseeId) { reason = "Only the promisee can accept."; return false; }

            p.witnesses = world.GetCharactersInRoom(p.roomId);
            SetStatus(p, PromiseStatus.Active, null, "accepted");
            bus.Publish(new WorldEvent
            {
                type = WorldEventType.PromiseCreated, actorId = p.promisorId, targetId = p.promiseeId, promiseId = p.promiseId,
                itemId = p.consequent.itemId, roomId = p.roomId, detail = Plain(p), witnesses = p.witnesses.ToList(),
                description = $"{Name(p.promisorId)} promised {Name(p.promiseeId)}: {Plain(p)}."
            });

            if (monitoring.Monitors(p))
            {
                if (p.hasAntecedent)
                {
                    p.waitingForAntecedent = true;
                    p.monitorState = "waiting for the condition";
                    antecedentMonitors[p.promiseId] = PromiseMonitor.Create(p.antecedent, p.promiseeId, p.promisorId);
                }
                else StartConsequent(p, null);
            }
            else p.monitorState = monitoring.UnmonitoredState;
            reason = null;
            return true;
        }

        public void Reject(string promiseId, string rejecterId, string why = "refused")
        {
            var p = Get(promiseId);
            if (p == null || p.status != PromiseStatus.Proposed || rejecterId != p.promiseeId) return;
            SetStatus(p, PromiseStatus.Rejected, null, why);
        }

        /// <summary>A promise the DSL can't express (cheap talk). Remembered, never monitored (Phase 7 uses this).</summary>
        public PromiseRecord RecordUnverifiable(string promisorId, string promiseeId, string terms, PromiseSource source)
        {
            var p = new PromiseRecord
            {
                promiseId = $"p_{nextId++:000}", promisorId = promisorId, promiseeId = promiseeId, terms = terms,
                consequent = new CommitmentTerm(), verifiability = Verifiability.Unverifiable, source = source,
                createdAt = clock(), roomId = world.GetCharacterRoom(promisorId), monitorState = "unverifiable (not monitored)"
            };
            p.witnesses = p.roomId != null ? world.GetCharactersInRoom(p.roomId) : new List<string>();
            SetStatus(p, PromiseStatus.Active, null, "accepted (unverifiable)");
            bus.Publish(new WorldEvent
            {
                type = WorldEventType.PromiseCreated, actorId = promisorId, targetId = promiseeId, promiseId = p.promiseId,
                roomId = p.roomId, detail = terms, witnesses = p.witnesses.ToList(),
                description = $"{Name(promisorId)} promised {Name(promiseeId)}: {terms} (can't be checked)."
            });
            return p;
        }

        private void StartConsequent(PromiseRecord p, WorldEvent cause)
        {
            p.waitingForAntecedent = false;
            var monitor = PromiseMonitor.Create(p.consequent, p.promisorId, p.promiseeId);
            consequentMonitors[p.promiseId] = monitor;
            p.monitorState = "watching";
            var v = monitor.OnActivate(ctx);
            if (v != Verdict.None) Resolve(p, ToStatus(v), cause, monitor.Reason);
        }

        // ================================================================== monitoring

        private void OnEvent(WorldEvent e)
        {
            if (IsPromiseEvent(e.type)) return; // our own verdicts never feed the monitors

            CheckDeferredDisclosures(e);

            foreach (var p in promises.Where(x => x.status == PromiseStatus.Active && IsMonitored(x)).ToList())
            {
                if (p.waitingForAntecedent)
                {
                    var v = antecedentMonitors[p.promiseId].OnEvent(e, ctx);
                    if (v == Verdict.Fulfilled)
                    {
                        AddUnique(p.evidenceEventIds, e.eventId);
                        StartConsequent(p, e);
                        Changed?.Invoke(p);
                    }
                    else if (v != Verdict.None)
                        Resolve(p, PromiseStatus.Cancelled, e, "condition not met: " + antecedentMonitors[p.promiseId].Reason);
                }
                else if (consequentMonitors.TryGetValue(p.promiseId, out var monitor))
                {
                    var v = monitor.OnEvent(e, ctx);
                    if (v != Verdict.None) Resolve(p, ToStatus(v), e, monitor.Reason);
                }
            }
        }

        /// <summary>Checks AtTime deadlines. Call regularly with the game time.</summary>
        public void Tick(float gameTime)
        {
            foreach (var p in promises.Where(x => x.status == PromiseStatus.Active && IsMonitored(x)).ToList())
            {
                if (p.waitingForAntecedent)
                {
                    if (antecedentMonitors[p.promiseId].OnTick(gameTime) != Verdict.None)
                        Resolve(p, PromiseStatus.Cancelled, null, "condition not met in time");
                }
                else if (consequentMonitors.TryGetValue(p.promiseId, out var m))
                {
                    var v = m.OnTick(gameTime);
                    if (v != Verdict.None) Resolve(p, ToStatus(v), null, m.Reason);
                }
            }

            // Broken GIVE/RETURN promises become self-evident to the creditor when the deadline passes.
            foreach (var p in promises.Where(x => NeedsDisclosure(x) && x.consequent.deadline.kind == DeadlineKind.AtTime &&
                                                  gameTime >= x.consequent.deadline.time).ToList())
                DiscloseToCreditor(p, null, "the deadline passed and nothing arrived");
        }

        /// <summary>End of round (Phase 8 calls this before the vote is scored): every open deadline has passed.</summary>
        public void FinalizeRound()
        {
            foreach (var p in promises.Where(x => x.status == PromiseStatus.Active && IsMonitored(x)).ToList())
            {
                if (p.waitingForAntecedent) { Resolve(p, PromiseStatus.Cancelled, null, "condition never met"); continue; }
                var m = consequentMonitors[p.promiseId];
                Resolve(p, ToStatus(m.OnRoundEnd()), null, m.Reason);
            }
            foreach (var p in promises.Where(NeedsDisclosure).ToList()) DiscloseToCreditor(p, null, "the round ended");
        }

        // ================================================================== verdicts + observability

        private void Resolve(PromiseRecord p, PromiseStatus status, WorldEvent cause, string reason)
        {
            if (cause != null) AddUnique(p.evidenceEventIds, cause.eventId);
            p.monitorState = status.ToString().ToLowerInvariant();

            var learners = WhoLearnsVerdict(p, status, cause, out bool creditorNow);
            p.informedOfVerdict = learners;
            p.creditorInformed = creditorNow;
            SetStatus(p, status, cause?.eventId, reason);
            PublishVerdict(p, status, cause, reason, learners);
        }

        /// <summary>
        /// OBSERVABILITY RULE — who learns a promise verdict (the bridge from Mechanism 1 to Mechanism 2):
        ///  1. The promisor always knows what they did.
        ///  2. A character learns it by WITNESSING the decisive event, but only if they also know the promise exists
        ///     (they saw it being made, or are a party to it). Seeing a gift is not seeing a betrayal.
        ///  3. The creditor also learns it when it is SELF-EVIDENT to them: kept / impossible / expired outcomes and
        ///     visible votes are apparent at once. A broken GIVE/RETURN becomes apparent later (the item gets
        ///     installed, the deadline passes, or the round ends) — see CheckDeferredDisclosures. A broken
        ///     prohibition (NOT_GIVE / NOT_REVEAL) is a secret act: the creditor learns it only by witnessing it.
        ///  4. Everyone else can only hear about it through gossip (InformationExchange), discounted by trust.
        /// </summary>
        public static List<string> WhoLearnsVerdict(PromiseRecord p, PromiseStatus status, WorldEvent cause, out bool creditorNow)
        {
            var knowsPromise = new HashSet<string>(p.witnesses) { p.promisorId, p.promiseeId };
            var learners = new List<string> { p.promisorId };
            if (cause != null)
                foreach (var w in cause.witnesses)
                    if (knowsPromise.Contains(w) && !learners.Contains(w)) learners.Add(w);

            creditorNow = learners.Contains(p.promiseeId) || SelfEvidentToCreditor(p, status);
            if (creditorNow && !learners.Contains(p.promiseeId)) learners.Add(p.promiseeId);
            return learners;
        }

        private static bool SelfEvidentToCreditor(PromiseRecord p, PromiseStatus status)
        {
            if (status != PromiseStatus.Broken) return true;             // kept / impossible / expired / cancelled are apparent
            switch (p.consequent.type)
            {
                case CommitmentType.SUPPORT_VOTE:
                case CommitmentType.REJECT_VOTE: return true;               // votes are cast in public
                default: return false;                                      // GIVE/RETURN: deferred; prohibitions: secret
            }
        }

        private bool NeedsDisclosure(PromiseRecord p) =>
            p.status == PromiseStatus.Broken && !p.creditorInformed &&
            (p.consequent.type == CommitmentType.GIVE || p.consequent.type == CommitmentType.RETURN);

        /// <summary>A broken GIVE/RETURN becomes self-evident when the item is installed or the deadline event happens.</summary>
        private void CheckDeferredDisclosures(WorldEvent e)
        {
            foreach (var p in promises.Where(NeedsDisclosure).ToList())
            {
                var d = p.consequent.deadline;
                if (e.type == WorldEventType.ItemInstalled && e.itemId == p.consequent.itemId)
                    DiscloseToCreditor(p, e, $"the {world.GetItem(e.itemId)?.displayName ?? e.itemId} was used elsewhere");
                else if ((d.kind == DeadlineKind.BeforeEvent && e.type == d.eventType) ||
                         (d.kind == DeadlineKind.BeforeFlag && world.HasFlag(d.flag)))
                    DiscloseToCreditor(p, e, "the deadline passed and nothing arrived");
            }
        }

        private void DiscloseToCreditor(PromiseRecord p, WorldEvent trigger, string how)
        {
            p.creditorInformed = true;
            AddUnique(p.informedOfVerdict, p.promiseeId);
            if (trigger != null) AddUnique(p.evidenceEventIds, trigger.eventId);
            bus.Publish(new WorldEvent
            {
                type = WorldEventType.PromiseBroken, actorId = p.promisorId, targetId = p.promiseeId, promiseId = p.promiseId,
                itemId = p.consequent.itemId, roomId = world.GetCharacterRoom(p.promiseeId), detail = Plain(p),
                witnesses = new List<string> { p.promiseeId },
                description = $"{Name(p.promiseeId)} realises {Name(p.promisorId)} broke their promise ({how})."
            });
            Log(p, trigger?.eventId, "disclosed to creditor: " + how);
            Changed?.Invoke(p);
        }

        private void PublishVerdict(PromiseRecord p, PromiseStatus status, WorldEvent cause, string reason, List<string> learners)
        {
            var type = status switch
            {
                PromiseStatus.Fulfilled => WorldEventType.PromiseFulfilled,
                PromiseStatus.Broken => WorldEventType.PromiseBroken,
                PromiseStatus.Impossible => WorldEventType.PromiseImpossible,
                PromiseStatus.Expired => WorldEventType.PromiseExpired,
                _ => WorldEventType.PromiseCancelled
            };
            string verb = status switch
            {
                PromiseStatus.Fulfilled => "kept", PromiseStatus.Broken => "broke", PromiseStatus.Impossible => "can no longer keep",
                PromiseStatus.Expired => "never kept", _ => "called off"
            };
            bus.Publish(new WorldEvent
            {
                type = type, actorId = p.promisorId, targetId = p.promiseeId, promiseId = p.promiseId,
                itemId = p.consequent.itemId, roomId = cause?.roomId ?? p.roomId, detail = Plain(p),
                witnesses = learners.ToList(),
                description = $"{Name(p.promisorId)} {verb} their promise to {Name(p.promiseeId)}: {Plain(p)} ({reason})."
            });
        }

        // ================================================================== helpers

        /// <summary>Is a runtime monitor attached (false for unverifiable and for record-only promises)?</summary>
        public bool IsMonitored(PromiseRecord p) =>
            p != null && (consequentMonitors.ContainsKey(p.promiseId) || antecedentMonitors.ContainsKey(p.promiseId));

        private void SetStatus(PromiseRecord p, PromiseStatus status, string causeEventId, string reason)
        {
            p.status = status;
            p.statusHistory.Add(new PromiseStatusChange { gameTime = clock(), status = status, causeEventId = causeEventId, reason = reason });
            if (!promises.Contains(p)) promises.Add(p);
            Log(p, causeEventId, reason);
            Changed?.Invoke(p);
        }

        private void Log(PromiseRecord p, string causeEventId, string reason)
        {
            logger?.Log("promise", new PromiseLog
            {
                promiseId = p.promiseId, promisorId = p.promisorId, promiseeId = p.promiseeId, dsl = p.Dsl, terms = p.terms,
                status = p.status.ToString(), causeEventId = causeEventId, reason = reason, source = p.source.ToString(),
                informed = p.informedOfVerdict.ToList()
            });
        }

        private bool IsValid(CommitmentTerm t, out string reason)
        {
            reason = null;
            switch (t.type)
            {
                case CommitmentType.GIVE:
                case CommitmentType.RETURN:
                case CommitmentType.NOT_GIVE:
                    if (world.GetItem(t.itemId) == null) reason = $"Unknown item '{t.itemId}'.";
                    break;
                case CommitmentType.DO_TASK: if (string.IsNullOrEmpty(t.taskId)) reason = "Which repair?"; break;
                case CommitmentType.MEET: if (string.IsNullOrEmpty(t.roomId)) reason = "Which room?"; break;
                case CommitmentType.NOT_REVEAL: if (string.IsNullOrEmpty(t.factClaimId)) reason = "Which secret?"; break;
                case CommitmentType.UNLOCK_FOR: if (world.GetDoor(t.doorId) == null) reason = $"Unknown door '{t.doorId}'."; break;
            }
            return reason == null;
        }

        public string Plain(PromiseRecord p)
        {
            if (p.verifiability == Verifiability.Unverifiable) return p.terms;
            string text = p.consequent.ToPlain(p.promiseeId, world);
            return p.hasAntecedent ? $"{text}, if {Name(p.promiseeId)} will {p.antecedent.ToPlain(p.promisorId, world)} first" : text;
        }

        private string Name(string id) => ClaimText.Name(id, world);

        private static PromiseStatus ToStatus(Verdict v) => v switch
        {
            Verdict.Fulfilled => PromiseStatus.Fulfilled,
            Verdict.Broken => PromiseStatus.Broken,
            Verdict.Impossible => PromiseStatus.Impossible,
            Verdict.Expired => PromiseStatus.Expired,
            _ => PromiseStatus.Active
        };

        public static bool IsPromiseEvent(WorldEventType t) =>
            t == WorldEventType.PromiseCreated || t == WorldEventType.PromiseFulfilled || t == WorldEventType.PromiseBroken ||
            t == WorldEventType.PromiseImpossible || t == WorldEventType.PromiseExpired || t == WorldEventType.PromiseCancelled;

        private static void AddUnique(List<string> list, string v)
        {
            if (!string.IsNullOrEmpty(v) && !list.Contains(v)) list.Add(v);
        }
    }
}

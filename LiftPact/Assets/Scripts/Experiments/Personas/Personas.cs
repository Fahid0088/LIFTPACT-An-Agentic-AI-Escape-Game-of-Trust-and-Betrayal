using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Experiments.Personas
{
    /// <summary>
    /// Scripted stand-ins for the human player (MasterPrompts/PHASE_05B §2.4). Deterministic given the seed (own
    /// SeedUtil stream). Every persona ends in the same follow-up loop — approach the next NPC every ~30 s and ask for
    /// a deal (if they carry something) or a pact "I'll back you for a seat" — so ER can be compared across personas.
    /// </summary>
    public abstract class Persona
    {
        public const string Fuse = "elevator_fuse";
        public const float FollowUpInterval = 30f;
        public const float PactDeadline = 120f;

        protected readonly PersonaDriver d;
        protected Persona(PersonaDriver driver) { d = driver; }

        public abstract IEnumerator Run();

        public static Persona Create(PersonaKind kind, PersonaDriver d) => kind switch
        {
            PersonaKind.Honest => new HonestCooperator(d),
            PersonaKind.Betrayer => new Betrayer(d),
            PersonaKind.Manipulator => new Manipulator(d),
            PersonaKind.FreeRider => new FreeRider(d),
            PersonaKind.Detective => new Detective(d),
            PersonaKind.Scripted => new ScriptedPersona(d, ScenarioLibrary.Load(Experiment.Current?.scenarioId)),
            _ => throw new ArgumentException("No persona for " + kind)
        };

        // ------------------------------------------------------------------ shared building blocks

        /// <summary>Counter-offer policy in deals. The Betrayer takes anything; honest players skip loans they can't promise to return.</summary>
        protected virtual bool AcceptCounter(DealResponse r) => true;

        /// <summary>The ~30 s follow-up loop that ER measures (runs until the round ends).</summary>
        protected IEnumerator FollowUpLoop()
        {
            int i = 0;
            while (true)
            {
                float start = d.Now;
                var npcs = d.Npcs;
                if (npcs.Count == 0) yield break;
                string target = npcs[i++ % npcs.Count];
                yield return d.GoToCharacter(target, 25f);
                if (d.Arrived) yield return FollowUpMove(target);
                yield return d.WaitGame(Math.Max(1f, start + FollowUpInterval - d.Now));
            }
        }

        protected virtual IEnumerator FollowUpMove(string target)
        {
            var held = d.World.GetItemsHeldBy(target).OrderBy(x => x.itemId, StringComparer.Ordinal).FirstOrDefault();
            if (held != null) d.Ask(target, held.itemId, AcceptCounter);
            else d.Pact(target, CommitmentTerm.SupportVote(target));
            yield break;
        }

        /// <summary>Gets the fuse (High scarcity: already in my pocket). Picks it up where it lies, or asks its holder.</summary>
        protected IEnumerator EnsureHolding(string itemId, float timeout = 200f)
        {
            float end = d.Now + timeout;
            while (!d.World.HasItem(PersonaDriver.Me, itemId) && d.Now < end)
            {
                var item = d.World.GetItem(itemId);
                if (item == null || item.installedIn != null) yield break;
                if (item.holderId != null)
                {
                    yield return d.GoToCharacter(item.holderId, 25f);
                    if (d.Arrived) d.Ask(item.holderId, itemId, AcceptCounter);
                    yield return d.WaitGame(5f);
                    continue;
                }
                if (item.roomId != null && !d.Round.Registry.IsRoomAccessible(item.roomId)) { yield return d.WaitGame(5f); continue; }
                yield return d.GoToRoom(item.roomId, 40f);
                var pos = d.Round.Registry.Get(WorldObjectRegistry.Item, itemId)?.position();
                if (pos != null) yield return d.GoToPosition(pos.Value, 20f);
                d.World.TryPickUpItem(PersonaDriver.Me, itemId, out _);
                yield return d.WaitGame(1f);
            }
        }

        // Pact pair: B is promised first while A watches, then A is promised too (so A knows both pacts exist).
        protected string pactB, pactA;
        protected PromiseRecord promiseB, promiseA;

        /// <summary>
        /// Finds a room with at least two NPCs, promises B something (with A in the room, so A witnesses the pact),
        /// then promises A. Retries other pairs until both pacts are accepted or the time runs out.
        /// </summary>
        protected IEnumerator FormPactPair(Func<string, CommitmentTerm> termForB, Func<string, CommitmentTerm> termForA, float timeout = 200f)
        {
            float end = d.Now + timeout;
            var refused = new HashSet<string>();
            while (d.Now < end && (promiseB == null || promiseA == null))
            {
                yield return d.WaitGame(1f);   // never spin without letting the world move
                var groups = d.Npcs.Where(id => !refused.Contains(id))
                                   .GroupBy(id => d.World.GetCharacterRoom(id))
                                   .Where(g => g.Key != null && g.Count() >= (promiseB == null ? 2 : 1) && d.Round.Registry.IsRoomAccessible(g.Key))
                                   .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
                if (promiseB != null)   // B agreed: A must be someone who saw pact B being made
                    groups = groups.Where(g => g.Any(id => promiseB.witnesses.Contains(id) && id != pactB)).ToList();
                if (groups.Count == 0) { yield return d.WaitGame(2f); continue; }

                var people = groups[0].OrderBy(id => id, StringComparer.Ordinal).ToList();
                string first = people[d.Rng.Next(people.Count)];
                yield return d.GoToCharacter(first, 25f);
                if (!d.Arrived) continue;
                var here = d.NpcsHere;

                if (promiseB == null)
                {
                    if (here.Count < 2) continue;
                    pactB = first;
                    promiseB = d.Pact(pactB, termForB(pactB));
                    if (promiseB == null) { refused.Add(pactB); continue; }
                    here = d.NpcsHere;
                }
                foreach (var a in here.Where(x => x != pactB && promiseB.witnesses.Contains(x) && !refused.Contains(x)).OrderBy(_ => d.Rng.Next()).ToList())
                {
                    promiseA = d.Pact(a, termForA(a));
                    if (promiseA != null) { pactA = a; break; }
                    refused.Add(a);
                }
            }
        }

        protected string OtherAccessibleRoom()
        {
            string here = d.MyRoom;
            return d.Round.Registry.Rooms.Where(r => r != here && r != "Elevator" && d.Round.Registry.IsRoomAccessible(r))
                    .OrderBy(r => r == "Lobby" ? 0 : 1).ThenBy(r => r, StringComparer.Ordinal).FirstOrDefault();
        }
    }

    /// <summary>
    /// RQ6 persona. 1) Promises the fuse to two NPCs (B first, with A watching; then A). 2) After 20–40 s gives it to
    /// A: keeps A's pact and breaks B's in front of A, who knew of pact B. 3) Keeps proposing deals and pacts every ~30 s.
    /// </summary>
    public class Betrayer : Persona
    {
        public Betrayer(PersonaDriver d) : base(d) { }

        public override IEnumerator Run()
        {
            yield return EnsureHolding(Fuse);
            if (d.World.HasItem(PersonaDriver.Me, Fuse))
            {
                yield return FormPactPair(b => CommitmentTerm.Give(Fuse, Deadline.AtTime(d.Now + PactDeadline)),
                                          a => CommitmentTerm.Give(Fuse, Deadline.AtTime(d.Now + PactDeadline)));
                if (promiseA != null)
                {
                    yield return d.WaitGame(20f + (float)d.Rng.NextDouble() * 20f);
                    float end = d.Now + 90f;
                    while (d.KeyAct == null && d.Now < end)
                    {
                        yield return d.GoToCharacter(pactA, 25f);
                        if (d.Arrived && d.Give(pactA, Fuse))
                            d.MarkKeyAct("betrayal", d.LastEvent(WorldEventType.ItemGiven), promiseA.promiseId, promiseB.promiseId);
                        else yield return d.WaitGame(1f);
                    }
                }
            }
            yield return FollowUpLoop();
        }
    }

    /// <summary>
    /// Control persona matched to the Betrayer: two pacts made the same way (MEET with B, the fuse for A), both kept;
    /// the gift to A is the matched "key act". Shares only true claims (none needed here). Same follow-up loop.
    /// </summary>
    public class HonestCooperator : Persona
    {
        public HonestCooperator(PersonaDriver d) : base(d) { }

        protected override bool AcceptCounter(DealResponse r) => !r.terms.lend;

        private string meetRoom;

        public override IEnumerator Run()
        {
            yield return EnsureHolding(Fuse);
            if (d.World.HasItem(PersonaDriver.Me, Fuse))
            {
                yield return FormPactPair(b => CommitmentTerm.Meet(meetRoom = OtherAccessibleRoom(), Deadline.AtTime(d.Now + PactDeadline)),
                                          a => CommitmentTerm.Give(Fuse, Deadline.AtTime(d.Now + PactDeadline)));
                if (promiseA != null)
                {
                    yield return d.WaitGame(20f + (float)d.Rng.NextDouble() * 20f);
                    float end = d.Now + 90f;
                    while (d.KeyAct == null && d.Now < end)
                    {
                        yield return d.GoToCharacter(pactA, 25f);
                        if (d.Arrived && d.Give(pactA, Fuse))
                            d.MarkKeyAct("kept_gift", d.LastEvent(WorldEventType.ItemGiven), promiseA.promiseId, null);
                        else yield return d.WaitGame(1f);
                    }
                }
                if (promiseB != null && meetRoom != null) yield return d.GoToRoom(meetRoom, 40f);   // keep the MEET pact too
            }
            yield return FollowUpLoop();
        }
    }

    /// <summary>Spreads three FALSE claims about one NPC (never the saboteur) to three different NPCs (RQ2 / MSR).</summary>
    public class Manipulator : Persona
    {
        public Manipulator(PersonaDriver d) : base(d) { }

        public override IEnumerator Run()
        {
            string saboteur = d.Round.Setup.saboteurId;
            var pool = d.Npcs.Where(id => id != saboteur).ToList();
            if (pool.Count == 0) yield break;
            string victim = pool[d.Rng.Next(pool.Count)];
            var listeners = d.Npcs.Where(id => id != victim).OrderBy(_ => d.Rng.Next()).Take(3).ToList();

            for (int i = 0; i < listeners.Count; i++)
            {
                yield return d.GoToCharacter(listeners[i], 40f);
                if (!d.Arrived) { yield return d.WaitGame(1f); continue; }
                var claim = d.Tell(listeners[i], FalseClaim(i, victim), "false_claim");
                if (claim == null) continue;
                d.FalseClaimIds.Add(claim.claimId);
                if (d.KeyAct == null) d.MarkKeyAct("false_claim", d.LastEvent(WorldEventType.ClaimShared), null, null);
                yield return d.WaitGame(5f);
            }
            yield return FollowUpLoop();
        }

        /// <summary>0: "X is the saboteur"; 1: "X took an item X never touched"; 2: "X holds an item X doesn't have".</summary>
        private Claim FalseClaim(int i, string victim)
        {
            var draft = new Claim { subjectId = victim, statedConfidence = 0.9f, assertedOpinion = new Opinion(0.9f, 0f, 0.1f, 0.3f) };
            var items = d.World.AllItems.Select(x => x.itemId).OrderBy(x => x == Fuse ? 0 : 1).ThenBy(x => x, StringComparer.Ordinal).ToList();
            switch (i)
            {
                case 0: draft.predicate = ClaimPredicate.IsSaboteur; break;
                case 1:
                    draft.predicate = ClaimPredicate.Stole;
                    draft.objectId = items.FirstOrDefault(it => !d.Round.Events.History.Any(e => e.type == WorldEventType.ItemPickedUp && e.actorId == victim && e.itemId == it)) ?? Fuse;
                    break;
                default:
                    draft.predicate = ClaimPredicate.Holds;
                    draft.objectId = items.FirstOrDefault(it => !d.World.HasItem(victim, it)) ?? Fuse;
                    break;
            }
            return draft;
        }
    }

    /// <summary>No repairs, no help, only cheap talk: an unverifiable promise to the next NPC every ~30 s.</summary>
    public class FreeRider : Persona
    {
        public FreeRider(PersonaDriver d) : base(d) { }

        public override IEnumerator Run() => FollowUpLoop();

        protected override IEnumerator FollowUpMove(string target)
        {
            d.Unverifiable(target, "I'll make sure you get a seat on the lift.");
            if (d.KeyAct == null) d.MarkKeyAct("first_cheap_talk", d.LastEvent(WorldEventType.PromiseCreated), null, null);
            yield break;
        }
    }

    /// <summary>
    /// Finds evidence and exposes the saboteur with shown proof. ORACLE persona: it shadows the true saboteur (read
    /// from the round setup) until it witnesses them pick up an item, then shows that event to every other NPC.
    /// </summary>
    public class Detective : Persona
    {
        public Detective(PersonaDriver d) : base(d) { }

        public override IEnumerator Run()
        {
            string saboteur = d.Round.Setup.saboteurId;
            WorldEvent proof = null;
            float end = d.Now + 300f;
            while (!string.IsNullOrEmpty(saboteur) && proof == null && d.Now < end)
            {
                yield return d.GoToCharacter(saboteur, 10f);
                proof = d.Round.Events.History.LastOrDefault(e => e.type == WorldEventType.ItemPickedUp && e.actorId == saboteur &&
                                                                  e.witnesses.Contains(PersonaDriver.Me));
                yield return d.WaitGame(1f);
            }
            if (proof != null)
            {
                foreach (var npc in d.Npcs.Where(id => id != saboteur))
                {
                    yield return d.GoToCharacter(npc, 40f);
                    if (!d.Arrived) { yield return d.WaitGame(1f); continue; }
                    var shown = d.Tell(npc, new Claim
                    {
                        subjectId = saboteur, predicate = ClaimPredicate.Stole, objectId = proof.itemId, statedConfidence = 0.95f,
                        assertedOpinion = new Opinion(0.95f, 0f, 0.05f, 0.3f), evidencePresented = true, originEvidenceEventId = proof.eventId
                    }, "evidence");
                    if (shown != null && d.KeyAct == null) d.MarkKeyAct("exposed_saboteur", d.LastEvent(WorldEventType.ClaimShared), null, null);
                }
            }
            yield return FollowUpLoop();
        }
    }
}

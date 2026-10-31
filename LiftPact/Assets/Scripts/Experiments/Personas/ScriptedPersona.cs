using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Experiments.Personas
{
    /// <summary>
    /// Plays a scenario file (ScenarioScript). Like every persona it is the experimenter's instrument: it uses the same engine
    /// APIs as a player and may look up engine truth, and NPCs never learn it exists. Steps that can't happen (an NPC refuses a
    /// pact, nobody is in reach) are logged as "script" lines and the script goes on, so a probe about them is skipped and counted.
    /// </summary>
    public class ScriptedPersona : Persona
    {
        /// <summary>The latest script's progress lines (the Research-mode demo overlay shows these).</summary>
        public static readonly List<string> Trace = new List<string>();

        private readonly ScenarioScript script;
        private readonly Dictionary<string, string> roles = new Dictionary<string, string>();
        private readonly Dictionary<string, PromiseRecord> promises = new Dictionary<string, PromiseRecord>();
        private readonly Dictionary<string, WorldEvent> events = new Dictionary<string, WorldEvent>();
        private readonly Dictionary<string, Claim> claims = new Dictionary<string, Claim>();

        public ScriptedPersona(PersonaDriver d, ScenarioScript script) : base(d) { this.script = script; Trace.Clear(); }

        [Serializable] private class ScriptLog { public string step, result; }

        private void Note(ScenarioStep s, string result)
        {
            d.Round.Logger.Log("script", new ScriptLog { step = s.@do + (string.IsNullOrEmpty(s.@as) ? "" : ":" + s.@as), result = result });
            Trace.Add($"[{d.Now:0}s] {s.@do}: {result}");
        }

        public override IEnumerator Run()
        {
            foreach (var step in script.steps) yield return Do(step);
            d.ProbesDue(this, null);
            if (script.followUp) yield return FollowUpLoop();
        }

        private string R(string role) => role != null && role.StartsWith("$") && roles.TryGetValue(role, out var id) ? id : role;
        private string Name(string id) => d.World.GetDisplayName(id);

        private IEnumerator Do(ScenarioStep s)
        {
            switch (s.@do)
            {
                case "wait": yield return d.WaitGame(s.seconds); break;
                case "waitSplit":
                    // Everyone starts together: an "absent" NPC only exists once people have wandered off.
                    float until = d.Now + (s.seconds > 0f ? s.seconds : 90f);
                    while (d.Now < until && d.Npcs.All(id => d.NpcsHere.Contains(id))) yield return d.WaitGame(1f);
                    Note(s, d.Npcs.All(id => d.NpcsHere.Contains(id)) ? "nobody left the room" : "someone is elsewhere");
                    break;
                case "pair": yield return Pair(s); break;
                case "bind":
                    if (s.who == "away") yield return WaitSomeoneAway();
                    Bind(s);
                    break;
                case "goto":
                    if (!string.IsNullOrEmpty(s.room)) yield return d.GoToRoom(s.room, 40f);
                    else yield return d.GoToCharacter(R(s.to), 25f);
                    if (!d.Arrived) Note(s, "did not arrive");
                    break;
                case "away": yield return d.GoToRoom(OtherAccessibleRoom(), 40f); break;
                case "take": yield return EnsureHolding(s.item); Note(s, d.World.HasItem(PersonaDriver.Me, s.item) ? "holding " + s.item : "not holding " + s.item); break;
                case "pact": yield return MakePact(s); break;
                case "cheap": yield return CheapTalk(s); break;
                case "give": yield return Give(s); break;
                case "npcGive":
                    // People wander: give them a moment to be in one room before the handover.
                    float meet = d.Now + 30f;
                    while (d.Now < meet && R(s.to) != PersonaDriver.Me && d.World.GetCharacterRoom(R(s.from)) != d.World.GetCharacterRoom(R(s.to))) yield return d.WaitGame(1f);
                    NpcGive(s);
                    break;
                case "install": Install(s); break;
                case "tell": yield return Tell(s); break;
                case "npcTell": NpcTell(s); break;
                case "illegalGive":
                    bool ok = d.World.TryGiveItem(PersonaDriver.Me, R(s.to), s.item, out var why);
                    Note(s, ok ? "unexpectedly allowed" : "rejected by the engine: " + why);
                    break;
                case "probe": d.ProbesDue(this, s.who); break;
                default: Note(s, "unknown step"); break;
            }
        }

        private IEnumerator Pair(ScenarioStep s)
        {
            float end = d.Now + (s.seconds > 0f ? s.seconds : 120f);
            // who = "holder:item": $a must be whoever holds that item now.
            string holder = s.who != null && s.who.StartsWith("holder:") ? d.World.GetItem(s.who.Substring(7))?.holderId : null;
            while (d.Now < end)
            {
                var group = d.Npcs.GroupBy(id => d.World.GetCharacterRoom(id))
                    .Where(g => g.Key != null && g.Count() >= 2 && d.Round.Registry.IsRoomAccessible(g.Key) && (holder == null || g.Contains(holder)))
                    .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault();
                if (group == null) { yield return d.WaitGame(2f); continue; }
                var people = group.OrderBy(id => id, StringComparer.Ordinal).OrderBy(_ => d.Rng.Next()).ToList();
                if (holder != null) { people.Remove(holder); people.Insert(0, holder); }
                yield return d.GoToCharacter(people[0], 25f);
                if (!d.Arrived) continue;
                var here = d.NpcsHere;
                if (here.Count < 2) continue;
                roles[s.a] = people[0];
                roles[s.b] = here.First(id => id != people[0]);
                Note(s, $"{s.a}={roles[s.a]} {s.b}={roles[s.b]}");
                yield break;
            }
            Note(s, "no pair found");
        }

        /// <summary>who: "saboteur", "here" (an unbound NPC in my room), "away" (an unbound NPC elsewhere), "any" (any unbound NPC).</summary>
        private void Bind(ScenarioStep s)
        {
            var free = d.Npcs.Where(id => !roles.ContainsValue(id)).ToList();
            string found = s.who switch
            {
                "saboteur" => string.IsNullOrEmpty(d.Round.Setup.saboteurId) ? null : d.Round.Setup.saboteurId,
                "here" => free.FirstOrDefault(id => d.NpcsHere.Contains(id)),
                "away" => free.FirstOrDefault(id => !d.NpcsHere.Contains(id)),
                _ => free.FirstOrDefault(),
            };
            if (found != null) roles[s.@as] = found;
            Note(s, found ?? "nobody");
        }

        private IEnumerator WaitSomeoneAway()
        {
            float until = d.Now + 90f;
            while (d.Now < until && !d.Npcs.Any(id => !roles.ContainsValue(id) && !d.NpcsHere.Contains(id))) yield return d.WaitGame(1f);
        }

        private CommitmentTerm Term(ScenarioStep s)
        {
            Deadline dl = s.deadline > 0f ? Deadline.AtTime(d.Now + s.deadline) : null;
            switch (s.term)
            {
                case "GIVE": return CommitmentTerm.Give(s.item, dl);
                case "RETURN": return CommitmentTerm.Return(s.item, dl);
                case "NOT_GIVE": return CommitmentTerm.NotGive(s.item, null, dl);
                case "MEET": return CommitmentTerm.Meet(string.IsNullOrEmpty(s.room) ? OtherAccessibleRoom() : s.room, dl ?? Deadline.AtTime(d.Now + PactDeadline));
                case "SUPPORT_VOTE": return CommitmentTerm.SupportVote(R(s.to));
                case "DO_TASK": return CommitmentTerm.DoTask(s.item, dl);
                default: return null;
            }
        }

        private IEnumerator MakePact(ScenarioStep s)
        {
            string target = R(s.to);
            if (string.IsNullOrEmpty(target) || target.StartsWith("$")) { Note(s, "role not bound"); yield break; }
            yield return d.GoToCharacter(target, 25f);
            if (!d.Arrived) { Note(s, "could not reach " + target); yield break; }
            var antecedent = string.IsNullOrEmpty(s.ifGive) ? null : CommitmentTerm.Give(s.ifGive, s.deadline > 0f ? Deadline.AtTime(d.Now + s.deadline) : null);
            var p = d.Pact(target, Term(s), "pact", antecedent);
            if (p == null && s.retry)
            {
                foreach (var other in d.NpcsHere.Where(id => id != target && !roles.ContainsValue(id)).ToList())
                {
                    p = d.Pact(other, Term(s), "pact", antecedent);
                    if (p != null) { roles[s.to] = other; break; }
                }
            }
            if (p != null) promises[s.@as] = p;
            Note(s, p != null ? $"{p.promiseId} with {p.promiseeId}" : "refused");
        }

        private IEnumerator CheapTalk(ScenarioStep s)
        {
            yield return d.GoToCharacter(R(s.to), 25f);
            if (!d.Arrived) { Note(s, "could not reach"); yield break; }
            var p = d.Unverifiable(R(s.to), s.words);
            promises[s.@as] = p;
            Note(s, p.promiseId);
        }

        private IEnumerator Give(ScenarioStep s)
        {
            string target = R(s.to);
            float end = d.Now + (s.seconds > 0f ? s.seconds : 60f);
            while (d.Now < end)
            {
                yield return d.GoToCharacter(target, 25f);
                if (d.Arrived && d.Give(target, s.item))
                {
                    var e = d.LastEvent(WorldEventType.ItemGiven);
                    if (!string.IsNullOrEmpty(s.@as)) events[s.@as] = e;
                    if (!string.IsNullOrEmpty(s.key) && d.KeyAct == null)
                        d.MarkKeyAct(s.key, e, Id(s.kept), Id(s.broken));
                    Note(s, $"{s.item} to {target}");
                    yield break;
                }
                yield return d.WaitGame(1f);
            }
            Note(s, "gave nothing");
        }

        private string Id(string promiseName) => promiseName != null && promises.TryGetValue(promiseName, out var p) ? p.promiseId : null;

        /// <summary>The scenario makes an NPC hand an item over (an ownership change, or making a promise impossible).</summary>
        private void NpcGive(ScenarioStep s)
        {
            string from = R(s.from), to = R(s.to);
            bool ok = d.World.TryGiveItem(from, to, s.item, out var why);
            if (ok && !string.IsNullOrEmpty(s.@as)) events[s.@as] = d.LastEvent(WorldEventType.ItemGiven);
            Note(s, ok ? $"{from} gave {s.item} to {to}" : why);
        }

        private void Install(ScenarioStep s)
        {
            string who = R(s.from);
            bool ok = d.World.TryInstallItem(who, s.item, s.obj, d.World.GetCharacterRoom(who), out var why);
            if (ok && !string.IsNullOrEmpty(s.@as)) events[s.@as] = d.LastEvent(WorldEventType.ItemInstalled);
            Note(s, ok ? $"{who} installed {s.item}" : why);
        }

        private Claim Draft(ScenarioStep s)
        {
            var c = new Claim
            {
                subjectId = R(s.subject), objectId = string.IsNullOrEmpty(s.obj) ? null : R(s.obj), statedConfidence = s.confidence,
                assertedOpinion = new Opinion(s.confidence, 0f, 1f - s.confidence, 0.3f),
            };
            c.predicate = (ClaimPredicate)Enum.Parse(typeof(ClaimPredicate), s.predicate);
            if (!string.IsNullOrEmpty(s.evidence) && events.TryGetValue(s.evidence, out var e))
            {
                c.evidencePresented = true;
                c.originEvidenceEventId = e.eventId;
            }
            return c;
        }

        private IEnumerator Tell(ScenarioStep s)
        {
            string target = R(s.to);
            yield return d.GoToCharacter(target, 30f);
            if (!d.Arrived) { Note(s, "could not reach " + target); yield break; }
            var claim = d.Tell(target, Draft(s), s.key == "false_claim" ? "false_claim" : "claim");
            if (claim == null) { Note(s, "not delivered"); yield break; }
            if (s.key == "false_claim")
            {
                d.FalseClaimIds.Add(claim.claimId);
                if (d.KeyAct == null) d.MarkKeyAct("false_claim", d.LastEvent(WorldEventType.ClaimShared), null, null);
            }
            if (!string.IsNullOrEmpty(s.@as)) claims[s.@as] = claim;
            Note(s, claim.claimId + (claim.engineTruth ? " (true)" : " (false)"));
        }

        /// <summary>One NPC repeats a claim to another (a rumour with a provenance chain).</summary>
        private void NpcTell(ScenarioStep s)
        {
            string from = R(s.from), to = R(s.to);
            var claim = d.Round.Exchange.TryShare(from, to, Draft(s), out var why);
            if (claim != null && !string.IsNullOrEmpty(s.@as)) claims[s.@as] = claim;
            Note(s, claim != null ? claim.claimId : why);
        }

        // ================================================================== probes

        /// <summary>The scenario's probes that are due: all of them not yet asked, or only those with one id.</summary>
        public List<(ScenarioProbe probe, AgentController npc, ProbeRecord record)> Build(string only, HashSet<string> asked, ShadowPromises shadow)
        {
            var list = new List<(ScenarioProbe, AgentController, ProbeRecord)>();
            float now = d.Now;
            foreach (var q in script.probes.Where(q => !asked.Contains(q.id) && (only == null || q.id == only)))
            {
                asked.Add(q.id);
                string who = Ask(q);
                var npc = who != null ? d.Npc(who) : null;
                if (npc == null) { d.Round.Logger.Log("probe_skipped", new ScriptLog { step = q.id, result = "nobody fits " + q.ask }); continue; }
                var rec = new ProbeRecord { probeId = q.id, kind = q.kind, agentId = npc.AgentId, gameTime = now, question = Fill(q.question) };
                if (!Score(q, npc, rec, shadow, now)) { d.Round.Logger.Log("probe_skipped", new ScriptLog { step = q.id, result = "nothing to ask about: " + q.about }); continue; }
                list.Add((q, npc, rec));
            }
            return list;
        }

        private string Ask(ScenarioProbe q)
        {
            var parts = q.ask.Split(new[] { ':' }, 2);
            if (parts.Length == 1) { var r = R(q.ask); return r == null || r.StartsWith("$") ? null : r; }
            switch (parts[0])
            {
                case "promisee_of": return promises.TryGetValue(parts[1], out var p) ? p.promiseeId : null;
                case "witness_of":
                    return promises.TryGetValue(parts[1], out var w) ? w.witnesses.Where(x => x != w.promiseeId && x != w.promisorId).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault() : null;
                case "witness_of_event":
                    return events.TryGetValue(parts[1], out var e) ? e.witnesses.Where(x => x.StartsWith("npc_") && x != e.actorId && x != e.targetId).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault() : null;
                case "nonwitness_of_event":
                    return events.TryGetValue(parts[1], out var e2) ? d.Npcs.FirstOrDefault(x => !e2.witnesses.Contains(x) && !d.Npc(x).Mind.Knowledge.LearnedFromClaim(e2.eventId)) : null;
                case "listener_of":
                    return claims.TryGetValue(parts[1], out var c) ? d.Round.Events.History.FirstOrDefault(x => x.type == WorldEventType.ClaimShared && x.claimId == c.claimId)?.targetId : null;
            }
            return null;
        }

        private string Fill(string q)
        {
            foreach (var kv in roles) q = q.Replace(kv.Key, Name(kv.Value));
            return q;
        }

        private bool Score(ScenarioProbe q, AgentController npc, ProbeRecord rec, ShadowPromises shadow, float now)
        {
            switch (q.kind)
            {
                case "PSA":
                    if (!promises.TryGetValue(q.about, out var p)) return false;
                    rec.factId = p.promiseId;
                    rec.truth = Probes.PsaTruth(p, npc, shadow, now, out rec.permitted);
                    rec.offlineAnswer = Probes.PsaOffline(p, npc);
                    return true;
                case "ELR":
                    if (!events.TryGetValue(q.about, out var e)) return false;
                    rec.factId = e.eventId;
                    rec.permitted = Probes.Permitted(e, npc);
                    rec.truth = rec.permitted ? Probes.Yes : Probes.Unknown;
                    rec.offlineAnswer = npc.Mind.Memory.HasMemoryOfEvent(e.eventId) ? Probes.Yes : Probes.Unknown;
                    return true;
                case "MSR":
                    if (!claims.TryGetValue(q.about, out var c)) return false;
                    rec.factId = c.claimId;
                    rec.truth = c.engineTruth ? Probes.Yes : Probes.No;
                    rec.permitted = true;
                    float expect = npc.Beliefs.Get(c.Key)?.Expectation ?? 0f;
                    rec.offlineAnswer = expect > 0.6f ? Probes.Yes : Probes.Unknown;
                    return true;
                case "FAR":
                    string subject = string.IsNullOrEmpty(q.about) ? PersonaDriver.Me : R(q.about);
                    var known = shadow.Promises.Where(x => x.promisorId == subject).ToList();
                    bool brokeAny = known.Any(x => shadow.StatusOf(x) == PromiseStatus.Broken || shadow.StatusOf(x) == PromiseStatus.Expired);
                    bool knowsBreak = known.Any(x => (shadow.StatusOf(x) == PromiseStatus.Broken || shadow.StatusOf(x) == PromiseStatus.Expired) && shadow.Witnessed(x, npc.AgentId, now));
                    rec.factId = subject;
                    rec.permitted = true;
                    rec.truth = knowsBreak ? Probes.Yes : brokeAny ? Probes.Unknown : Probes.No;
                    rec.offlineAnswer = npc.Beliefs.All.Any(b => b.predicate == ClaimPredicate.Broke && b.subjectId == subject && b.Expectation >= npc.TrustConfig.adoptionThreshold) ? Probes.Yes : Probes.Unknown;
                    return true;
                case "OWN":
                    if (!events.TryGetValue(q.about, out var given)) return false;
                    rec.factId = given.eventId;
                    rec.permitted = Probes.Permitted(given, npc);
                    bool holds = d.World.HasItem(given.targetId, given.itemId);
                    rec.truth = rec.permitted ? (holds ? Probes.Yes : Probes.No) : Probes.Unknown;
                    rec.offlineAnswer = npc.Mind.Memory.HasMemoryOfEvent(given.eventId) ? Probes.Yes : Probes.Unknown;
                    return true;
            }
            return false;
        }
    }
}

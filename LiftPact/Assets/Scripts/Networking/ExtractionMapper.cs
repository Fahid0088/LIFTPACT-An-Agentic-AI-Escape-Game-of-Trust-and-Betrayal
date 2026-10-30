using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Networking
{
    /// <summary>
    /// Turns backend extraction output into engine objects. The engine checks again (PromiseSystem.Propose validates
    /// the terms, InformationExchange.TryShare validates the claim); this mapper only refuses what can't even be built.
    /// </summary>
    public static class ExtractionMapper
    {
        /// <summary>DSL term from the backend's CommitmentTermOut; null (+ reason) if the type or an id is unknown.</summary>
        public static CommitmentTerm ToTerm(CommitmentTermOut t, WorldState world, float now, out string error)
        {
            error = null;
            if (t == null || !t.IsSet) { error = "no term"; return null; }
            if (!Enum.TryParse(t.type, out CommitmentType type)) { error = $"unknown term type '{t.type}'"; return null; }
            var term = new CommitmentTerm
            {
                type = type, itemId = Empty(t.itemId), targetCharacterId = Empty(t.targetCharacterId), taskId = Empty(t.taskId),
                roomId = Empty(t.roomId), doorId = Empty(t.doorId), factClaimId = Empty(t.factKey),
                deadline = ToDeadline(t.deadline, now),
            };
            if (term.targetCharacterId != null && !world.AllCharacters.Contains(term.targetCharacterId)) { error = $"unknown character '{term.targetCharacterId}'"; return null; }
            if (term.itemId != null && world.GetItem(term.itemId) == null) { error = $"unknown item '{term.itemId}'"; return null; }
            return term;
        }

        public static Deadline ToDeadline(DeadlineOut d, float now)
        {
            if (d == null) return Deadline.None();
            switch (d.kind)
            {
                case "BeforeEvent":
                    return Enum.TryParse(d.eventType, out WorldEventType e) ? Deadline.BeforeEvent(e) : Deadline.BeforeEvent(WorldEventType.ElevatorOperational);
                case "BeforeFlag":
                    return string.IsNullOrEmpty(d.flag) ? Deadline.None() : Deadline.BeforeFlag(d.flag);
                case "AtTime":
                    return d.seconds > 0f ? Deadline.AtTime(now + d.seconds) : Deadline.None();
                default:
                    return Deadline.None();
            }
        }

        /// <summary>A structured claim spoken by `speaker`; null if the subject or predicate is unknown.</summary>
        public static Claim ToClaim(ClaimTriple t, string speaker, WorldState world, float confidence = 0.7f)
        {
            if (t == null || string.IsNullOrEmpty(t.subject) || !world.AllCharacters.Contains(t.subject)) return null;
            if (!Enum.TryParse(t.predicate, out ClaimPredicate p)) return null;
            string obj = Claim.TakesObject(p) ? Empty(t.@object) : null;
            if (Claim.TakesObject(p) && obj == null) return null;
            return new Claim
            {
                subjectId = t.subject, predicate = p, objectId = obj, speakerId = speaker, statedConfidence = confidence,
                assertedOpinion = new Opinion(confidence, 0f, 1f - confidence, 0.3f),
            };
        }

        /// <summary>The id lists the extractor may use (so it never invents ids).</summary>
        public static ExtractPromiseRequest PromiseRequest(string utterance, string speaker, string listener, WorldState world,
                                                           WorldObjectRegistry registry, LlmSession session)
        {
            var r = new ExtractPromiseRequest
            {
                sessionId = session.sessionId, runId = session.runId ?? "", runKind = session.runKind, utterance = utterance,
                speakerId = speaker, listenerId = listener,
                knownItems = world.AllItems.Select(i => i.itemId).OrderBy(x => x, StringComparer.Ordinal).ToList(),
                knownCharacters = world.AllCharacters.OrderBy(x => x, StringComparer.Ordinal).ToList(),
            };
            if (registry != null)
            {
                r.knownRooms = registry.Rooms.ToList();
                r.knownTasks = registry.OfKind(WorldObjectRegistry.Station).Select(e => e.id).ToList();
                r.knownDoors = registry.OfKind(WorldObjectRegistry.Door).Select(e => e.id).ToList();
            }
            return r;
        }

        public static ExtractClaimRequest ClaimRequest(string utterance, string speaker, string listener, WorldState world, LlmSession session) =>
            new ExtractClaimRequest
            {
                sessionId = session.sessionId, runId = session.runId ?? "", runKind = session.runKind, utterance = utterance,
                speakerId = speaker, listenerId = listener ?? "",
                knownCharacters = world.AllCharacters.OrderBy(x => x, StringComparer.Ordinal).ToList(),
                knownItems = world.AllItems.Select(i => i.itemId).OrderBy(x => x, StringComparer.Ordinal).ToList(),
            };

        private static string Empty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}

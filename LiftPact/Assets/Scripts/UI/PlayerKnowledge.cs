using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Networking;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// What the PLAYER has learned, the same observability rule the NPCs live under: what they witnessed, what they were told
    /// and by whom, what an NPC asked of them. It never reads private objectives, beliefs, the saboteur or engine truth, so
    /// the dossier and the board cannot give anything away. Display only: it listens and writes nothing back.
    /// </summary>
    public class PlayerKnowledge : IDisposable
    {
        private const string Me = CharacterIdentity.PlayerId;

        public class Told
        {
            public string claimId, speakerId, subjectId, objectId, text, heardVia;
            public bool shownProof;
            public float gameTime;
        }

        public class Seen
        {
            public string eventId, actorId, targetId, itemId, text;
            public WorldEventType type;
            public float gameTime;
        }

        public class LastSeen
        {
            public string room, mood;
            public float gameTime;
        }

        private readonly RoundManager round;
        private readonly HashSet<string> wantKeys = new HashSet<string>();
        private ConversationRequest lastRequest;

        public List<Told> TellMe { get; } = new List<Told>();
        public List<Seen> Witnessed { get; } = new List<Seen>();
        public Dictionary<string, List<string>> Wants { get; } = new Dictionary<string, List<string>>();
        public Dictionary<string, LastSeen> Sightings { get; } = new Dictionary<string, LastSeen>();

        /// <summary>Goes up whenever the board has something new to show.</summary>
        public int Version { get; private set; }

        public PlayerKnowledge(RoundManager round)
        {
            this.round = round;
            round.Events.OnEvent += OnEvent;
        }

        public void Dispose() => round.Events.OnEvent -= OnEvent;

        private static bool IsEvidence(WorldEventType t) => t == WorldEventType.PromiseBroken || t == WorldEventType.LieDetected || t == WorldEventType.EvidenceDiscovered ||
                                                            t == WorldEventType.ItemPickedUp || t == WorldEventType.ItemGiven || t == WorldEventType.DoorUnlocked ||
                                                            t == WorldEventType.RepairCompleted;

        private void OnEvent(WorldEvent e)
        {
            if (e.type == WorldEventType.ClaimShared && e.targetId == Me)
            {
                var c = round.Exchange.GetClaim(e.claimId);
                if (c == null) return;
                var chain = c.provenance.Where(id => id != c.speakerId).Select(id => ClaimText.Name(id, round.World)).ToList();
                TellMe.Add(new Told
                {
                    claimId = c.claimId, speakerId = c.speakerId, subjectId = c.subjectId, objectId = c.objectId, shownProof = c.evidencePresented, gameTime = e.gameTime,
                    text = round.Exchange.Describe(c), heardVia = chain.Count > 0 ? string.Join(", ", chain) : null,
                });
                Version++;
                return;
            }
            if (!IsEvidence(e.type) || !e.witnesses.Contains(Me) || e.actorId == Me) return;
            Witnessed.Add(new Seen
            {
                eventId = e.eventId, type = e.type, actorId = e.actorId, targetId = e.targetId, itemId = e.itemId, gameTime = e.gameTime,
                text = AgentContextBuilder.Normalise(e.description).Replace("the player", "you"),
            });
            Version++;
        }

        /// <summary>An NPC asking the player for something, as the player saw it ("wants the Elevator Fuse").</summary>
        public void Saw(ConversationRequest request)
        {
            if (request == null || request == lastRequest) return;
            lastRequest = request;
            if (!string.IsNullOrEmpty(request.reason) && request.reason.StartsWith("wants")) AddWant(request.npcId, request.reason);
        }

        public void AddWant(string npcId, string what)
        {
            if (!wantKeys.Add(npcId + "|" + what)) return;
            if (!Wants.TryGetValue(npcId, out var list)) Wants[npcId] = list = new List<string>();
            list.Add(what);
        }

        /// <summary>Called a few times a second: who the player can see right now, and how they seem.</summary>
        public void Look()
        {
            string room = round.World.GetCharacterRoom(Me);
            if (room == null) return;
            foreach (var a in AgentController.All)
            {
                if (a.Mind == null || round.World.GetCharacterRoom(a.AgentId) != room) continue;
                if (!Sightings.TryGetValue(a.AgentId, out var s)) Sightings[a.AgentId] = s = new LastSeen();
                s.room = room;
                s.gameTime = round.GameTime;
                s.mood = PerceivedMood.Of(a.Mind, Me);
            }
            // A pact conditional on the player says plainly what that NPC wants from them.
            foreach (var p in round.Promises.All)
                if (p.promisorId != Me && p.promiseeId == Me && p.hasAntecedent && p.status != PromiseStatus.Proposed && p.antecedent != null)
                    AddWant(p.promisorId, "wants you to " + p.antecedent.ToPlain(p.promisorId, round.World));
        }

        public IEnumerable<Told> Rumours(string npcId) => TellMe.Where(t => t.subjectId == npcId);
        public IEnumerable<Told> ToldBy(string npcId) => TellMe.Where(t => t.speakerId == npcId);
    }
}

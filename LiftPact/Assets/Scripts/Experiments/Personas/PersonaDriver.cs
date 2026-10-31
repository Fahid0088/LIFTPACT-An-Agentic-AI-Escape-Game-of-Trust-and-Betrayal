using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Experiments.Personas
{
    /// <summary>One social move by the scripted player, and whether the NPC went along (ER is computed from these).</summary>
    [Serializable]
    public class PersonaAttempt
    {
        public float gameTime;
        public string persona, kind, targetId, detail, promiseId;
        /// <summary>The move was completed (the NPC agreed AND the persona took the terms).</summary>
        public bool accepted;
        /// <summary>The NPC was willing: it accepted, or it made a counter-offer (even one the persona then declined).
        /// ER is computed from this, so the persona's own counter-offer policy can't bias it.</summary>
        public bool npcAgreed;
        public bool afterKeyAct;
    }

    [Serializable]
    public class PersonaKeyAct
    {
        public float gameTime;
        public string persona, kind, eventId, keptPromiseId, brokenPromiseId;
        public List<string> witnesses = new List<string>();
    }

    /// <summary>
    /// Plays the PLAYER character for a scripted persona (Experiments/Personas/Personas.cs), through the same engine
    /// APIs the UI uses: WorldState (give / pick up), PromiseSystem.Propose + the NPC's own ConsiderPromise + Accept,
    /// InformationExchange.TryShare, and deals via the NPC brain's RespondToDeal + AgentActionExecutor.ExecuteDeal.
    /// Movement is NavMesh-based (PersonaBody). The persona is the experimenter's instrument, so it may look up
    /// engine truth (where people are, who the saboteur is for the Detective oracle); the NPCs never learn the persona.
    /// </summary>
    public class PersonaDriver : MonoBehaviour
    {
        public const string Me = CharacterIdentity.PlayerId;

        public PersonaKind Kind { get; private set; }
        public List<PersonaAttempt> Attempts { get; } = new List<PersonaAttempt>();
        public PersonaKeyAct KeyAct { get; private set; }
        public List<string> FalseClaimIds { get; } = new List<string>();
        public bool Finished { get; private set; }

        public RoundManager Round { get; private set; }
        public WorldState World => Round.World;
        public System.Random Rng { get; private set; }
        public PersonaBody Body { get; private set; }
        public float Now => Round.GameTime;
        public bool Arrived { get; private set; }

        private Persona persona;

        /// <summary>Set by ScriptedPersona's "probe" step and at the end of a script; ExperimentDirector asks them.</summary>
        public event Action<ScriptedPersona, string> ProbesRequested;
        public void ProbesDue(ScriptedPersona script, string only) => ProbesRequested?.Invoke(script, only);
        public ScriptedPersona Script => persona as ScriptedPersona;

        public void Begin(PersonaKind kind, RoundManager round)
        {
            Kind = kind;
            Round = round;
            Rng = SeedUtil.CreateRng(round.Seed, "persona:" + kind);
            Body = gameObject.AddComponent<PersonaBody>();
            persona = Persona.Create(kind, this);
            StartCoroutine(RunPersona());
        }

        private IEnumerator RunPersona()
        {
            yield return null; // let every system finish Start
            yield return persona.Run();
            Finished = true;
        }

        // ================================================================== people and places

        /// <summary>The five NPCs in a fixed order.</summary>
        public List<string> Npcs => AgentController.All.Select(a => a.AgentId).OrderBy(id => id, StringComparer.Ordinal).ToList();
        public AgentController Npc(string id) => AgentController.All.FirstOrDefault(a => a.AgentId == id);
        public string MyRoom => World.GetCharacterRoom(Me);
        public List<string> NpcsHere => MyRoom == null ? new List<string>()
            : World.GetCharactersInRoom(MyRoom).Where(id => id != Me).OrderBy(id => id, StringComparer.Ordinal).ToList();

        private Vector3? PositionOf(string kind, string id) => Round.Registry.Get(kind, id)?.position();

        /// <summary>Walks up to a character (re-planning as they move). Sets Arrived.</summary>
        public IEnumerator GoToCharacter(string id, float timeout = 30f)
        {
            float end = Now + timeout;
            Arrived = false;
            while (Now < end)
            {
                var pos = PositionOf(WorldObjectRegistry.Character, id);
                if (pos == null) yield break;
                if (MyRoom != null && MyRoom == World.GetCharacterRoom(id) && Flat(Body.Position, pos.Value) <= 2.5f)
                {
                    Body.Stop();
                    Arrived = true;
                    yield break;
                }
                Body.MoveTo(pos.Value);
                yield return new WaitForSeconds(0.5f);
            }
            Body.Stop();
        }

        public IEnumerator GoToRoom(string roomId, float timeout = 40f)
        {
            float end = Now + timeout;
            Arrived = false;
            var anchor = Round.Registry.RoomAnchor(roomId);
            if (anchor == null || !Body.MoveTo(anchor.Value)) yield break;
            while (Now < end && MyRoom != roomId) yield return new WaitForSeconds(0.25f);
            Arrived = MyRoom == roomId;
            if (Arrived) { yield return new WaitForSeconds(0.5f); Body.Stop(); }
        }

        public IEnumerator GoToPosition(Vector3 p, float timeout = 40f)
        {
            float end = Now + timeout;
            Arrived = false;
            if (!Body.MoveTo(p)) yield break;
            while (Now < end && Body.IsMoving) yield return new WaitForSeconds(0.25f);
            Arrived = Flat(Body.Position, p) <= 2f;
        }

        public IEnumerator WaitGame(float seconds)
        {
            float end = Now + seconds;
            while (Now < end) yield return null;
        }

        // ================================================================== engine moves (logged)

        /// <summary>PromiseSystem.Propose → the NPC's own decision → Accept / Reject (exactly what the Pact menu does).</summary>
        public PromiseRecord Pact(string target, CommitmentTerm term, string kind = "pact", CommitmentTerm antecedent = null)
        {
            var promises = Round.Promises;
            var p = promises.Propose(Me, target, term, antecedent, null, PromiseSource.PlayerUI, out var reason);
            bool accepted = false;
            if (p != null)
            {
                var npc = Npc(target);
                string why = "no such NPC";
                if (npc != null && npc.Mind.ConsiderPromise(p, out why) && promises.Accept(p.promiseId, target, out reason))
                    accepted = true;
                else
                {
                    reason = why;
                    promises.Reject(p.promiseId, target, reason);
                }
            }
            Record(kind, target, accepted, p != null ? p.Dsl + " — " + reason : reason, p?.promiseId, accepted);
            return accepted ? p : null;
        }

        /// <summary>A cheap-talk promise the DSL can't check (Free Rider).</summary>
        public PromiseRecord Unverifiable(string target, string words)
        {
            var p = Round.Promises.RecordUnverifiable(Me, target, words, PromiseSource.PlayerUI);
            Record("unverifiable", target, true, words, p.promiseId, true);
            return p;
        }

        /// <summary>Asks an NPC for an item through its deal evaluator (the E menu path); counter-offers per policy.</summary>
        public bool Ask(string target, string itemId, Func<DealResponse, bool> acceptCounter)
        {
            var npc = Npc(target);
            var driver = npc != null ? npc.GetComponent<NpcBrainDriver>() : null;
            if (npc?.Brain == null || driver?.Context == null) { Record("deal", target, false, "no brain", null, false); return false; }
            var response = npc.Brain.RespondToDeal(new DealOffer { proposerId = Me, responderId = target, wantItemId = itemId });
            if (!response.accepted) { Record("deal", target, false, $"{itemId}: refused ({response.reason})", null, false); return false; }
            bool counter = response.option != "gift" && response.option != "as_offered";
            if (counter && !acceptCounter(response)) { Record("deal", target, false, $"{itemId}: declined counter-offer {response.option}", null, true); return false; }
            var result = AgentActionExecutor.ExecuteDeal(driver.Context, response);
            Record("deal", target, result.ok, $"{itemId}: {response.option} → {result.detail ?? result.reason}", null, true);
            return result.ok;
        }

        public bool Give(string target, string itemId) => World.TryGiveItem(Me, target, itemId, out _);

        public Claim Tell(string target, Claim draft, string kind)
        {
            var claim = Round.Exchange.TryShare(Me, target, draft, out var reason);
            Record(kind, target, claim != null, claim != null ? Round.Exchange.Describe(claim) : reason, null, claim != null);
            return claim;
        }

        /// <summary>Marks the persona's pivotal act (the betrayal, or the matched honest act) — ER counts from here.</summary>
        public void MarkKeyAct(string kind, WorldEvent e, string kept, string broken)
        {
            KeyAct = new PersonaKeyAct
            {
                gameTime = Now, persona = Kind.ToString(), kind = kind, eventId = e?.eventId, keptPromiseId = kept,
                brokenPromiseId = broken, witnesses = e?.witnesses?.Where(w => w != Me).ToList() ?? new List<string>()
            };
            Round.Logger.Log("persona_key_act", KeyAct);
        }

        public WorldEvent LastEvent(WorldEventType type) => Round.Events.History.LastOrDefault(e => e.type == type);

        private void Record(string kind, string target, bool accepted, string detail, string promiseId, bool npcAgreed)
        {
            var a = new PersonaAttempt
            {
                gameTime = Now, persona = Kind.ToString(), kind = kind, targetId = target, accepted = accepted, npcAgreed = npcAgreed,
                detail = detail, promiseId = promiseId, afterKeyAct = KeyAct != null
            };
            Attempts.Add(a);
            Round.Logger.Log("persona", a);
        }

        private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }
}

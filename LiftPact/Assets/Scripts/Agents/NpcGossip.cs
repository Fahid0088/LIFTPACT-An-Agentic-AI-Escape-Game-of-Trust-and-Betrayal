using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Agents
{
    /// <summary>
    /// Deterministic gossip (no LLM): when another NPC I trust (E ≥ gossipMinTrust) is in my room, I tell them my
    /// most talk-worthy belief about a third party that they haven't heard from me (30 s cooldown per listener).
    /// "Mutual trust" is evaluated from each speaker's OWN point of view — an agent can't read another agent's mind.
    /// Sharing goes through the engine's validated ShareInformation action (InformationExchange).
    /// Deceptive sharing (lies) arrives with the Phase 5 decision layer.
    /// </summary>
    [RequireComponent(typeof(AgentController))]
    public class NpcGossip : MonoBehaviour
    {
        public bool Paused { get; set; }

        private AgentController agent;
        private readonly Dictionary<string, float> lastSharedWith = new Dictionary<string, float>();
        private float nextCheck;

        private void Awake() => agent = GetComponent<AgentController>();

        private void Update()
        {
            if (Paused || agent.Beliefs == null || Time.time < nextCheck) return;
            var cfg = agent.TrustConfig;
            nextCheck = Time.time + cfg.gossipCheckInterval;
            TryGossipOnce();
        }

        /// <summary>Shares at most one belief. Returns the claim id, or null if nothing was shared.</summary>
        public string TryGossipOnce()
        {
            var round = RoundManager.Instance;
            var world = round.World;
            var cfg = agent.TrustConfig;
            string me = agent.AgentId;
            string room = world.GetCharacterRoom(me);
            if (room == null) return null;

            foreach (var other in world.GetCharactersInRoom(room).OrderBy(id => id, StringComparer.Ordinal))
            {
                if (other == me || other == CharacterIdentity.PlayerId) continue; // talking to the player is Phase 7 dialogue
                if (agent.Relationships.Trust(other).Expectation < cfg.gossipMinTrust) continue;
                if (lastSharedWith.TryGetValue(other, out var t) && round.GameTime - t < cfg.gossipPairCooldown) continue;

                var belief = agent.Beliefs.NextToShare(other);
                if (belief == null) continue;

                var draft = agent.Beliefs.MakeClaim(belief);
                string claimId;
                if (agent.Brain != null)
                {
                    var request = new Actions.AgentActionRequest
                    {
                        agentId = me, tool = Actions.AgentTool.ShareInformation, targetId = other, claim = draft, intent = "inform: gossip"
                    };
                    // Background policy: only speak when the tool is legal right now (don't feed the loop detector).
                    if (!agent.Brain.Executor.Validator.Validate(request, out _, out _)) continue;
                    var result = agent.Brain.Executor.Execute(request);
                    claimId = result.ok ? result.detail : null;
                }
                else claimId = round.Exchange.TryShare(me, other, draft, out _)?.claimId;
                if (claimId == null) continue;
                belief.sharedWith.Add(other);
                lastSharedWith[other] = round.GameTime;
                return claimId;
            }
            return null;
        }
    }
}

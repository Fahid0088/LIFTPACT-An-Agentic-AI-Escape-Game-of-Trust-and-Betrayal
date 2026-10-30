using System;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Agents.Actions
{
    /// <summary>Engine services the tool layer needs. One instance per round, shared by every agent.</summary>
    public class ToolContext
    {
        public WorldState world;
        public WorldEventBus bus;
        public WorldObjectRegistry registry;
        public InformationExchange exchange;
        public PromiseSystem promises;
        public GameTheoryConfig config;
        public GameLogger logger;                     // may be null (tests)
        public Func<float> clock;
        /// <summary>Another NPC's decision maker, or null for the player / unknown ids.</summary>
        public Func<string, IAgentResponder> responders;
        /// <summary>Raised when an agent says something (speech bubble + subtitles for nearby players).</summary>
        public Action<string, string> onSpeak;
        /// <summary>NPC initiative (Phase 7): an agent wants to talk to the player (wants an item, a vote, or to warn them).</summary>
        public Action<ConversationRequest> onRequestConversation;
        /// <summary>The Vote tool only REQUESTS a vote (agent, target, Support/Reject): the engine computes the real one (Phase 8).</summary>
        public Action<string, string, string> onVoteRequest;
    }

    /// <summary>An NPC opens a conversation with the player. The player may accept or ignore it.</summary>
    public class ConversationRequest
    {
        public string npcId;
        public string opener;      // what the NPC says first
        public string reason;      // "wants the Elevator Fuse", "wants your vote", "warns you"
        public DealOffer offer;    // a pending ask / sale the dialogue shows as a card, or null
    }
}

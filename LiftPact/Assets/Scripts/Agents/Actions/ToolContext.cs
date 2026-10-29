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
    }
}

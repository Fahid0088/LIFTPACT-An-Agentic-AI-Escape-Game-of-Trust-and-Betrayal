using System.Linq;
using UnityEngine;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Memory;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Agents
{
    /// <summary>
    /// Runs the offline AgentBrain for one NPC: builds its tool context, ticks it every tickInterval, keeps its
    /// view of the room up to date, and turns meaningful happenings into decision triggers (important memory,
    /// promise verdict, player approaching). Decisions only happen on triggers — not every frame.
    /// </summary>
    [RequireComponent(typeof(AgentController), typeof(NpcBody))]
    public class NpcBrainDriver : MonoBehaviour
    {
        [SerializeField] private GameTheoryConfig config;
        [SerializeField] private float approachDistance = 3f;

        public bool Paused { get; set; }
        public AgentBrain Brain { get; private set; }
        /// <summary>Engine services shared with UI that executes deals on this NPC's behalf.</summary>
        public ToolContext Context { get; private set; }

        private AgentController agent;
        private float nextTick;
        private bool playerNear;
        private Transform player;

        public void Configure(GameTheoryConfig gameTheory) => config = gameTheory;

        private void Start()
        {
            agent = GetComponent<AgentController>();
            var round = RoundManager.Instance;
            var cfg = config = Experiment.Configure(config != null ? config : GameTheoryConfig.CreateRuntimeDefault());
            var ctx = Context = new ToolContext
            {
                world = round.World, bus = round.Events, registry = round.Registry, exchange = round.Exchange,
                promises = round.Promises, config = cfg, logger = round.Logger, clock = () => round.GameTime,
                responders = id => AgentController.All.FirstOrDefault(a => a.AgentId == id)?.Brain,
                onSpeak = NpcSpeech.Raise,
            };
            Brain = new AgentBrain(agent.Mind, ctx, GetComponent<NpcBody>(), round.Seed);
            agent.Brain = Brain;
            agent.Memory.MemoryAdded += OnMemory;
            nextTick = Time.time + 1f + (SeedUtil.Derive(round.Seed, agent.AgentId) % 100) / 100f; // stagger NPCs

            foreach (var id in FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None))
                if (id.CharacterId == CharacterIdentity.PlayerId) player = id.transform;
        }

        private void OnDestroy()
        {
            if (agent != null && agent.Memory != null) agent.Memory.MemoryAdded -= OnMemory;
        }

        private void OnMemory(AgentMemory m, ConsolidationOp op)
        {
            if (op == ConsolidationOp.Noop || Brain == null) return;
            bool promise = !string.IsNullOrEmpty(m.relatedPromiseId) && m.eventType != WorldEventType.PromiseCreated;
            if (promise || m.importance >= config.memoryTriggerImportance)
                Brain.Notify($"{(promise ? "promise news" : "memory")}: {Short(m.description)}");
        }

        private void Update()
        {
            if (Paused || Brain == null || Time.time < nextTick) return;
            nextTick = Time.time + config.tickInterval;

            var world = RoundManager.Instance.World;
            string room = world.GetCharacterRoom(agent.AgentId);
            if (room != null)
                agent.Mind.ObserveRoom(room, world.AllItems.Where(i => i.holderId == null && i.installedIn == null && i.roomId == room),
                                       world.GetCharactersInRoom(room));

            if (player != null)
            {
                bool near = Vector3.Distance(player.position, transform.position) < approachDistance;
                if (near && !playerNear) Brain.Notify("player approached");
                playerNear = near;
            }
            Brain.Tick();
        }

        private static string Short(string s) => string.IsNullOrEmpty(s) ? "" : s.Length <= 60 ? s : s.Substring(0, 57) + "...";
    }
}

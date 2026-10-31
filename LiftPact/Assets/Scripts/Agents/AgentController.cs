using System;
using System.Collections.Generic;
using UnityEngine;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Agents
{
    /// <summary>
    /// The NPC's "brain" component: owns the AgentState (profile + seeded setup), the agent's private memory
    /// (perception → memory store → retrieval → knowledge boundary), its Subjective-Logic relationships
    /// (trust + suspicion) and its beliefs (direct evidence + discounted claims). Later phases add decisions and
    /// tools here. Personality comes from the AgentProfile asset, never from code in this class.
    /// </summary>
    [RequireComponent(typeof(CharacterIdentity))]
    public class AgentController : MonoBehaviour
    {
        [Serializable]
        private class MemoryLog
        {
            public string agentId, memoryId, op, eventId, source, tier;
            public float importance;
        }

        [Serializable]
        private class MemoryExport
        {
            public string agentId;
            public int seed;
            public float gameTime;
            public int adds, updates, noops;
            public List<AgentMemory> memories = new List<AgentMemory>();
            public RetrievalResult lastRetrieval;
            public List<Belief> beliefs = new List<Belief>();
            public List<TrustChange> trustHistory = new List<TrustChange>();
        }

        private static readonly List<AgentController> all = new List<AgentController>();
        public static IReadOnlyList<AgentController> All => all;

        [SerializeField] private AgentProfile profile;
        [SerializeField] private MemoryConfig memoryConfig;
        [SerializeField] private TrustConfig trustConfig;
        [Tooltip("When the player comes this close, the agent recalls what it knows about them (shown in the Inspector).")]
        [SerializeField] private float recallDistance = 3f;

        public AgentProfile Profile => profile;
        public AgentState State { get; private set; }
        public string AgentId => profile != null ? profile.agentId : name;

        /// <summary>The agent's mind (memory, beliefs, trust) as plain C#; the properties below are shortcuts.</summary>
        public AgentMind Mind { get; private set; }
        public AgentMemoryManager Memory => Mind?.Memory;
        public MemoryRetriever Retriever => Mind?.Retriever;
        public AgentKnowledge Knowledge => Mind?.Knowledge;
        public RelationshipModel Relationships => Mind?.Relationships;
        public BeliefSystem Beliefs => Mind?.Beliefs;
        public TrustConfig TrustConfig => Mind?.TrustConfig;
        /// <summary>The offline decision brain (set by NpcBrainDriver; null for NPCs without one).</summary>
        public LiftPact.Agents.Decision.AgentBrain Brain { get; set; }

        private RoundManager round;
        private Transform player;
        private bool playerNear;
        private float nextProximityCheck;

        public void Configure(AgentProfile agentProfile, MemoryConfig config = null, TrustConfig trust = null)
        {
            profile = agentProfile;
            memoryConfig = config;
            trustConfig = trust;
        }

        private void Awake()
        {
            if (profile == null)
            {
                Debug.LogError($"[LIFTPACT] {name} has no AgentProfile.", this);
                enabled = false;
                return;
            }
            round = RoundManager.Instance;
            State = new AgentState(profile, round.Setup?.ForAgent(profile.agentId));

            Mind = new AgentMind(State, round.World, round.Exchange,
                                 memoryConfig != null ? memoryConfig : MemoryConfig.CreateRuntimeDefault(),
                                 trustConfig != null ? trustConfig : LiftPact.Agents.Beliefs.TrustConfig.CreateRuntimeDefault(),
                                 () => round.GameTime, Experiment.Ablations);

            Memory.MemoryAdded += LogMemory;
            Relationships.Changed += c => round.Logger.Log("trust", c);
            Beliefs.Updated += u => round.Logger.Log("belief", u);
            round.Events.OnEvent += OnWorldEvent;
        }

        private void Start()
        {
            foreach (var id in FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None))
                if (id.CharacterId == CharacterIdentity.PlayerId) player = id.transform;
        }

        private void OnEnable() => all.Add(this);
        private void OnDisable() => all.Remove(this);

        private void OnDestroy()
        {
            // ReferenceEquals, not ==: during scene unload the RoundManager may be destroyed first, and Unity's
            // overloaded == would then report null and skip the round-end export. Its C# data is still valid.
            if (ReferenceEquals(round, null) || Memory == null) return;
            round.Events.OnEvent -= OnWorldEvent;
            ExportMemories(); // round end (scene unload / quit)
        }

        private void OnWorldEvent(WorldEvent e) => Mind.HandleEvent(e);

        private void Update()
        {
            if (player == null || Time.time < nextProximityCheck) return;
            nextProximityCheck = Time.time + 0.25f;

            bool near = Vector3.Distance(player.position, transform.position) < recallDistance;
            if (near && !playerNear) RecallAbout(CharacterIdentity.PlayerId, "player_approach");
            playerNear = near;
        }

        /// <summary>Retrieves what this agent remembers about a character (stored as the latest retrieval).</summary>
        public RetrievalResult RecallAbout(string characterId, string purpose)
        {
            var query = new MemoryQuery { purpose = purpose };
            query.tags.Add(MemoryTags.Char(characterId));
            string room = round.World.GetCharacterRoom(AgentId);
            if (room != null) query.tags.Add(MemoryTags.Room(room));
            return Retriever.Retrieve(query);
        }

        private void LogMemory(AgentMemory m, ConsolidationOp op)
        {
            round.Logger.Log("memory", new MemoryLog
            {
                agentId = AgentId, memoryId = m.memoryId, op = op.ToString(), eventId = m.relatedEventId,
                source = m.SourceLabel, tier = m.tier.ToString(), importance = m.importance
            });
        }

        /// <summary>Writes logs/round_&lt;seed&gt;_memories_&lt;agent&gt;.json (F9 in the Inspector, and at round end).</summary>
        public void ExportMemories()
        {
            if (round.Logger.SkipOnDisk != null) return;   // lean logs
            var export = new MemoryExport
            {
                agentId = AgentId, seed = round.Seed, gameTime = round.GameTime,
                adds = Memory.CountAdds, updates = Memory.CountUpdates, noops = Memory.CountNoops,
                lastRetrieval = Retriever.LastResult
            };
            export.memories.AddRange(Memory.All);
            export.beliefs.AddRange(Beliefs.All);
            export.trustHistory.AddRange(Relationships.History);
            round.Logger.WriteJsonFile($"{round.FilePrefix}_memories_{AgentId}.json", export);
        }
    }
}

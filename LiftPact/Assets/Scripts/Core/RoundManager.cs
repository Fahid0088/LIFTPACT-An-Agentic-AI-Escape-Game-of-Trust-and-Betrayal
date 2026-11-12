using System;
using System.IO;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.Experiments;
using LiftPact.World;

namespace LiftPact.Core
{
    /// <summary>
    /// Owns one round: the round seed, the authoritative WorldState, the WorldEventBus, the research logger
    /// and the seeded RoundSetup (saboteur, objectives, relationships).
    /// Every other system reaches the world truth through RoundManager.Instance.
    /// Runs before other scripts so the world exists when they register themselves.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class RoundManager : MonoBehaviour
    {
        public static RoundManager Instance { get; private set; }

        /// <summary>Set before loading the scene (tests, experiment runner) to force a seed.</summary>
        public static int? SeedOverride { get; set; }

        [Tooltip("0 = pick a new random seed each round. Set a value to replay a round exactly.")]
        [SerializeField] private int roundSeed = 0;
        [SerializeField] private RoundConfig config;
        [Tooltip("The NPC profiles taking part in this round.")]
        [SerializeField] private AgentProfile[] cast = new AgentProfile[0];

        public int Seed { get; private set; }
        public RoundConfig Config => config;

        /// <summary>Random source for scene setup (item placements). Systems with their own needs use SeedUtil sub-seeds.</summary>
        public System.Random Rng { get; private set; }

        public WorldEventBus Events { get; private set; }
        public WorldState World { get; private set; }
        public GameLogger Logger { get; private set; }
        public RoundSetupResult Setup { get; private set; }
        /// <summary>Engine-side ShareInformation action + claim registry (with engine truth for metrics).</summary>
        public InformationExchange Exchange { get; private set; }
        /// <summary>Engine authority for promises: DSL commitments + runtime monitors + observability rule.</summary>
        public PromiseSystem Promises { get; private set; }
        /// <summary>Ids → positions / operables for agent tools (stations, doors, items, characters, rooms).</summary>
        public WorldObjectRegistry Registry { get; private set; }
        /// <summary>Public-goods contributions (engine truth, for the Inspector and the finale).</summary>
        public ContributionTracker Contributions { get; private set; }
        /// <summary>The experiment this round belongs to (null during normal play).</summary>
        public ExperimentSettings Experiment { get; private set; }
        /// <summary>Scarcity scenario changes applied this round (experiments only).</summary>
        public ScenarioRecord Scenario { get; private set; }
        /// <summary>File-name prefix for this round's side files (setup, memory exports).</summary>
        public string FilePrefix { get; private set; }
        /// <summary>Anonymous id for this round's backend calls: random, not derived from the seed, never tied to a person.</summary>
        public string SessionId { get; } = Guid.NewGuid().ToString("N").Substring(0, 16);

        /// <summary>Seconds until the floor seals (normal play), from RoundConfig.</summary>
        public float RoundSeconds => RoundSecondsOverride ?? (Experiment != null ? Experiment.roundSeconds : config != null ? config.roundSeconds : 720f);
        /// <summary>Tests: a shorter round.</summary>
        public static float? RoundSecondsOverride { get; set; }

        /// <summary>Seconds since the round started. Used as the timestamp for events and memories.</summary>
        public float GameTime => Time.time - startTime;

        private float startTime;

        public void Configure(RoundConfig roundConfig, AgentProfile[] roundCast)
        {
            config = roundConfig;
            cast = roundCast;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            // An experiment (set by the batch runner before the scene loads) fixes the seed, the log location and the
            // mechanism strategies. It is logged as the first JSONL line.
            Experiment = LiftPact.Core.Experiment.Current;
            Seed = SeedOverride ?? (Experiment != null ? Experiment.seed
                                                        : roundSeed != 0 ? roundSeed : System.Environment.TickCount & int.MaxValue);
            Rng = new System.Random(Seed);
            startTime = Time.time;

            string logDir = null;
            FilePrefix = $"round_{Seed}";
            if (Experiment != null)
            {
                FilePrefix = $"{Experiment.runId}_{Experiment.condition}_{Experiment.persona}_{Experiment.scarcity}_s{Seed}";
                if (!string.IsNullOrEmpty(Experiment.scenarioId))
                    FilePrefix += $"_{Experiment.scenarioId}_r{Experiment.repeat}_{Experiment.promiseFraming}";
                if (!string.IsNullOrEmpty(Experiment.outputDir)) logDir = Path.Combine(Experiment.outputDir, "logs", Experiment.runId);
            }
            // The menu's frozen hotel is scenery, not a round: nothing about it goes in the logs.
            bool scenery = GameFlow.InMenu;
            Logger = new GameLogger(Seed, () => GameTime, !scenery && (config == null || config.writeLogsToDisk), logDir,
                                    Experiment != null ? FilePrefix + ".jsonl" : null);
            if (Experiment != null && Experiment.leanLogs)
                Logger.SkipOnDisk = new System.Collections.Generic.HashSet<string> { "decision", "action", "memory", "npc_move" };
            if (Experiment != null) Logger.Log("experiment", Experiment);
            Events = new WorldEventBus(() => GameTime);
            World = new WorldState(Events);
            Registry = new WorldObjectRegistry();
            Contributions = new ContributionTracker(Events);
            Events.OnEvent += e => Logger.Log("event", e);

            ApplySeededPlacements();

            Setup = RoundSetup.Run(Seed, SetupConfig(), cast, new[] { CharacterIdentity.PlayerId });
            if (Experiment != null)
            {
                Scenario = ScenarioSetup.ApplyObjectives(Setup, Experiment);
                Logger.Log("scenario", Scenario);
            }
            Logger.Log("round_setup", Setup);
            if (!scenery && Experiment?.leanLogs != true) Logger.WriteJsonFile($"{FilePrefix}_setup.json", Setup);
            Exchange = new InformationExchange(World, Events, Logger, () => Setup.saboteurId);
            Promises = new PromiseSystem(World, Events, Exchange, Logger, () => GameTime, LiftPact.Core.Experiment.Ablations.promises);
            if (Experiment != null) gameObject.AddComponent<ExperimentDirector>();

            Debug.Log($"[LIFTPACT] Round started. Seed = {Seed}. Saboteur = " +
                      (string.IsNullOrEmpty(Setup.saboteurId) ? "none" : Setup.saboteurId) +
                      $". Log: {Logger.LogFilePath}");
        }

        /// <summary>Calm mode (or a saboteur-off scenario): this round's config without the saboteur. Otherwise the asset as it is.</summary>
        private RoundConfig SetupConfig()
        {
            bool off = Experiment != null ? Experiment.saboteurOff : GameFlow.CalmMode;
            if (!off || config == null) return config;
            var calm = Instantiate(config);
            calm.enableSaboteur = false;
            return calm;
        }

        /// <summary>Sorted by key so the same seed always gives the same layout, regardless of scene order.</summary>
        private void ApplySeededPlacements()
        {
            var placements = FindObjectsByType<SeededPlacement>(FindObjectsSortMode.None);
            System.Array.Sort(placements, (a, b) => string.CompareOrdinal(a.PlacementKey, b.PlacementKey));
            foreach (var p in placements) p.Apply(Rng);
        }

        private void Start()
        {
            // Published in Start so every system that subscribed in Awake/OnEnable receives it.
            Events.Publish(new WorldEvent
            {
                type = WorldEventType.RoundStarted,
                description = $"Round started with seed {Seed}.",
                isPublic = true
            });
        }

        private float nextPromiseTick;

        private void Update()
        {
            if (Time.time < nextPromiseTick) return;
            nextPromiseTick = Time.time + 0.25f;
            Promises.Tick(GameTime); // time-based promise deadlines
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Logger?.Dispose();
            Instance = null;
        }
    }
}

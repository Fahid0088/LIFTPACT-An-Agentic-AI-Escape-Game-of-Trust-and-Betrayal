using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Decision;

namespace LiftPact.Core
{
    /// <summary>Experimental conditions (MasterPrompts/01 §4). In T1 (no LLM) A and B are offline approximations.</summary>
    public enum Condition { A, B, C, C_M1, C_M2, C_M3 }

    /// <summary>Contention factor: High = NPCs may sell items for votes, shared demand, a starting item.</summary>
    public enum Scarcity { Low, High }

    /// <summary>Scripted player personas (Experiments/Personas). None = no scripted player (NPC-only rounds).</summary>
    public enum PersonaKind { None, Honest, Betrayer, Manipulator, FreeRider, Detective, Scripted }

    /// <summary>One experimental round (or, with the list fields, a matrix of rounds).</summary>
    [Serializable]
    public class ExperimentSettings
    {
        public Condition condition = Condition.C;
        public Scarcity scarcity = Scarcity.Low;
        public PersonaKind persona = PersonaKind.None;
        public int seed = 1;
        public float timeScale = 10f;
        [Tooltip("Fixed real-time step per frame (Time.captureDeltaTime) so a batch runs as fast as the CPU allows with a " +
                 "constant game step of frameStep × timeScale. 0 = real time.")]
        public float frameStep = 0.01f;
        public float roundSeconds = 480f;
        public bool llmEnabled = false;
        public string outputDir = "";
        public string runId = "run";
        [Tooltip("Non-circularity (01 §3.1): 0 in every experimental condition. Only a labelled sensitivity run changes it.")]
        public float verifiablePromiseBonus = 0f;

        [Header("T2: LLM in the loop (Phase 7)")]
        [Tooltip("How promises are presented to the LLM: \"verified\" (engine-checked ones are labelled) or \"unverifiable\" (RQ6-T2).")]
        public string promiseFraming = "verified";
        [Tooltip("Backend base URL; empty = the BackendConfig asset.")]
        public string backendUrl = "";
        [Tooltip("w_llm: utility bonus for the LLM's selected candidate (0 = the LLM's preference carries no weight).")]
        public float llmCandidateBonus = 0.3f;

        [Header("Phase 11")]
        [Tooltip("Writes only what analysis/ reads (no decision, action or memory lines, no per-agent exports). Logging never changes what happens in a round.")]
        public bool leanLogs;
        [Tooltip("Sensitivity runs: GameTheoryConfig fields to scale, e.g. \"voteAlpha=1.25,wGoal=0.75\".")]
        public string weightOverrides = "";
        [Tooltip("Labelled exploratory run: the scripted player honours no vote pact in the finale.")]
        public bool noEndorse;
        [Tooltip("A scenario from StreamingAssets/Experiments (T2 and demos). Sets the persona to Scripted.")]
        public string scenarioId = "";
        public int repeat;
        public bool saboteurOff;
        [Tooltip("Added to a scenario's fixed seeds. Dry runs use it, so plumbing checks never touch the T2 seeds.")]
        public int seedOffset;

        [Header("Matrix (batch runner). Empty = just the single values above.")]
        public List<string> scenarios = new List<string>();
        public int repeats = 1;
        public List<int> seeds = new List<int>();
        public List<Condition> conditions = new List<Condition>();
        public List<PersonaKind> personas = new List<PersonaKind>();
        public List<Scarcity> scarcities = new List<Scarcity>();

        public ExperimentSettings Clone() => (ExperimentSettings)MemberwiseClone();

        /// <summary>Every cell of the matrix as single-round settings, in a fixed order.</summary>
        public List<ExperimentSettings> Expand()
        {
            var cells = new List<ExperimentSettings>();
            if (scenarios.Count > 0) return ExpandScenarios();
            var sc = scarcities.Count > 0 ? scarcities : new List<Scarcity> { scarcity };
            var co = conditions.Count > 0 ? conditions : new List<Condition> { condition };
            var pe = personas.Count > 0 ? personas : new List<PersonaKind> { persona };
            var se = seeds.Count > 0 ? seeds : new List<int> { seed };
            foreach (var s in sc)
            foreach (var p in pe)
            foreach (var c in co)
            foreach (var seedValue in se)
            {
                var cell = Clone();
                cell.scarcity = s; cell.persona = p; cell.condition = c; cell.seed = seedValue;
                cell.seeds = new List<int>(); cell.conditions = new List<Condition>();
                cell.personas = new List<PersonaKind>(); cell.scarcities = new List<Scarcity>();
                cells.Add(cell);
            }
            return cells;
        }

        /// <summary>Scenario matrix: every scenario × condition × repeat, each repeat on that scenario's own fixed seed.</summary>
        private List<ExperimentSettings> ExpandScenarios()
        {
            var cells = new List<ExperimentSettings>();
            var co = conditions.Count > 0 ? conditions : new List<Condition> { condition };
            foreach (var id in scenarios)
            {
                var script = LiftPact.Experiments.ScenarioLibrary.Load(id);
                if (script == null || script.seeds.Count == 0) continue;
                foreach (var c in co)
                for (int r = 0; r < repeats; r++)
                    cells.Add(ForScenario(script, c, r));
            }
            return cells;
        }

        public ExperimentSettings ForScenario(LiftPact.Experiments.ScenarioScript script, Condition c, int r)
        {
            var cell = Clone();
            cell.scenarioId = script.id;
            cell.repeat = r;
            cell.condition = c;
            cell.persona = PersonaKind.Scripted;
            cell.scarcity = script.scarcity == "High" ? Scarcity.High : Scarcity.Low;
            cell.seed = script.seeds[r % script.seeds.Count] + seedOffset;
            cell.saboteurOff = !script.saboteur;
            if (script.roundSeconds > 0f) cell.roundSeconds = script.roundSeconds;
            cell.seeds = new List<int>(); cell.conditions = new List<Condition>();
            cell.personas = new List<PersonaKind>(); cell.scarcities = new List<Scarcity>();
            cell.scenarios = new List<string>();
            return cell;
        }

        /// <summary>Two runs of a scenario differ by repeat and framing as well; the plain T1 key stays as it was.</summary>
        public string CellKey => string.IsNullOrEmpty(scenarioId) ? $"{seed}|{condition}|{persona}|{scarcity}"
                                                                   : $"{seed}|{condition}|{persona}|{scarcity}|{scenarioId}|{repeat}|{promiseFraming}";

        /// <summary>The same key from a CSV row.</summary>
        public static string KeyOf(string seed, string condition, string persona, string scarcity, string scenario, string repeat, string framing) =>
            string.IsNullOrEmpty(scenario) ? $"{seed}|{condition}|{persona}|{scarcity}" : $"{seed}|{condition}|{persona}|{scarcity}|{scenario}|{repeat}|{framing}";
    }

    /// <summary>Inspector-editable experiment preset (Assets/Data/Experiments/*.asset).</summary>
    [CreateAssetMenu(menuName = "LiftPact/Experiment Config", fileName = "ExperimentConfig")]
    public class ExperimentConfig : ScriptableObject
    {
        public ExperimentSettings settings = new ExperimentSettings();
    }

    /// <summary>
    /// The experiment that is running, if any. Null = normal play (condition C, Phase-5 behaviour).
    /// Set by the batch runner (or parsed from the command line) BEFORE the scene loads; RoundManager.Awake applies it.
    /// Agent code never reads this: it only receives the AblationProfile strategies.
    /// </summary>
    public static class Experiment
    {
        public static ExperimentSettings Current { get; set; }
        public static bool IsActive => Current != null;

        /// <summary>The mechanism strategies for the current condition (full VOW during normal play).</summary>
        public static AblationProfile Ablations => AblationsFor(Current?.condition ?? GameFlow.PlayCondition);

        /// <summary>
        /// Game-theory weights for this round. During an experiment a runtime copy is returned with the
        /// non-circularity rule applied (verifiablePromiseBonus = 0 unless a labelled sensitivity run sets it) and
        /// selling switched on for Scarcity = High. Normal play gets the asset unchanged.
        /// </summary>
        public static GameTheoryConfig Configure(GameTheoryConfig asset)
        {
            if (Current == null || asset == null) return asset;
            var copy = UnityEngine.Object.Instantiate(asset);
            copy.name = asset.name + " (experiment)";
            copy.verifiablePromiseBonus = Current.verifiablePromiseBonus;
            copy.enableSelling = Current.scarcity == Scarcity.High;
            copy.wLlm = Current.llmCandidateBonus;
            copy.maxEndorsements = 5;      // scripted players hold many vote pacts; they can honour them all
            copy.enableInitiative = false; // NPC initiative needs a human player; personas never answer it
            ApplyWeightOverrides(copy, Current.weightOverrides);
            return copy;
        }

        /// <summary>Scales the named float fields of the config. An unknown name is an error: a sensitivity run must not silently do nothing.</summary>
        public static void ApplyWeightOverrides(GameTheoryConfig config, string overrides)
        {
            if (string.IsNullOrEmpty(overrides)) return;
            foreach (var part in overrides.Split(','))
            {
                var kv = part.Split('=');
                var field = typeof(GameTheoryConfig).GetField(kv[0].Trim());
                if (kv.Length != 2 || field == null || field.FieldType != typeof(float))
                    throw new ArgumentException("Bad weight override: " + part);
                field.SetValue(config, (float)field.GetValue(config) * float.Parse(kv[1], CultureInfo.InvariantCulture));
            }
        }

        public static AblationProfile AblationsFor(Condition condition)
        {
            switch (condition)
            {
                case Condition.C_M1:
                    return new AblationProfile { name = "C_M1", promises = new RecordOnlyPromises() };
                case Condition.C_M2:
                    return new AblationProfile { name = "C_M2", perception = new GlobalGate(), trust = new ScalarTrust() };
                case Condition.A:
                    return new AblationProfile { name = "A", promises = new RecordOnlyPromises(), trust = new ScalarTrust(),
                                                 memoryHorizon = new ShortTermHorizon(20f) };
                case Condition.B:
                    return new AblationProfile { name = "B", promises = new RecordOnlyPromises(), trust = new ScalarTrust() };
                case Condition.C_M3:   // vote reasons written by the LLM: differs from C only in T2 (Phase 7/8)
                    return new AblationProfile { name = "C_M3" };
                default:
                    return AblationProfile.Full;
            }
        }

        /// <summary>
        /// Parses experiment arguments, e.g.
        /// <c>-condition C_M1 -scarcity High -persona Betrayer -seed 17 -timescale 10 -out results/t1 -runId pilot</c>.
        /// Matrix form: <c>-seeds 1-20 -conditions C,C_M1 -personas Betrayer,Honest -scarcities High</c>.
        /// Returns null when no experiment argument is present.
        /// </summary>
        public static ExperimentSettings FromArgs(IList<string> args)
        {
            var s = new ExperimentSettings();
            bool any = false;
            for (int i = 0; i < args.Count - 1; i++)
            {
                string key = args[i].ToLowerInvariant(), v = args[i + 1];
                bool known = true;
                switch (key)
                {
                    case "-condition": s.condition = ParseEnum<Condition>(v); break;
                    case "-scarcity": s.scarcity = ParseEnum<Scarcity>(v); break;
                    case "-persona": s.persona = ParseEnum<PersonaKind>(v); break;
                    case "-seed": s.seed = int.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-timescale": s.timeScale = float.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-roundseconds": s.roundSeconds = float.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-out": s.outputDir = v; break;
                    case "-runid": s.runId = v; break;
                    case "-vpb": s.verifiablePromiseBonus = float.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-framestep": s.frameStep = float.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-llm": s.llmEnabled = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    case "-framing": s.promiseFraming = v.ToLowerInvariant(); break;
                    case "-backend": s.backendUrl = v; break;
                    case "-wllm": s.llmCandidateBonus = float.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-lean": s.leanLogs = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    case "-weights": s.weightOverrides = v; break;
                    case "-noendorse": s.noEndorse = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    case "-scenarios": s.scenarios = v == "all" ? LiftPact.Experiments.ScenarioLibrary.AllScenarioIds() : v.Split(',').Select(x => x.Trim()).ToList(); break;
                    case "-repeats": s.repeats = int.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-seedoffset": s.seedOffset = int.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-seeds": s.seeds = ParseSeeds(v); break;
                    case "-conditions": s.conditions = v.Split(',').Select(ParseEnum<Condition>).ToList(); break;
                    case "-personas": s.personas = v.Split(',').Select(ParseEnum<PersonaKind>).ToList(); break;
                    case "-scarcities": s.scarcities = v.Split(',').Select(ParseEnum<Scarcity>).ToList(); break;
                    default: known = false; break;
                }
                if (known) { any = true; i++; }
            }
            return any ? s : null;
        }

        /// <summary>"1-20" or "4,8,15".</summary>
        public static List<int> ParseSeeds(string v)
        {
            var list = new List<int>();
            foreach (var part in v.Split(','))
            {
                var range = part.Split('-');
                if (range.Length == 2)
                {
                    int a = int.Parse(range[0], CultureInfo.InvariantCulture), b = int.Parse(range[1], CultureInfo.InvariantCulture);
                    for (int x = a; x <= b; x++) list.Add(x);
                }
                else list.Add(int.Parse(part, CultureInfo.InvariantCulture));
            }
            return list;
        }

        private static T ParseEnum<T>(string v) where T : struct => (T)Enum.Parse(typeof(T), v.Trim(), true);
    }
}

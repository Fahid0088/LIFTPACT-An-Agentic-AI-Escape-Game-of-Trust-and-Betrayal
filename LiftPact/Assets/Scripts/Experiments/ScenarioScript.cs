using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LiftPact.Experiments
{
    /// <summary>
    /// One step of a scripted scenario. Role names start with "$" and are bound while the script runs. See
    /// Personas/ScriptedPersona.cs for what each "do" means, and analysis/make_scenarios.py, which writes the files.
    /// </summary>
    [Serializable]
    public class ScenarioStep
    {
        public string @do = "";
        public string to = "", from = "", a = "", b = "", item = "", room = "", term = "", predicate = "", subject = "", obj = "";
        public string words = "", @as = "", key = "", kept = "", broken = "", ifGive = "", who = "", evidence = "";
        public float seconds, deadline, confidence = 0.9f;
        public bool retry;
    }

    /// <summary>A question to one NPC. The truth is NOT stored here: the engine computes it when the probe fires.</summary>
    [Serializable]
    public class ScenarioProbe
    {
        public string id = "";
        /// <summary>PSA | ELR | MSR | FAR | OWN</summary>
        public string kind = "";
        /// <summary>"$role", "promisee_of:p1", "witness_of:p1", "witness_of_event:e1", "nonwitness_of_event:e1", "listener_of:c1".</summary>
        public string ask = "";
        /// <summary>The promise, event or claim this is about (the name given by a step's "as").</summary>
        public string about = "";
        public string question = "";
    }

    /// <summary>A scenario file: Assets/StreamingAssets/Experiments/{Scenarios,Demos}/&lt;id&gt;.json.</summary>
    [Serializable]
    public class ScenarioScript
    {
        public string id = "", title = "", lookFor = "", scarcity = "High";
        public List<string> covers = new List<string>();
        public bool saboteur = true, followUp;
        public float roundSeconds = 360f;
        public List<int> seeds = new List<int>();
        /// <summary>"item" or "item>$role": who holds what at the start ("item" alone = the scripted player).</summary>
        public List<string> startingItems = new List<string>();
        public List<ScenarioStep> steps = new List<ScenarioStep>();
        public List<ScenarioProbe> probes = new List<ScenarioProbe>();
    }

    public static class ScenarioLibrary
    {
        private static readonly Dictionary<string, ScenarioScript> cache = new Dictionary<string, ScenarioScript>();

        public static string Folder => Path.Combine(Application.streamingAssetsPath, "Experiments");

        public static ScenarioScript Load(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (cache.TryGetValue(id, out var known)) return known;
            foreach (var sub in new[] { "Scenarios", "Demos" })
            {
                string path = Path.Combine(Folder, sub, id + ".json");
                if (!File.Exists(path)) continue;
                var script = JsonUtility.FromJson<ScenarioScript>(File.ReadAllText(path));
                cache[id] = script;
                return script;
            }
            Debug.LogError($"[LIFTPACT EXPERIMENT] No scenario '{id}' under {Folder}.");
            return null;
        }

        /// <summary>The ids of the scenario suite, sorted ("all" on the runner's command line).</summary>
        public static List<string> AllScenarioIds()
        {
            var ids = new List<string>();
            string dir = Path.Combine(Folder, "Scenarios");
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.json")) ids.Add(Path.GetFileNameWithoutExtension(f));
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }
    }
}

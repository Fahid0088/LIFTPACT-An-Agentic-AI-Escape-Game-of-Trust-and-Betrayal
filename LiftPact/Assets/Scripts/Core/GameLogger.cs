using System;
using System.IO;
using UnityEngine;

namespace LiftPact.Core
{
    /// <summary>
    /// Structured research log for one round. Writes JSON Lines to
    /// Application.persistentDataPath/logs/round_&lt;seed&gt;_&lt;timestamp&gt;.jsonl:
    ///   {"t":12.30,"cat":"event","data":{...}}
    /// Every system logs through RoundManager.Instance.Logger so a round can be analysed afterwards
    /// (Phase 11 metrics). Never pass secrets (API keys, tokens) to this logger.
    /// </summary>
    public class GameLogger : IDisposable
    {
        public string LogDirectory { get; }
        public string LogFilePath { get; }

        private readonly Func<float> clock;
        private readonly int seed;
        private StreamWriter writer;

        /// <summary>Categories not written to disk (lean logs). In-process listeners still receive them.</summary>
        public System.Collections.Generic.HashSet<string> SkipOnDisk { get; set; }

        /// <param name="directory">Log folder (default: persistentDataPath/logs). The experiment runner uses results/t1/logs/&lt;runId&gt;.</param>
        /// <param name="fileName">JSONL file name (default: round_&lt;seed&gt;_&lt;timestamp&gt;.jsonl).</param>
        public GameLogger(int seed, Func<float> clock, bool writeToDisk = true, string directory = null, string fileName = null)
        {
            this.seed = seed;
            this.clock = clock;
            LogDirectory = string.IsNullOrEmpty(directory) ? Path.Combine(Application.persistentDataPath, "logs") : directory;
            LogFilePath = Path.Combine(LogDirectory, string.IsNullOrEmpty(fileName) ? $"round_{seed}_{DateTime.Now:yyyyMMdd_HHmmss}.jsonl" : fileName);

            if (!writeToDisk) return;
            try
            {
                Directory.CreateDirectory(LogDirectory);
                writer = new StreamWriter(LogFilePath, append: false) { AutoFlush = true };
            }
            catch (Exception ex)
            {
                // Logging must never break the game (e.g. read-only file systems).
                Debug.LogWarning($"[LIFTPACT] File logging disabled: {ex.Message}");
                writer = null;
            }
        }

        /// <summary>Raised for every structured log line (category, JSON payload): in-process metrics read it.</summary>
        public event Action<string, string> Logged;

        /// <summary>Logs a [Serializable] payload (JsonUtility) under a category.</summary>
        public void Log(string category, object payload)
        {
            string data = payload == null ? "null" : JsonUtility.ToJson(payload);
            Logged?.Invoke(category, data);
            if (SkipOnDisk != null && SkipOnDisk.Contains(category)) return;
            WriteLine($"{{\"t\":{clock():0.00},\"seed\":{seed},\"cat\":\"{category}\",\"data\":{data}}}");
        }

        /// <summary>Logs a short free-text message.</summary>
        public void LogMessage(string category, string message)
        {
            WriteLine($"{{\"t\":{clock():0.00},\"seed\":{seed},\"cat\":\"{category}\",\"msg\":\"{Escape(message)}\"}}");
        }

        /// <summary>Writes a standalone pretty JSON file next to the round log (e.g. round_123_setup.json).</summary>
        public void WriteJsonFile(string fileName, object payload)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                File.WriteAllText(Path.Combine(LogDirectory, fileName), JsonUtility.ToJson(payload, true));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LIFTPACT] Could not write {fileName}: {ex.Message}");
            }
        }

        private void WriteLine(string line)
        {
            if (writer == null) return;
            try { writer.WriteLine(line); }
            catch (Exception ex) { Debug.LogWarning($"[LIFTPACT] Log write failed: {ex.Message}"); writer = null; }
        }

        private static string Escape(string s) => s?.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") ?? "";

        public void Dispose()
        {
            writer?.Dispose();
            writer = null;
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using LiftPact.Core;

namespace LiftPact.Experiments
{
    /// <summary>
    /// Headless T1 batch runner: plays every cell of a matrix (seeds × conditions × personas × scarcity), one scene
    /// load per round, and appends one CSV row per round. Resumable: cells already in the CSV are skipped.
    /// Started from the command line of a player build (see Editor/ExperimentRunner.cs), or from the Editor menu.
    /// </summary>
    public class ExperimentBatch : MonoBehaviour
    {
        public const string SceneName = "Hotel_Greybox";
        /// <summary>Editor hand-off: the menu writes the matrix here before entering Play mode.</summary>
        public static string EditorRequestPath => Path.Combine(Application.dataPath, "..", "Temp", "liftpact_experiment.json");

        public static ExperimentBatch Instance { get; private set; }
        public int Completed { get; private set; }
        public int Skipped { get; private set; }
        public int Total { get; private set; }

        private List<ExperimentSettings> pending;
        private bool quitWhenDone;
        private float maxRealSecondsPerRound = 900f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            ExperimentSettings request = null;
#if UNITY_EDITOR
            if (File.Exists(EditorRequestPath))
            {
                request = JsonUtility.FromJson<ExperimentSettings>(File.ReadAllText(EditorRequestPath));
                File.Delete(EditorRequestPath);
            }
#else
            request = Experiment.FromArgs(Environment.GetCommandLineArgs());
#endif
            if (request != null) Launch(request, quitWhenDone: !Application.isEditor);
        }

        /// <summary>Queues the matrix; the first pending cell becomes the scene that is loading right now.</summary>
        public static ExperimentBatch Launch(ExperimentSettings matrix, bool quitWhenDone)
        {
            if (string.IsNullOrEmpty(matrix.outputDir)) matrix.outputDir = Path.Combine(Application.persistentDataPath, "results", "t1");
            matrix.outputDir = Path.GetFullPath(matrix.outputDir);
            var cells = matrix.Expand();
            var done = RoundMetrics.ExistingKeys(Path.Combine(matrix.outputDir, matrix.runId + ".csv"));

            var go = new GameObject("ExperimentBatch");
            DontDestroyOnLoad(go);
            var batch = Instance = go.AddComponent<ExperimentBatch>();
            batch.quitWhenDone = quitWhenDone;
            batch.pending = cells.Where(c => !done.Contains(c.CellKey)).ToList();
            batch.Total = cells.Count;
            batch.Skipped = cells.Count - batch.pending.Count;
            Debug.Log($"[LIFTPACT EXPERIMENT] batch '{matrix.runId}': {cells.Count} cells, {batch.Skipped} already in the CSV, " +
                      $"{batch.pending.Count} to run → {matrix.outputDir}");
            Experiment.Current = batch.pending.FirstOrDefault();
            batch.StartCoroutine(batch.RunAll());
            return batch;
        }

        private IEnumerator RunAll()
        {
            yield return null; // the scene that was already loading becomes cell 0
            for (int i = 0; i < pending.Count; i++)
            {
                Experiment.Current = pending[i];
                RoundManager.SeedOverride = null;
                if (i > 0 || SceneManager.GetActiveScene().name != SceneName) SceneManager.LoadScene(SceneName);
                yield return null;
                yield return null;

                float limit = Time.realtimeSinceStartup + maxRealSecondsPerRound;
                ExperimentDirector director = null;
                while (Time.realtimeSinceStartup < limit && (director == null || !director.Done))
                {
                    if (director == null && RoundManager.Instance != null) director = RoundManager.Instance.GetComponent<ExperimentDirector>();
                    yield return null;
                }
                if (director == null || !director.Done) Debug.LogError($"[LIFTPACT EXPERIMENT] {pending[i].CellKey} timed out (no CSV row).");
                else Completed++;
            }

            Debug.Log($"[LIFTPACT EXPERIMENT] batch finished: {Completed} run, {Skipped} skipped, {Total} cells.");
            Experiment.Current = null;
            Time.timeScale = 1f;
            Time.captureDeltaTime = 0f;
            if (quitWhenDone) Application.Quit();
#if UNITY_EDITOR
            else UnityEditor.EditorApplication.isPlaying = false;
#endif
        }
    }
}

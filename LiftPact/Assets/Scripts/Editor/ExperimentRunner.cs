using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using LiftPact.Core;
using LiftPact.Experiments;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// T1 experiment runner (MasterPrompts/PHASE_05B §2.5).
    ///  - Headless (recommended): build the Windows runner once, then run it with the matrix on the command line:
    ///      Unity.exe -batchmode -quit -projectPath LiftPact -executeMethod LiftPact.EditorTools.ExperimentRunner.BuildRunnerCli
    ///      Builds/ExperimentRunner/LiftPactRunner.exe -batchmode -nographics -seeds 1-20 -conditions C,C_M1
    ///          -personas Betrayer,Honest -scarcities High -timescale 10 -out &lt;abs&gt;/results/t1 -runId pilot
    ///  - In the Editor: LiftPact ▸ Experiments ▸ Run Pilot in Editor (same matrix, plays in the Game view).
    /// Each round appends one row to results/t1/&lt;runId&gt;.csv; cells already in the CSV are skipped (resumable).
    /// </summary>
    public static class ExperimentRunner
    {
        public const string ScenePath = "Assets/Scenes/Hotel_Greybox.unity";
        public const string GamePath = "Builds/Game/LiftPact.exe";
        public static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        public static string RunnerPath => Path.Combine(Application.dataPath, "..", "Builds", "ExperimentRunner", "LiftPactRunner.exe");

        /// <summary>The 5B pilot: 20 seeds × {C, C−M1} × {Betrayer, Honest} × {High}.</summary>
        public static ExperimentSettings PilotMatrix(string runId = "pilot")
        {
            var s = new ExperimentSettings
            {
                runId = runId, timeScale = 10f, roundSeconds = 480f, verifiablePromiseBonus = 0f,
                outputDir = Path.Combine(ProjectRoot, "results", "t1"),
                conditions = new List<Condition> { Condition.C, Condition.C_M1 },
                personas = new List<PersonaKind> { PersonaKind.Betrayer, PersonaKind.Honest },
                scarcities = new List<Scarcity> { Scarcity.High },
            };
            for (int i = 1; i <= 20; i++) s.seeds.Add(i);
            return s;
        }

        [MenuItem("LiftPact/Experiments/Run Pilot in Editor")]
        public static void RunPilotInEditor() => RunInEditor(PilotMatrix());

        [MenuItem("LiftPact/Experiments/Run Smoke Test in Editor (2 seeds)")]
        public static void RunSmokeInEditor()
        {
            var s = PilotMatrix("smoke");
            s.seeds = new List<int> { 1, 2 };
            RunInEditor(s);
        }

        public static void RunInEditor(ExperimentSettings matrix)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[LIFTPACT] Stop Play mode first."); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Directory.CreateDirectory(Path.GetDirectoryName(ExperimentBatch.EditorRequestPath));
            File.WriteAllText(ExperimentBatch.EditorRequestPath, JsonUtility.ToJson(matrix, true));
            EditorSceneManager.OpenScene(ScenePath);
            EditorApplication.EnterPlaymode();
        }

        [MenuItem("LiftPact/Experiments/Build Headless Runner (Windows)")]
        public static void BuildRunnerMenu()
        {
            var report = BuildRunner();
            EditorUtility.DisplayDialog("LIFTPACT", report.summary.result == BuildResult.Succeeded
                ? "Runner built:\n" + Path.GetFullPath(RunnerPath) : "Build failed — see the Console.", "OK");
        }

        /// <summary>For -executeMethod in batch mode. Exit code 0 = built.</summary>
        public static void BuildRunnerCli()
        {
            var report = BuildRunner();
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>The playable game for testers and demos: LiftPact/Builds/Game/LiftPact.exe (the same scene, menu first).</summary>
        [MenuItem("LiftPact/Build Game (Windows)")]
        public static void BuildGameMenu()
        {
            var report = BuildGame();
            EditorUtility.DisplayDialog("LIFTPACT", report.summary.result == BuildResult.Succeeded
                ? "Game built:\n" + Path.GetFullPath(GamePath) : "Build failed — see the Console.", "OK");
        }

        public static void BuildGameCli()
        {
            var report = BuildGame();
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        public static BuildReport BuildGame()
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = GamePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            Debug.Log($"[LIFTPACT] Game build: {report.summary.result}, {report.summary.totalSize / (1024 * 1024)} MB → {Path.GetFullPath(GamePath)}");
            return report;
        }

        public static BuildReport BuildRunner()
        {
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = RunnerPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[LIFTPACT] Experiment runner build: {report.summary.result}, {report.summary.totalSize / (1024 * 1024)} MB, " +
                      $"{report.summary.totalTime.TotalSeconds:0}s → {Path.GetFullPath(RunnerPath)}");
            return report;
        }
    }
}

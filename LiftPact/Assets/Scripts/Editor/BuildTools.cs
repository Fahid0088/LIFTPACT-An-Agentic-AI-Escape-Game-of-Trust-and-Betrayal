using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// Reproducible release builds (MasterPrompts/PHASE_12):
    ///  - LiftPact ▸ Build Web (WebGL)  →  Builds/Web            (also -executeMethod LiftPact.EditorTools.BuildTools.BuildWebCli)
    ///  - LiftPact ▸ Build Game (Windows) → Builds/Game          (the demo backup; ExperimentRunner.BuildGame)
    /// The Web settings: IL2CPP, managed stripping Medium (Assets/link.xml), Brotli + decompression fallback, data caching,
    /// no debug symbols, exceptions "explicitly thrown only", code optimised for disk size with LTO, the LiftPact template and
    /// the "Web" quality level (cheaper shadows and lights). The backend address is NOT baked in: it is read at start from
    /// StreamingAssets/backend.json, which the build writes and which can be edited in the uploaded files later.
    /// </summary>
    public static class BuildTools
    {
        public const string WebPath = "Builds/Web";
        public const string WebQualityName = "Web";
        public const string WebPipelinePath = "Assets/Settings/Web_RPAsset.asset";
        private const string PcPipelinePath = "Assets/Settings/PC_RPAsset.asset";

        [MenuItem("LiftPact/Build Web (WebGL)")]
        public static void BuildWebMenu()
        {
            var report = BuildWeb(null);
            EditorUtility.DisplayDialog("LIFTPACT", report.summary.result == BuildResult.Succeeded
                ? "Web build:\n" + Path.GetFullPath(WebPath) : "Build failed — see the Console.", "OK");
        }

        /// <summary>
        /// -backendUrl https://… sets the address in backend.json; without it the build plays offline.
        /// -development makes a development build with the profiler for the performance pass (docs/perf.md); never upload that one.
        /// </summary>
        public static void BuildWebCli()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-backendUrl");
            bool dev = Array.IndexOf(args, "-development") >= 0;
            var report = BuildWeb(i >= 0 && i + 1 < args.Length ? args[i + 1] : null, dev);
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        public static void BuildWindowsCli() => ExperimentRunner.BuildGameCli();

        [MenuItem("LiftPact/Build Windows (demo backup)")]
        public static void BuildWindowsMenu() => ExperimentRunner.BuildGameMenu();

        public static BuildReport BuildWindows() => ExperimentRunner.BuildGame();

        public static BuildReport BuildWeb(string backendUrl) => BuildWeb(backendUrl, false);

        public static BuildReport BuildWeb(string backendUrl, bool development)
        {
            ApplyWebSettings();
            EditorUserBuildSettings.development = development;
            EditorUserBuildSettings.connectProfiler = development;
            EnsureWebQuality();
            WriteBackendConfig(backendUrl);
            AssetDatabase.SaveAssets();

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ExperimentRunner.ScenePath },
                locationPathName = development ? WebPath + "_Dev" : WebPath,
                target = BuildTarget.WebGL,
                options = development ? BuildOptions.Development | BuildOptions.ConnectWithProfiler : BuildOptions.None,
            });
            long bytes = Directory.Exists(WebPath) ? new DirectoryInfo(WebPath).GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
            Debug.Log($"[LIFTPACT] Web build: {report.summary.result}, {bytes / (1024f * 1024f):0.0} MB on disk (compressed) → {Path.GetFullPath(WebPath)}");
            return report;
        }

        /// <summary>Player settings for the Web target only: the Windows game and the experiment runner keep theirs.</summary>
        public static void ApplyWebSettings()
        {
            var web = NamedBuildTarget.WebGL;
            PlayerSettings.SetScriptingBackend(web, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(web, ManagedStrippingLevel.Medium);
            PlayerSettings.SetIl2CppCompilerConfiguration(web, Il2CppCompilerConfiguration.Master);
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.template = "PROJECT:LiftPact";
            PlayerSettings.WebGL.showDiagnostics = false;
            PlayerSettings.runInBackground = false;
            PlayerSettings.defaultWebScreenWidth = 1280;
            PlayerSettings.defaultWebScreenHeight = 720;
            EditorUserBuildSettings.development = false;
            SetCodeOptimizationDiskSizeLto();
        }

        /// <summary>UnityEditor.WebGL.UserBuildSettings lives in the Web module's own assembly, so it is set by reflection: this file
        /// must still compile on a machine without the module.</summary>
        private static void SetCodeOptimizationDiskSizeLto()
        {
            var settings = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("UnityEditor.WebGL.UserBuildSettings")).FirstOrDefault(t => t != null);
            var prop = settings?.GetProperty("codeOptimization");
            if (prop == null) { Debug.LogWarning("[LIFTPACT] Web code optimisation not found; left as it was."); return; }
            prop.SetValue(null, Enum.Parse(prop.PropertyType, "DiskSizeLTO"));
            Debug.Log("[LIFTPACT] Web code optimisation: " + prop.GetValue(null));
        }

        // ================================================================== the "Web" quality level

        /// <summary>
        /// A quality level "Web" for the Web target only: a copy of the PC pipeline with smaller shadow maps, one shadow cascade,
        /// no soft shadows, no additional-light shadows, 2 lights per object, no MSAA. Lighting is mostly baked, so the readability
        /// gate is re-measured on this level (LightingCaptureTests.CaptureRooms_WebQuality).
        /// </summary>
        public static int EnsureWebQuality()
        {
            if (AssetDatabase.LoadMainAssetAtPath(WebPipelinePath) == null)
            {
                AssetDatabase.CopyAsset(PcPipelinePath, WebPipelinePath);
                AssetDatabase.ImportAsset(WebPipelinePath);
            }
            var pipeline = AssetDatabase.LoadMainAssetAtPath(WebPipelinePath);
            var p = new SerializedObject(pipeline);
            void Set(string name, int value) { var f = p.FindProperty(name); if (f != null) f.intValue = value; }
            void SetF(string name, float value) { var f = p.FindProperty(name); if (f != null) f.floatValue = value; }
            void SetB(string name, bool value) { var f = p.FindProperty(name); if (f != null) f.boolValue = value; }
            Set("m_MSAA", 1);
            Set("m_MainLightShadowmapResolution", 1024);
            Set("m_AdditionalLightsPerObjectLimit", 2);
            SetB("m_AdditionalLightShadowsSupported", false);
            Set("m_AdditionalLightsShadowmapResolution", 512);
            SetF("m_ShadowDistance", 25f);
            Set("m_ShadowCascadeCount", 1);
            SetB("m_SoftShadowsSupported", false);
            p.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(pipeline);

            var quality = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = quality.FindProperty("m_QualitySettings");
            int index = -1, pc = -1;
            for (int i = 0; i < levels.arraySize; i++)
            {
                string n = levels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue;
                if (n == WebQualityName) index = i;
                if (n == "PC") pc = i;
            }
            if (index < 0)
            {
                levels.InsertArrayElementAtIndex(pc >= 0 ? pc : levels.arraySize - 1);   // a copy of PC, placed after it
                index = (pc >= 0 ? pc : levels.arraySize - 2) + 1;
                levels.MoveArrayElement(index, levels.arraySize - 1);
                index = levels.arraySize - 1;
            }
            var level = levels.GetArrayElementAtIndex(index);
            level.FindPropertyRelative("name").stringValue = WebQualityName;
            level.FindPropertyRelative("customRenderPipeline").objectReferenceValue = pipeline;
            var antiAliasing = level.FindPropertyRelative("antiAliasing");
            if (antiAliasing != null) antiAliasing.intValue = 0;
            var realtime = level.FindPropertyRelative("pixelLightCount");
            if (realtime != null) realtime.intValue = 2;

            var defaults = quality.FindProperty("m_PerPlatformDefaultQuality");
            for (int i = 0; i < defaults.arraySize; i++)
            {
                var entry = defaults.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("first").stringValue == "WebGL") entry.FindPropertyRelative("second").intValue = index;
            }
            quality.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            return index;
        }

        [MenuItem("LiftPact/Create Web Quality Level")]
        public static void EnsureWebQualityMenu() => Debug.Log("[LIFTPACT] Web quality level index " + EnsureWebQuality());

        /// <summary>For -executeMethod: creates the level without building (tests measure the lighting gate on it).</summary>
        public static void EnsureWebQualityCli()
        {
            EnsureWebQuality();
            EditorApplication.Exit(0);
        }

        // ================================================================== backend address

        /// <summary>StreamingAssets/backend.json: { "baseUrl": "...", "enabled": true }. Empty = offline brain only.</summary>
        public static void WriteBackendConfig(string backendUrl)
        {
            string dir = Path.Combine(Application.dataPath, "StreamingAssets");
            Directory.CreateDirectory(dir);
            var json = JsonUtility.ToJson(new LiftPact.Networking.WebBackendSettings { baseUrl = (backendUrl ?? "").TrimEnd('/'), enabled = !string.IsNullOrEmpty(backendUrl) }, true);
            File.WriteAllText(Path.Combine(dir, LiftPact.Networking.WebBackendSettings.FileName), json);
            AssetDatabase.Refresh();
        }
    }
}

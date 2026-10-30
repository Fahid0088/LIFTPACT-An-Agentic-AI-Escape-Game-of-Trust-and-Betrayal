using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using LiftPact.World;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// Builds Data/AudioLibrary.asset from Assets/ThirdParty/Audio, and the mixer (groups Music, SFX, Ambience, UI; snapshots
    /// Blackout, Powered, Finale). Unity has no public API for creating mixers, so this uses the editor's internal
    /// AudioMixerController by reflection. If that ever fails the game still plays, just unmixed.
    /// </summary>
    public static class AudioAssets
    {
        private const string Lib = "Assets/Data/AudioLibrary.asset";
        private const string MixerPath = "Assets/Audio/LiftPactMixer.mixer";
        private const string Root = "Assets/ThirdParty/Audio/";

        public static (AudioLibrary, AudioMixer) Ensure()
        {
            var lib = AssetDatabase.LoadAssetAtPath<AudioLibrary>(Lib);
            if (lib == null)
            {
                lib = ScriptableObject.CreateInstance<AudioLibrary>();
                AssetDatabase.CreateAsset(lib, Lib);
            }
            AudioClip C(string folder, string name) => AssetDatabase.LoadAssetAtPath<AudioClip>($"{Root}{folder}/{name}.ogg");
            AudioClip[] Steps(string floor) => Enumerable.Range(0, 5).Select(i => C("Impact", $"footstep_{floor}_00{i}")).Where(c => c != null).ToArray();

            lib.ambienceLobby = C("SciFi", "spaceEngineLow_000");
            lib.ambienceGenerator = C("SciFi", "engineCircular_000");
            lib.ambienceStorage = C("SciFi", "spaceEngineLow_001");
            lib.ambienceSecurity = C("SciFi", "computerNoise_000");
            lib.ambienceLounge = C("SciFi", "spaceEngineLow_000");

            // Real tracks win if they exist; otherwise slowed-down drones stand in, and we don't call that music in the docs.
            var tracks = Directory.Exists(Root + "Music") ? Directory.GetFiles(Root + "Music").Where(f => !f.EndsWith(".meta") && !f.EndsWith(".txt")).OrderBy(f => f).ToArray() : new string[0];
            AudioClip Track(int i) => tracks.Length > i ? AssetDatabase.LoadAssetAtPath<AudioClip>(tracks[i].Replace('\\', '/')) : null;
            lib.musicBase = Track(0) ?? C("SciFi", "spaceEngineLow_001");
            lib.musicTension = Track(1) ?? C("SciFi", "forceField_000");
            lib.musicFinale = Track(2) ?? C("SciFi", "computerNoise_000");
            lib.musicPitch = tracks.Length > 0 ? 1f : 0.6f;

            lib.stepsCarpet = Steps("carpet");
            lib.stepsConcrete = Steps("concrete");
            lib.stepsWood = Steps("wood");
            lib.doorUnlock = C("SciFi", "doorOpen_000");
            lib.repairDone = C("SciFi", "impactMetal_000");
            lib.pickup = C("Impact", "impactSoft_medium_000");
            lib.itemGiven = C("Impact", "impactWood_medium_000");
            lib.pactSealed = C("Jingles", "jingles_SAX05");
            lib.betrayalRevealed = C("Jingles", "jingles_HIT05");
            lib.lieExposed = C("Jingles", "jingles_PIZZI05");
            lib.voteCard = C("Jingles", "jingles_PIZZI00");
            lib.elevatorDing = C("Jingles", "jingles_STEEL00");
            EditorUtility.SetDirty(lib);

            var missing = typeof(AudioLibrary).GetFields().Where(f => f.FieldType == typeof(AudioClip) && (AudioClip)f.GetValue(lib) == null).Select(f => f.Name).ToList();
            if (missing.Count > 0) Debug.LogWarning("[LIFTPACT] Audio library is missing: " + string.Join(", ", missing));

            AudioMixer mixer = null;
            try { mixer = EnsureMixer(); }
            catch (Exception ex) { Debug.LogWarning("[LIFTPACT] Could not build the audio mixer (the game plays unmixed): " + ex.Message); }
            AssetDatabase.SaveAssets();
            return (lib, mixer);
        }

        private static AudioMixer EnsureMixer()
        {
            var existing = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
            if (existing != null) return existing;
            Directory.CreateDirectory("Assets/Audio");
            AssetDatabase.Refresh();

            const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var controllerType = typeof(AudioImporter).Assembly.GetType("UnityEditor.Audio.AudioMixerController");
            var controller = controllerType.GetMethod("CreateMixerControllerAtPath", All).Invoke(null, new object[] { MixerPath });

            var master = controllerType.GetProperty("masterGroup", All).GetValue(controller);
            var create = controllerType.GetMethod("CreateNewGroup", All);
            var add = controllerType.GetMethod("AddChildToParent", All);
            var volumes = new (string group, float blackout, float powered, float finale)[]
            {
                ("Music", -4f, -6f, -1f), ("SFX", 0f, 0f, 0f), ("Ambience", 0f, -3f, -9f), ("UI", 0f, 0f, 0f),
            };
            var groups = volumes.Select(v =>
            {
                var g = create.Invoke(controller, new object[] { v.group, false });
                add.Invoke(controller, new[] { g, master });
                return g;
            }).ToArray();
            controllerType.GetMethod("OnSubAssetChanged", All)?.Invoke(controller, null);

            // Snapshots: the first one exists already (rename it), clone the others from it.
            var targetProp = controllerType.GetProperty("TargetSnapshot", All);
            var snapshotsProp = controllerType.GetProperty("snapshots", All);
            var first = targetProp.GetValue(controller);
            ((UnityEngine.Object)first).name = "Blackout";
            var clone = controllerType.GetMethod("CloneNewSnapshotFromTarget", All);
            foreach (var name in new[] { "Powered", "Finale" })
            {
                clone.Invoke(controller, new object[] { false });
                var all = (Array)snapshotsProp.GetValue(controller);
                ((UnityEngine.Object)all.GetValue(all.Length - 1)).name = name;
            }

            var snapshots = (Array)snapshotsProp.GetValue(controller);
            var setVolume = groups[0].GetType().GetMethod("SetValueForVolume", All);
            for (int s = 0; s < snapshots.Length; s++)
                for (int g = 0; g < groups.Length; g++)
                {
                    float db = s == 0 ? volumes[g].blackout : s == 1 ? volumes[g].powered : volumes[g].finale;
                    setVolume.Invoke(groups[g], new[] { controller, snapshots.GetValue(s), (object)db });
                }
            EditorUtility.SetDirty((UnityEngine.Object)controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(MixerPath, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
        }
    }
}

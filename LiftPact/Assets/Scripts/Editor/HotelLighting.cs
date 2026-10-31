using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using TMPro;
using LiftPact.World;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// Baked indirect light for the art scene. The hotel's lamps stay realtime for their direct light (they switch with the
    /// power), and Mixed + Baked Indirect bakes only their bounce. Both power states get a bake; LightmapStateSwitcher swaps
    /// them at runtime. The ceiling stays out of the bake so the flat ambient can reach the rooms and give soft contact
    /// shadows: a closed box would otherwise see no ambient at all.
    /// </summary>
    public static class HotelLighting
    {
        private const string Dir = "Assets/Art/Lighting";
        private const string SettingsPath = Dir + "/HotelLighting.lighting";
        private const string StatesPath = Dir + "/LightingStates.asset";

        // The same levels SceneLightingSetup uses at runtime.
        private static readonly Color BlackoutAmbient = new Color(0.47f, 0.39f, 0.45f);
        private static readonly Color PoweredAmbient = new Color(0.60f, 0.53f, 0.46f);

        public static LightingStates EnsureStates()
        {
            EnsureDir();
            var states = AssetDatabase.LoadAssetAtPath<LightingStates>(StatesPath);
            if (states == null)
            {
                states = ScriptableObject.CreateInstance<LightingStates>();
                AssetDatabase.CreateAsset(states, StatesPath);
            }
            return states;
        }

        private static void EnsureDir()
        {
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/Art", "Lighting");
        }

        /// <summary>Static flags, lamps, probes and settings. Call before the scene is saved.</summary>
        public static void Prepare()
        {
            EnsureDir();
            MergeStatics();
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                bool lamp = l.GetComponent<PoweredLight>() != null || l.GetComponent<FlickerLight>() != null;
                l.lightmapBakeType = lamp ? LightmapBakeType.Mixed : LightmapBakeType.Realtime;
                if (lamp) l.bounceIntensity = 1.6f;
            }

            var bakedRoots = new[] { "Geometry", "Props", "Art" }.Select(GameObject.Find).Where(g => g != null).Select(g => g.transform).ToList();
            var geometry = GameObject.Find("Geometry").transform;
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject) & ~StaticEditorFlags.ContributeGI;
                bool opaque = r.sharedMaterial != null && r.sharedMaterial.renderQueue < 2500;
                bool inBake = opaque && r.name != "Ceiling" && bakedRoots.Any(root => r.transform.IsChildOf(root));
                if (inBake && r.transform.IsChildOf(geometry))
                {
                    flags |= StaticEditorFlags.ContributeGI;
                    r.receiveGI = ReceiveGI.Lightmaps;
                }
                else if (inBake && r.bounds.size.magnitude >= 0.7f)
                {
                    // Furniture blocks and bounces light, and takes its own from the probes.
                    flags |= StaticEditorFlags.ContributeGI;
                    r.receiveGI = ReceiveGI.LightProbes;
                }
                if (r.name.StartsWith("Merged_")) flags |= StaticEditorFlags.OccludeeStatic | (r.transform.IsChildOf(geometry) ? StaticEditorFlags.OccluderStatic : 0);
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags);
                // Probes near the ceiling see almost nothing, so it takes the live ambient that follows the power state.
                if (r.name == "Ceiling") r.lightProbeUsage = LightProbeUsage.Off;
            }

            var parent = new GameObject("LightProbesAndReflections").transform;
            var positions = new List<Vector3>();
            foreach (var zone in Object.FindObjectsByType<RoomZone>(FindObjectsSortMode.None))
            {
                var size = zone.Size;
                var c = zone.transform.position;
                foreach (float y in new[] { 0.4f, 1.5f, 2.6f })
                    for (float x = -size.x / 2f + 0.5f; x <= size.x / 2f - 0.5f; x += 2.4f)
                        for (float z = -size.z / 2f + 0.5f; z <= size.z / 2f - 0.5f; z += 2.4f)
                            positions.Add(new Vector3(c.x + x, y, c.z + z));

                var go = new GameObject("Reflection_" + zone.RoomId);
                go.transform.SetParent(parent, false);
                go.transform.position = c;
                var probe = go.AddComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Realtime;
                probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
                probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
                probe.resolution = 64;
                probe.size = size;
                probe.boxProjection = true;
                probe.farClipPlane = 30f;
                probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
                probe.backgroundColor = new Color(0.02f, 0.02f, 0.025f);
            }
            parent.gameObject.AddComponent<LightProbeGroup>().probePositions = positions.ToArray();

            var s = AssetDatabase.LoadAssetAtPath<LightingSettings>(SettingsPath);
            if (s == null)
            {
                s = new LightingSettings();
                AssetDatabase.CreateAsset(s, SettingsPath);
            }
            s.bakedGI = true;
            s.realtimeGI = false;
            s.mixedBakeMode = MixedLightingMode.IndirectOnly;
            s.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            s.lightmapResolution = 10f;
            s.lightmapMaxSize = 1024;
            s.lightmapPadding = 2;
            s.directionalityMode = LightmapsMode.NonDirectional;
            s.directSampleCount = 32;
            s.indirectSampleCount = 256;
            s.environmentSampleCount = 128;
            s.maxBounces = 2;
            s.ao = true;
            s.aoMaxDistance = 1f;
            s.filteringMode = LightingSettings.FilterMode.Auto;
            EditorUtility.SetDirty(s);
            Lightmapping.lightingSettings = s;
        }

        /// <summary>
        /// Merges everything static into one mesh per room and material: this is what brings the scene into its draw call
        /// budget, and with occlusion culling a room you can't see costs nothing. The originals keep their colliders.
        /// </summary>
        private static void MergeStatics()
        {
            var geometry = GameObject.Find("Geometry").transform;
            var art = GameObject.Find("Art").transform;
            var buckets = new Dictionary<(string room, Material material, bool geo), List<CombineInstance>>();
            var merged = new List<MeshRenderer>();
            foreach (var root in new[] { geometry, GameObject.Find("Props").transform, art })
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!r.enabled || r.name == "Ceiling" || r.GetComponent<TMP_Text>() != null || r.GetComponentInParent<NeonSign>(true) != null) continue;
                    var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh == null) continue;
                    string room = NearestRoom(r.bounds.center);
                    for (int sub = 0; sub < mesh.subMeshCount && sub < r.sharedMaterials.Length; sub++)
                    {
                        var key = (room, r.sharedMaterials[sub], root == geometry);
                        if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<CombineInstance>();
                        list.Add(new CombineInstance { mesh = mesh, subMeshIndex = sub, transform = r.transform.localToWorldMatrix });
                    }
                    merged.Add(r);
                }

            string dir = Dir + "/Merged";
            if (AssetDatabase.IsValidFolder(dir)) AssetDatabase.DeleteAsset(dir);
            AssetDatabase.CreateFolder(Dir, "Merged");
            foreach (var kv in buckets)
            {
                string name = $"Merged_{kv.Key.room}_{kv.Key.material.name}";
                var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                mesh.CombineMeshes(kv.Value.ToArray(), true, true, false);
                if (!kv.Key.material.HasProperty("_BumpMap") || kv.Key.material.GetTexture("_BumpMap") == null) mesh.tangents = null;
                if (kv.Key.geo) Unwrapping.GenerateSecondaryUVSet(mesh);
                else mesh.uv2 = null;
                mesh.UploadMeshData(false);
                AssetDatabase.CreateAsset(mesh, $"{dir}/{name}.asset");

                var go = new GameObject(name);
                go.transform.SetParent(kv.Key.geo ? geometry : art, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = kv.Key.material;
                bool transparent = kv.Key.material.renderQueue >= 2500;
                r.shadowCastingMode = transparent ? ShadowCastingMode.Off : ShadowCastingMode.On;
            }
            foreach (var r in merged) r.enabled = false;

            // Whatever is now only hidden meshes under Art can go.
            foreach (Transform group in art.Cast<Transform>().ToList())
                foreach (Transform child in group.Cast<Transform>().ToList())
                {
                    var rs = child.GetComponentsInChildren<Renderer>(true);
                    bool onlyHidden = rs.All(x => !x.enabled) && child.GetComponentInChildren<Collider>(true) == null && child.GetComponentInChildren<Light>(true) == null;
                    if (onlyHidden) Object.DestroyImmediate(child.gameObject);
                }
            Debug.Log($"[LIFTPACT] Merged {merged.Count} renderers into {buckets.Count} meshes.");
        }

        private static string NearestRoom(Vector3 p)
        {
            var inside = RoomZone.FindAt(p);
            if (inside != null) return inside.RoomId;
            return Object.FindObjectsByType<RoomZone>(FindObjectsSortMode.None).OrderBy(z => (z.transform.position - p).sqrMagnitude).First().RoomId;
        }

        /// <summary>Bakes powered, then blackout (the state the scene is saved in). Returns false if either bake failed.</summary>
        public static bool BakeStates(Scene scene, string scenePath)
        {
            var states = EnsureStates();
            bool ok = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (bool powered in new[] { true, false })
            {
                foreach (var l in Object.FindObjectsByType<PoweredLight>(FindObjectsSortMode.None)) l.PreviewState(powered);
                RenderSettings.ambientLight = powered ? PoweredAmbient : BlackoutAmbient;
                if (!Lightmapping.Bake())
                {
                    Debug.LogWarning($"[LIFTPACT] Lightmap bake failed ({(powered ? "powered" : "blackout")}); the scene keeps realtime lighting only.");
                    ok = false;
                    break;
                }
                var maps = LightmapSettings.lightmaps.Select((d, i) => Keep(d.lightmapColor, powered ? "Powered" : "Blackout", i)).ToArray();
                var probes = LightmapSettings.lightProbes != null ? LightingStates.Flatten(LightmapSettings.lightProbes.bakedProbes) : new float[0];
                if (powered) { states.poweredLightmaps = maps; states.poweredProbes = probes; }
                else { states.blackoutLightmaps = maps; states.blackoutProbes = probes; }
            }
            foreach (var l in Object.FindObjectsByType<PoweredLight>(FindObjectsSortMode.None)) l.PreviewState(false);
            if (!ok)
            {
                states.poweredLightmaps = states.blackoutLightmaps = new Texture2D[0];
                states.poweredProbes = states.blackoutProbes = new float[0];
            }
            EditorUtility.SetDirty(states);
            StaticOcclusionCulling.smallestOccluder = 1.5f;
            StaticOcclusionCulling.smallestHole = 0.25f;
            StaticOcclusionCulling.backfaceThreshold = 100f;
            StaticOcclusionCulling.Compute();
            EditorSceneManager.SaveScene(scene, scenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[LIFTPACT] Lighting bake ok={ok} in {sw.Elapsed.TotalSeconds:0}s: {states.blackoutLightmaps.Length} lightmap(s) per state, {states.blackoutProbes.Length / 27} probes, lightmapper {Lightmapping.lightingSettings.lightmapper}.");
            return ok;
        }

        private static Texture2D Keep(Texture2D map, string state, int index)
        {
            string from = AssetDatabase.GetAssetPath(map);
            string to = $"{Dir}/Lightmap_{state}_{index}{Path.GetExtension(from)}";
            AssetDatabase.DeleteAsset(to);
            AssetDatabase.CopyAsset(from, to);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(to);
        }
    }
}

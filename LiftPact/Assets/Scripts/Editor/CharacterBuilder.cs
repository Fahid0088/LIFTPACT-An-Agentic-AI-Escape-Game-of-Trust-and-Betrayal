using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using LiftPact.Agents;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// LiftPact ▸ Build Character Prefabs: the five NPCs from the Quaternius humanoid rigs (04 §3). Each outfit's meshes and
    /// accessories are skinned into one mesh with a shared colour palette, so an NPC costs one draw call and all five share a
    /// material. That replaces per-renderer property blocks, which would cost a draw per colour slot and break the SRP Batcher.
    /// </summary>
    public static class CharacterBuilder
    {
        private const string Dir = "Assets/Art/Characters";
        private const string Models = "Assets/ThirdParty/Characters/";
        private const string Clips = "Assets/ThirdParty/Animations/UAL1_Standard.fbx";
        private const string ControllerPath = Dir + "/Npc.controller";

        private static readonly Color Dark = new Color(0.07f, 0.07f, 0.08f);
        private static readonly Color Leather = new Color(0.24f, 0.14f, 0.08f);
        private static readonly Color BrassTone = new Color(0.72f, 0.54f, 0.2f);
        private static readonly Color PaperTone = new Color(0.86f, 0.82f, 0.7f);

        private class Spec
        {
            public string name, model;
            public float height = 1.75f, widen = 1f;
            public string walk = "Walk_Loop", tell = "Interact";
            public NpcTellLook look = NpcTellLook.Down;
            public Func<Color, Dictionary<string, Color>> slots;
            public Action<Kit, Color> accessories;
        }

        private static readonly Spec[] Specs =
        {
            new Spec
            {
                name = "Marco", model = "Men/Men_Worker", height = 1.76f,
                look = NpcTellLook.Down,
                slots = c => new Dictionary<string, Color> { { "Worker_Vest", c }, { "Worker_Yellow", Dark }, { "LightBrown", new Color(0.2f, 0.2f, 0.24f) } },
                // Tool belt.
                accessories = (k, c) =>
                {
                    k.Box("Hips", new Vector3(0f, 0.02f, 0f), new Vector3(0.36f, 0.06f, 0.24f), Leather);
                    k.Box("Hips", new Vector3(-0.18f, -0.06f, 0.03f), new Vector3(0.07f, 0.16f, 0.12f), Leather);
                    k.Box("Hips", new Vector3(0.18f, -0.08f, 0.03f), new Vector3(0.04f, 0.2f, 0.04f), new Color(0.5f, 0.5f, 0.52f));
                },
            },
            new Spec
            {
                name = "Iris", model = "Women/Women_Suit", height = 1.68f, walk = "Walk_Formal_Loop",
                look = NpcTellLook.Down,
                slots = c => new Dictionary<string, Color> { { "Black", c }, { "Hair_Blond", Dark }, { "Hair_Brown", Dark } },
                // Glasses, clipboard, long coat tails.
                accessories = (k, c) =>
                {
                    foreach (float side in new[] { -0.042f, 0.042f })
                    {
                        k.Box("Head", new Vector3(side, 0.122f, 0.106f), new Vector3(0.066f, 0.006f, 0.006f), Dark);
                        k.Box("Head", new Vector3(side, 0.086f, 0.106f), new Vector3(0.066f, 0.006f, 0.006f), Dark);
                        k.Box("Head", new Vector3(side - 0.033f, 0.104f, 0.106f), new Vector3(0.006f, 0.04f, 0.006f), Dark);
                        k.Box("Head", new Vector3(side + 0.033f, 0.104f, 0.106f), new Vector3(0.006f, 0.04f, 0.006f), Dark);
                    }
                    k.Box("Hand.L", new Vector3(0.06f, -0.02f, 0.05f), new Vector3(0.2f, 0.015f, 0.26f), PaperTone);
                    k.Box("Hips", new Vector3(0f, -0.32f, -0.13f), new Vector3(0.36f, 0.72f, 0.05f), c * 0.75f);
                },
            },
            new Spec
            {
                name = "Vivian", model = "Women/Women_Formal", height = 1.7f, walk = "Walk_Formal_Loop",
                look = NpcTellLook.Player,
                slots = c => new Dictionary<string, Color> { { "LimeGreen", c }, { "Red", new Color(0.26f, 0.08f, 0.05f) }, { "Gold", BrassTone } },
                // A stole across the shoulders.
                accessories = (k, c) =>
                {
                    k.Sphere("Chest", new Vector3(0f, 0.08f, -0.02f), new Vector3(0.4f, 0.13f, 0.26f), c * 0.55f);
                    k.Sphere("Chest", new Vector3(0.1f, -0.1f, 0.09f), new Vector3(0.1f, 0.42f, 0.05f), c * 0.55f);
                    k.Sphere("Chest", new Vector3(-0.08f, -0.14f, -0.11f), new Vector3(0.12f, 0.5f, 0.05f), c * 0.55f);
                },
            },
            new Spec
            {
                name = "Tomas", model = "Men/Men_Suit", height = 1.92f, widen = 1.12f, walk = "Walk_Formal_Loop", tell = "Idle_Loop",
                look = NpcTellLook.Iris,
                slots = c => new Dictionary<string, Color> { { "Suit", c * 0.62f }, { "Black", new Color(0.13f, 0.13f, 0.12f) }, { "Tie", Dark }, { "White", c * 0.4f } },
                // Heavy coat: raised collar and a long skirt.
                accessories = (k, c) =>
                {
                    k.Sphere("Chest", new Vector3(0f, 0.12f, -0.05f), new Vector3(0.34f, 0.15f, 0.26f), c * 0.5f);
                    k.Box("Hips", new Vector3(0f, -0.34f, -0.13f), new Vector3(0.42f, 0.78f, 0.06f), c * 0.5f);
                },
            },
            new Spec
            {
                name = "Kade", model = "Men/Men_Casual", height = 1.72f, tell = "Interact",
                look = NpcTellLook.Exit,
                slots = c => new Dictionary<string, Color> { { "Purple", c * 0.8f }, { "LightBlue", new Color(0.13f, 0.13f, 0.17f) }, { "White", c * 0.8f } },
                // A hood down the back and a backpack.
                accessories = (k, c) =>
                {
                    k.Sphere("Neck", new Vector3(0f, 0.02f, -0.08f), new Vector3(0.24f, 0.16f, 0.18f), c * 0.55f);
                    k.Box("Chest", new Vector3(0f, -0.08f, -0.19f), new Vector3(0.3f, 0.42f, 0.16f), new Color(0.15f, 0.13f, 0.16f));
                    k.Box("Chest", new Vector3(0f, 0.08f, -0.28f), new Vector3(0.22f, 0.1f, 0.05f), c * 0.5f);
                },
            },
        };

        /// <summary>The prefab for a cast member, or null if the characters aren't built.</summary>
        public static GameObject PrefabFor(string displayName)
        {
            var spec = Specs.FirstOrDefault(s => displayName.Contains(s.name));
            return spec == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/{spec.name}.prefab");
        }

        [MenuItem("LiftPact/Build Character Prefabs")]
        public static void BuildAll()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Art")) AssetDatabase.CreateFolder("Assets", "Art");
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/Art", "Characters");
            CastAssetFactory.EnsureCast(overwrite: false, out var cast, out _);

            var clips = AssetDatabase.LoadAllAssetsAtPath(Clips).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview")).ToDictionary(c => c.name);
            var controller = BuildController(clips);
            var palette = new Palette();
            var builds = new List<(Spec spec, GameObject go, Kit kit)>();
            foreach (var spec in Specs)
            {
                var color = cast.First(p => p.displayName.Contains(spec.name)).signatureColor;
                builds.Add(Prepare(spec, color, palette));
            }

            var material = palette.Save();
            foreach (var (spec, go, kit) in builds)
            {
                kit.Finish(material, spec.name);
                var animator = go.GetComponent<Animator>();
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                animator.runtimeAnimatorController = Override(spec, controller, clips);
                go.AddComponent<NpcVisualConfig>().Configure(spec.look);
                PrefabUtility.SaveAsPrefabAsset(go, $"{Dir}/{spec.name}.prefab");
                Debug.Log($"[LIFTPACT] Character {spec.name}: {spec.model}, avatar human={animator.avatar != null && animator.avatar.isHuman} valid={animator.avatar != null && animator.avatar.isValid}, {kit.Triangles} tris.");
                UnityEngine.Object.DestroyImmediate(go);
            }
            AssetDatabase.SaveAssets();
        }

        private static (Spec, GameObject, Kit) Prepare(Spec spec, Color signature, Palette palette)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}{spec.model}.fbx");
            if (asset == null) throw new FileNotFoundException($"Missing character model {spec.model}. Is the pack in Assets/ThirdParty/Characters?");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = spec.name;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var kit = new Kit(go, palette);
            float h = kit.MeasureHeight();
            float k = spec.height / Mathf.Max(h, 1e-3f);
            go.transform.localScale = new Vector3(k * spec.widen, k, k * spec.widen);
            kit.AddOutfit(spec.slots(signature));
            spec.accessories?.Invoke(kit, signature);
            return (spec, go, kit);
        }

        // ------------------------------------------------------------------ animator

        private static AnimatorController BuildController(Dictionary<string, AnimationClip> clips)
        {
            AnimationClip Clip(string n) => clips.TryGetValue(n, out var c) ? c : throw new KeyNotFoundException("Missing animation " + n);
            AssetDatabase.DeleteAsset(ControllerPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            ctrl.AddParameter(NpcAnimator.SpeedParam, AnimatorControllerParameterType.Float);
            ctrl.AddParameter(NpcAnimator.PoseParam, AnimatorControllerParameterType.Int);
            ctrl.AddParameter(NpcAnimator.PointParam, AnimatorControllerParameterType.Trigger);
            ctrl.AddParameter(NpcAnimator.TellParam, AnimatorControllerParameterType.Trigger);

            var machine = ctrl.layers[0].stateMachine;
            var locomotion = ctrl.CreateBlendTreeInController("Locomotion", out var tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = NpcAnimator.SpeedParam;
            tree.useAutomaticThresholds = false;
            tree.AddChild(Clip("Idle_Loop"), 0f);
            tree.AddChild(Clip("Walk_Loop"), 1.6f);
            machine.defaultState = locomotion;

            void Pose(NpcPose pose, string clip, float speed = 1f)
            {
                var s = machine.AddState(pose.ToString());
                s.motion = Clip(clip);
                s.speed = speed;
                var into = machine.AddAnyStateTransition(s);
                into.AddCondition(AnimatorConditionMode.Equals, (int)pose, NpcAnimator.PoseParam);
                into.canTransitionToSelf = false;
                into.duration = 0.25f;
                into.hasExitTime = false;
                var back = s.AddTransition(locomotion);
                back.AddCondition(AnimatorConditionMode.Equals, (int)NpcPose.Locomotion, NpcAnimator.PoseParam);
                back.duration = 0.3f;
                back.hasExitTime = false;
            }
            Pose(NpcPose.Talk, "Idle_Talking_Loop");
            Pose(NpcPose.Work, "Fixing_Kneeling");
            Pose(NpcPose.Nervous, "Idle_Loop", 1.45f); // no nervous clip in the pack: a quicker idle, plus the darting glances
            Pose(NpcPose.Sit, "Sitting_Idle_Loop");
            Pose(NpcPose.Cheer, "Dance_Loop");
            Pose(NpcPose.Defeated, "Crouch_Idle_Loop");

            void OneShot(string name, string param, string clip)
            {
                var s = machine.AddState(name);
                s.motion = Clip(clip);
                var into = locomotion.AddTransition(s);
                into.AddCondition(AnimatorConditionMode.If, 0f, param);
                into.duration = 0.2f;
                into.hasExitTime = false;
                var back = s.AddTransition(locomotion);
                back.hasExitTime = true;
                back.exitTime = 0.9f;
                back.duration = 0.25f;
            }
            OneShot("Point", NpcAnimator.PointParam, "Spell_Simple_Shoot"); // the clear arm-out gesture; the pack's only "pointing" clip holds a gun
            OneShot("Tell", NpcAnimator.TellParam, "Interact");
            EditorUtility.SetDirty(ctrl);
            return ctrl;
        }

        /// <summary>The personality differences are clip swaps on the one shared controller.</summary>
        private static RuntimeAnimatorController Override(Spec spec, AnimatorController ctrl, Dictionary<string, AnimationClip> clips)
        {
            string path = $"{Dir}/{spec.name}.overrideController";
            AssetDatabase.DeleteAsset(path);
            var ov = new AnimatorOverrideController(ctrl);
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            ov.GetOverrides(pairs);
            for (int i = 0; i < pairs.Count; i++)
            {
                string original = pairs[i].Key.name;
                if (original == "Walk_Loop") pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(pairs[i].Key, clips[spec.walk]);
                if (original == "Interact") pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(pairs[i].Key, clips[spec.tell]);
            }
            ov.ApplyOverrides(pairs);
            AssetDatabase.CreateAsset(ov, path);
            return ov;
        }

        // ------------------------------------------------------------------ palette

        /// <summary>One flat colour per cell in a small texture; a triangle's UVs pick its colour.</summary>
        private class Palette
        {
            private const int Columns = 16, CellPixels = 4;
            private readonly List<Color> colors = new List<Color>();

            public Vector2 Uv(Color c)
            {
                c.a = 1f;
                int i = colors.FindIndex(x => Mathf.Abs(x.r - c.r) + Mathf.Abs(x.g - c.g) + Mathf.Abs(x.b - c.b) < 0.008f);
                if (i < 0) { colors.Add(c); i = colors.Count - 1; }
                return new Vector2(i, 0f); // resolved in Save, when the grid's size is known
            }

            public int Rows => Mathf.CeilToInt(colors.Count / (float)Columns);
            public Vector2 Resolve(Vector2 cell)
            {
                int i = (int)cell.x;
                return new Vector2((i % Columns + 0.5f) / Columns, (i / Columns + 0.5f) / Rows);
            }

            public Material Save()
            {
                string texPath = $"{Dir}/Palette.png";
                var tex = new Texture2D(Columns * CellPixels, Rows * CellPixels, TextureFormat.RGB24, false);
                for (int y = 0; y < tex.height; y++)
                    for (int x = 0; x < tex.width; x++)
                    {
                        int i = y / CellPixels * Columns + x / CellPixels;
                        tex.SetPixel(x, y, i < colors.Count ? colors[i] : Color.magenta);
                    }
                tex.Apply();
                File.WriteAllBytes(texPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceSynchronousImport);
                var imp = (TextureImporter)AssetImporter.GetAtPath(texPath);
                imp.mipmapEnabled = false;
                imp.filterMode = FilterMode.Point;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.npotScale = TextureImporterNPOTScale.None;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.SaveAndReimport();

                string matPath = $"{Dir}/Character.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (m == null)
                {
                    m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    AssetDatabase.CreateAsset(m, matPath);
                }
                m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
                m.SetColor("_BaseColor", Color.white);
                m.SetFloat("_Smoothness", 0.2f);
                EditorUtility.SetDirty(m);
                return m;
            }
        }

        // ------------------------------------------------------------------ the merged mesh

        /// <summary>Collects skinned triangles in world space at the model's rest pose and writes one mesh.</summary>
        private class Kit
        {
            private readonly GameObject root;
            private readonly Palette palette;
            private readonly List<Transform> bones = new List<Transform>();
            private readonly List<Vector3> verts = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> cells = new List<Vector2>();
            private readonly List<BoneWeight> weights = new List<BoneWeight>();
            private readonly List<int> tris = new List<int>();

            public int Triangles => tris.Count / 3;

            public Kit(GameObject go, Palette p)
            {
                root = go;
                palette = p;
            }

            public float MeasureHeight()
            {
                float low = float.MaxValue, high = float.MinValue;
                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var m = smr.sharedMesh;
                    var v = m.vertices;
                    var w = m.boneWeights;
                    var bp = m.bindposes;
                    var t = smr.bones;
                    for (int i = 0; i < v.Length; i++)
                    {
                        float y = Skin(t, bp, w[i], v[i], true).y;
                        low = Mathf.Min(low, y);
                        high = Mathf.Max(high, y);
                    }
                }
                return high - low;
            }

            private static Vector3 Skin(Transform[] t, Matrix4x4[] bp, BoneWeight w, Vector3 v, bool point)
            {
                Vector3 One(int bone) => point ? (t[bone].localToWorldMatrix * bp[bone]).MultiplyPoint3x4(v) : (t[bone].localToWorldMatrix * bp[bone]).MultiplyVector(v);
                Vector3 r = One(w.boneIndex0) * w.weight0;
                if (w.weight1 > 0f) r += One(w.boneIndex1) * w.weight1;
                if (w.weight2 > 0f) r += One(w.boneIndex2) * w.weight2;
                if (w.weight3 > 0f) r += One(w.boneIndex3) * w.weight3;
                return r;
            }

            private int Bone(Transform t)
            {
                int i = bones.IndexOf(t);
                if (i >= 0) return i;
                bones.Add(t);
                return bones.Count - 1;
            }

            public void AddOutfit(Dictionary<string, Color> overrides)
            {
                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var m = smr.sharedMesh;
                    var v = m.vertices;
                    var n = m.normals;
                    var w = m.boneWeights;
                    var bp = m.bindposes;
                    var t = smr.bones;
                    var slots = smr.sharedMaterials;
                    for (int sub = 0; sub < m.subMeshCount; sub++)
                    {
                        string slot = slots[Mathf.Min(sub, slots.Length - 1)].name;
                        var key = overrides.Keys.FirstOrDefault(k => slot == k || slot.StartsWith(k + "."));
                        Color color = key != null ? overrides[key] : Tone(slots[Mathf.Min(sub, slots.Length - 1)]);
                        var cell = palette.Uv(color);
                        var map = new Dictionary<int, int>();
                        foreach (int index in m.GetTriangles(sub))
                        {
                            if (!map.TryGetValue(index, out int mapped))
                            {
                                mapped = verts.Count;
                                map[index] = mapped;
                                verts.Add(Skin(t, bp, w[index], v[index], true));
                                normals.Add(Skin(t, bp, w[index], n[index], false).normalized);
                                cells.Add(cell);
                                var src = w[index];
                                weights.Add(new BoneWeight
                                {
                                    boneIndex0 = Bone(t[src.boneIndex0]), weight0 = src.weight0,
                                    boneIndex1 = Bone(t[src.boneIndex1]), weight1 = src.weight1,
                                    boneIndex2 = Bone(t[src.boneIndex2]), weight2 = src.weight2,
                                    boneIndex3 = Bone(t[src.boneIndex3]), weight3 = src.weight3,
                                });
                            }
                            tris.Add(mapped);
                        }
                    }
                }
            }

            /// <summary>The kit's own flat colour, taken down a little: its colours are bright for this hotel's exposure.</summary>
            private static Color Tone(Material m)
            {
                Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.gray;
                float tone = m.name.StartsWith("Skin") ? 1.25f : 0.72f; // faces are what the player and the portrait look at
                return new Color(Mathf.Clamp01(c.r * tone), Mathf.Clamp01(c.g * tone), Mathf.Clamp01(c.b * tone));
            }

            public void Box(string bone, Vector3 offset, Vector3 size, Color c) => Shape(PrimitiveType.Cube, bone, offset, size, c);
            public void Sphere(string bone, Vector3 offset, Vector3 size, Color c) => Shape(PrimitiveType.Sphere, bone, offset, size, c);

            // These models rest facing -Z; humanoid clips then turn them to face their root's +Z.
            private static readonly Quaternion Facing = Quaternion.Euler(0f, 180f, 0f);

            /// <summary>A rigid accessory on one bone: offset and size in metres, +Z being where the character faces.</summary>
            private void Shape(PrimitiveType type, string boneName, Vector3 offset, Vector3 size, Color c)
            {
                var bone = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == boneName);
                if (bone == null) throw new KeyNotFoundException($"No bone {boneName} on {root.name}");
                var prim = GameObject.CreatePrimitive(type);
                var mesh = prim.GetComponent<MeshFilter>().sharedMesh;
                var v = mesh.vertices;
                var n = mesh.normals;
                var t = mesh.triangles;
                UnityEngine.Object.DestroyImmediate(prim);

                int b = Bone(bone);
                var cell = palette.Uv(c);
                int start = verts.Count;
                for (int i = 0; i < v.Length; i++)
                {
                    verts.Add(bone.position + Facing * (offset + Vector3.Scale(v[i], size)));
                    normals.Add(Facing * Vector3.Scale(n[i], new Vector3(1f / size.x, 1f / size.y, 1f / size.z)).normalized);
                    cells.Add(cell);
                    weights.Add(new BoneWeight { boneIndex0 = b, weight0 = 1f });
                }
                foreach (int i in t) tris.Add(start + i);
            }

            public void Finish(Material material, string name)
            {
                var toLocal = root.transform.worldToLocalMatrix;
                var mesh = new Mesh { name = name + "_Mesh", indexFormat = UnityEngine.Rendering.IndexFormat.UInt16 };
                if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(verts.Select(toLocal.MultiplyPoint3x4).ToList());
                mesh.SetNormals(normals.Select(x => toLocal.inverse.transpose.MultiplyVector(x).normalized).ToList());
                mesh.SetUVs(0, cells.Select(palette.Resolve).ToList());
                mesh.SetTriangles(tris, 0);
                mesh.boneWeights = weights.ToArray();
                mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * root.transform.localToWorldMatrix).ToArray();
                mesh.bounds = new Bounds(toLocal.MultiplyPoint3x4(Vector3.up * 1f), toLocal.MultiplyVector(new Vector3(2.4f, 2.6f, 2.4f)));
                mesh.UploadMeshData(false);

                string path = $"{Dir}/{name}_Mesh.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);

                foreach (var old in root.GetComponentsInChildren<SkinnedMeshRenderer>(true).ToList())
                    UnityEngine.Object.DestroyImmediate(old.gameObject);
                var go = new GameObject("Body");
                go.transform.SetParent(root.transform, false);
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.sharedMaterial = material;
                smr.bones = bones.ToArray();
                smr.rootBone = bones.FirstOrDefault(b => b.name == "Hips") ?? bones[0];
                smr.quality = SkinQuality.Bone4;
                smr.localBounds = new Bounds(smr.rootBone.InverseTransformPoint(Vector3.up * 1f), Vector3.one * 2.6f);
                smr.updateWhenOffscreen = false;
                smr.skinnedMotionVectors = false;
            }
        }
    }
}

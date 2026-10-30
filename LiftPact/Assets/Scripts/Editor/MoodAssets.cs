using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// Generates the mood grades (a 32³ colour LUT strip per state plus a Volume profile each), the tension profile and the
    /// particle materials. Grades only shift hue and contrast; brightness stays near neutral, so they can't break the
    /// lighting gate on their own.
    /// </summary>
    public static class MoodAssets
    {
        private const string Dir = "Assets/Art/Post";
        private const string MatDir = "Assets/Art/Materials/Generated";
        private const int Size = 32;

        public static (VolumeProfile blackout, VolumeProfile powered, VolumeProfile finale, VolumeProfile tension) Ensure()
        {
            Directory.CreateDirectory(Dir);
            var blackout = Profile("Mood_Blackout", Lut("LUT_Blackout", c => Grade(c, new Vector3(1.04f, 0.96f, 0.98f), new Vector3(0.03f, 0.02f, 0.05f), 1.05f, 0.95f)), 0.8f);
            var powered = Profile("Mood_Powered", Lut("LUT_Powered", c => Grade(c, new Vector3(1.03f, 1f, 0.92f), new Vector3(0.015f, 0.01f, 0f), 1.04f, 1.03f)), 0.8f);
            var finale = Profile("Mood_Finale", Lut("LUT_Finale", c => Grade(c, new Vector3(1.05f, 0.99f, 0.86f), new Vector3(0.01f, 0.01f, 0.03f), 1.1f, 0.82f)), 0.9f);

            var tension = AssetDatabase.LoadAssetAtPath<VolumeProfile>($"{Dir}/Mood_Tension.asset");
            if (tension == null)
            {
                tension = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(tension, $"{Dir}/Mood_Tension.asset");
            }
            if (!tension.TryGet<ChromaticAberration>(out var ca))
            {
                ca = tension.Add<ChromaticAberration>(true);
                AssetDatabase.AddObjectToAsset(ca, tension);
            }
            ca.intensity.Override(0.22f);
            EditorUtility.SetDirty(ca);
            EditorUtility.SetDirty(tension);
            AssetDatabase.SaveAssets();
            return (blackout, powered, finale, tension);
        }

        private static Color Grade(Color c, Vector3 gain, Vector3 lift, float contrast, float saturation)
        {
            float l = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
            Vector3 v = new Vector3(Mathf.Lerp(l, c.r, saturation), Mathf.Lerp(l, c.g, saturation), Mathf.Lerp(l, c.b, saturation));
            v = new Vector3((v.x - 0.5f) * contrast + 0.5f, (v.y - 0.5f) * contrast + 0.5f, (v.z - 0.5f) * contrast + 0.5f);
            v = Vector3.Scale(v, gain) + lift * (1f - l);
            return new Color(Mathf.Clamp01(v.x), Mathf.Clamp01(v.y), Mathf.Clamp01(v.z), 1f);
        }

        private static Texture2D Lut(string name, Func<Color, Color> grade)
        {
            string path = $"{Dir}/{name}.png";
            var tex = new Texture2D(Size * Size, Size, TextureFormat.RGB24, false, true);
            for (int b = 0; b < Size; b++)
                for (int g = 0; g < Size; g++)
                    for (int r = 0; r < Size; r++)
                        tex.SetPixel(b * Size + r, g, grade(new Color(r / (Size - 1f), g / (Size - 1f), b / (Size - 1f))));
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = false;
            imp.mipmapEnabled = false;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.filterMode = FilterMode.Bilinear;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.maxTextureSize = 2048;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static VolumeProfile Profile(string name, Texture2D lut, float contribution)
        {
            string path = $"{Dir}/{name}.asset";
            var p = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (p == null)
            {
                p = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(p, path);
            }
            if (!p.TryGet<ColorLookup>(out var look))
            {
                look = p.Add<ColorLookup>(true);
                AssetDatabase.AddObjectToAsset(look, p);
            }
            look.texture.Override(lut);
            look.contribution.Override(contribution);
            EditorUtility.SetDirty(look);
            EditorUtility.SetDirty(p);
            return p;
        }

        /// <summary>A Kenney mask as a particle material: additive for light (sparks, dust), alpha for smoke.</summary>
        public static Material ParticleMaterial(string mask, bool additive)
        {
            if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder("Assets/Art/Materials", "Generated");
            string path = $"{MatDir}/Vfx_{mask}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/ThirdParty/KenneyParticles/{mask}.png"));
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", additive ? 2f : 0f);
            m.SetFloat("_SrcBlend", (float)(additive ? BlendMode.One : BlendMode.SrcAlpha));
            m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            m.SetFloat("_ZWrite", 0f);
            m.renderQueue = (int)RenderQueue.Transparent;
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (additive) m.EnableKeyword("_BLENDMODE_ADD"); else m.DisableKeyword("_BLENDMODE_ADD");
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}

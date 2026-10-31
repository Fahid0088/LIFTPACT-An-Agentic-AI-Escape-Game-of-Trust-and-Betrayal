using System;
using System.IO;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;
using LiftPact.UI;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// Draws every UI sprite in code (brass frame, plaques, paper, leather, cork, dial, stamps, icons), so the game owns all of
    /// its interface art and there is no licence to track. Packed into one SpriteAtlas (04 §6). PNGs are rewritten only when
    /// their bytes change.
    /// </summary>
    public static class UiArt
    {
        private const string Dir = "Assets/UI/Sprites";
        private const string AtlasPath = "Assets/UI/UiAtlas.spriteatlas";

        public static void Build(UITheme t)
        {
            Directory.CreateDirectory(Dir);
            t.brassFrame = Make("BrassFrame", 96, 96, BrassFrame, 28);
            t.plaque = Make("Plaque", 96, 48, Plaque, 12);
            t.paper = Make("Paper", 256, 256, Paper, 0, true);
            t.leatherGrain = Make("Leather", 256, 256, Leather, 0, true);
            t.corkGrain = Make("Cork", 256, 256, Cork, 0, true);
            t.ruled = Make("Ruled", 32, 40, Ruled, 0, true);
            t.polaroid = Make("Polaroid", 64, 64, Polaroid, 14);
            t.dialFace = Make("DialFace", 256, 140, DialFace);
            t.needle = Make("Needle", 12, 100, Needle);
            t.stampRing = Make("StampRing", 96, 48, StampRing, 9);
            t.pin = Make("Pin", 32, 32, Pin);
            t.crosshair = Make("Crosshair", 16, 16, Crosshair);
            t.iconCheck = Icon("IconCheck", c => { c.Capsule(12, 32, 26, 16, 5); c.Capsule(26, 16, 52, 48, 5); });
            t.iconCross = Icon("IconCross", c => { c.Capsule(14, 14, 50, 50, 5); c.Capsule(14, 50, 50, 14, 5); });
            t.iconHourglass = Icon("IconHourglass", c =>
            {
                c.Capsule(14, 8, 50, 8, 4); c.Capsule(14, 56, 50, 56, 4);
                c.Capsule(18, 54, 46, 10, 3.5f); c.Capsule(46, 54, 18, 10, 3.5f);
                c.Capsule(26, 12, 38, 12, 3f);
            });
            t.iconActive = Icon("IconActive", c => c.Ring(32, 32, 22, 4.5f));
            t.iconWaiting = Icon("IconWaiting", c => { c.Ring(32, 32, 24, 4f); c.Capsule(32, 32, 32, 48, 3.5f); c.Capsule(32, 32, 44, 26, 3.5f); });
            t.iconEvidence = Icon("IconEvidence", c => { c.Ring(26, 38, 16, 4.5f); c.Capsule(38, 26, 54, 10, 5f); });
            t.iconKey = Icon("IconKey", c => { c.Ring(18, 44, 11, 4.5f); c.Capsule(26, 36, 52, 10, 4f); c.Capsule(44, 18, 52, 26, 3.5f); c.Capsule(36, 26, 42, 32, 3.5f); });
            t.iconTalk = Icon("IconTalk", c => { c.Box(32, 38, 24, 16, 8); c.Capsule(20, 26, 12, 8, 4.5f); c.Capsule(30, 26, 12, 8, 4.5f); });
            t.iconPact = Icon("IconPact", c => { c.Ring(32, 32, 25, 4f); c.Capsule(20, 32, 29, 22, 3.5f); c.Capsule(29, 22, 45, 42, 3.5f); });
            t.iconLedger = Icon("IconLedger", c => { c.Box(32, 32, 22, 26, 3); c.Clear(c2 => c2.Box(34, 32, 15, 20, 1)); c.Capsule(26, 40, 44, 40, 2.5f); c.Capsule(26, 30, 44, 30, 2.5f); c.Capsule(26, 20, 38, 20, 2.5f); });
            t.iconDossier = Icon("IconDossier", c => { c.Disc(32, 44, 12); c.Box(32, 15, 20, 10, 9); });
            t.iconBoard = Icon("IconBoard", c =>
            {
                c.Box(32, 32, 26, 22, 2);
                c.Clear(c2 => c2.Box(32, 32, 21, 17, 1));
                c.Disc(20, 42, 4.5f); c.Disc(44, 38, 4.5f); c.Disc(28, 22, 4.5f);
                c.Capsule(20, 42, 44, 38, 1.5f); c.Capsule(44, 38, 28, 22, 1.5f);
            });
            t.iconTorch = Icon("IconTorch", c => { c.Capsule(10, 32, 28, 32, 7); c.Box(33, 32, 5, 11, 1); c.Capsule(44, 32, 56, 32, 2.5f); c.Capsule(42, 44, 53, 52, 2.5f); c.Capsule(42, 20, 53, 12, 2.5f); });
            t.iconMove = Icon("IconMove", c =>
            {
                c.Capsule(32, 10, 32, 54, 3.5f); c.Capsule(10, 32, 54, 32, 3.5f);
                c.Capsule(32, 56, 24, 46, 3.5f); c.Capsule(32, 56, 40, 46, 3.5f);
                c.Capsule(32, 8, 24, 18, 3.5f); c.Capsule(32, 8, 40, 18, 3.5f);
                c.Capsule(8, 32, 18, 24, 3.5f); c.Capsule(8, 32, 18, 40, 3.5f);
                c.Capsule(56, 32, 46, 24, 3.5f); c.Capsule(56, 32, 46, 40, 3.5f);
            });
            t.iconMouse = Icon("IconMouse", c => { c.Box(32, 32, 17, 25, 14); c.Clear(c2 => c2.Box(32, 32, 13, 21, 10)); c.Capsule(32, 36, 32, 46, 3f); });
            t.iconVote = Icon("IconVote", c => { c.Box(32, 32, 24, 24, 3); c.Clear(c2 => c2.Box(32, 32, 19, 19, 1)); c.Capsule(21, 32, 29, 23, 3.5f); c.Capsule(29, 23, 44, 42, 3.5f); });
            t.iconDoor = Icon("IconDoor", c => { c.Box(32, 32, 18, 27, 2); c.Clear(c2 => c2.Box(32, 32, 13, 22, 0)); c.Disc(40, 30, 3.5f); });
            AssetDatabase.SaveAssets();
            EnsureAtlas();
        }

        // ------------------------------------------------------------------ the pictures

        private static void BrassFrame(Canvas c)
        {
            Color outer = new Color(0.82f, 0.66f, 0.2f), inner = new Color(0.62f, 0.47f, 0.13f), glow = new Color(0.96f, 0.84f, 0.42f);
            // Two lines round the edge, and stepped ziggurat corners.
            c.Outline(0, 0, 96, 96, 4, outer);
            c.Outline(1, 1, 94, 94, 1, glow);
            c.Outline(8, 8, 80, 80, 2, inner);
            foreach (var (fx, fy) in new[] { (false, false), (true, false), (false, true), (true, true) })
                foreach (var (x, y, w, h) in new[] { (0, 0, 24, 8), (0, 8, 16, 8), (0, 16, 8, 8) })
                    c.Fill(fx ? 96 - x - w : x, fy ? 96 - y - h : y, w, h, outer);
        }

        /// <summary>Near-white, so one plaque can be tinted to brass, oxblood, emerald or midnight.</summary>
        private static void Plaque(Canvas c)
        {
            c.Fill(0, 0, 96, 48, new Color(0.93f, 0.93f, 0.93f));
            c.Fill(0, 44, 96, 4, Color.white);
            c.Fill(0, 0, 96, 4, new Color(0.7f, 0.7f, 0.7f));
            c.Outline(4, 4, 88, 40, 1, new Color(0.72f, 0.72f, 0.72f));
            foreach (var (x, y) in new[] { (0, 0), (92, 0), (0, 44), (92, 44) }) c.Fill(x, y, 4, 4, Color.clear, true);
            foreach (var (x, y) in new[] { (2, 2), (90, 2), (2, 44), (90, 44) }) c.Fill(x, y, 4, 2, new Color(0.8f, 0.8f, 0.8f));
        }

        private static float Wave(float x, float y, int size, int[] freq, float[] phase)
        {
            float v = 0f;
            for (int i = 0; i + 1 < freq.Length; i += 2)
                v += Mathf.Sin((x * freq[i] + y * freq[i + 1]) * 2f * Mathf.PI / size + phase[i]) / (1 + i / 2);
            return v;
        }

        private static (int[], float[]) Waves(int seed, int count, int maxFreq)
        {
            var rng = new System.Random(seed);
            var f = new int[count * 2];
            var p = new float[count * 2];
            for (int i = 0; i < f.Length; i++)
            {
                f[i] = rng.Next(-maxFreq, maxFreq + 1);
                p[i] = (float)rng.NextDouble() * 6.28f;
            }
            return (f, p);
        }

        /// <summary>Barely-there fibres; it tiles, and is tinted cream. Body text sits on it, so it must stay flat.</summary>
        private static void Paper(Canvas c)
        {
            var (f, p) = Waves(11, 10, 14);
            var rng = new System.Random(12);
            for (int y = 0; y < c.H; y++)
                for (int x = 0; x < c.W; x++)
                {
                    float v = 0.985f + 0.008f * Wave(x, y, 256, f, p) + (float)(rng.NextDouble() - 0.5) * 0.012f;
                    c.Set(x, y, new Color(v, v, v));
                }
        }

        private static void Leather(Canvas c)
        {
            var (f, p) = Waves(21, 14, 40);
            var rng = new System.Random(22);
            for (int y = 0; y < c.H; y++)
                for (int x = 0; x < c.W; x++)
                {
                    float grain = Mathf.Abs(Wave(x, y, 256, f, p));
                    float v = 0.72f + 0.16f * Mathf.Clamp01(grain) + (float)(rng.NextDouble() - 0.5) * 0.04f;
                    c.Set(x, y, new Color(v, v, v));
                }
        }

        private static void Cork(Canvas c)
        {
            var (f, p) = Waves(31, 8, 10);
            var rng = new System.Random(32);
            for (int y = 0; y < c.H; y++)
                for (int x = 0; x < c.W; x++)
                {
                    float v = 0.9f + 0.025f * Wave(x, y, 256, f, p);
                    c.Set(x, y, new Color(v, v, v));
                }
            for (int i = 0; i < 1500; i++)
            {
                int x = rng.Next(256), y = rng.Next(256), r = rng.Next(1, 3);
                float v = rng.NextDouble() < 0.6 ? 0.78f + (float)rng.NextDouble() * 0.08f : 0.98f;
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                        if (dx * dx + dy * dy <= r * r) c.Set((x + dx + 256) % 256, (y + dy + 256) % 256, new Color(v, v, v));
            }
        }

        private static void Ruled(Canvas c)
        {
            c.Fill(0, 0, 32, 40, new Color(1f, 1f, 1f, 0f));
            c.Fill(0, 0, 32, 2, new Color(0.25f, 0.33f, 0.62f, 0.3f));
        }

        private static void Polaroid(Canvas c)
        {
            c.Fill(0, 0, 64, 64, new Color(0f, 0f, 0f, 0.28f));
            c.Fill(1, 2, 62, 61, new Color(0.97f, 0.96f, 0.92f));
        }

        private static void DialFace(Canvas c)
        {
            const float cx = 128f, cy = 16f;
            Color body = new Color(0.07f, 0.08f, 0.11f), rim = new Color(0.82f, 0.66f, 0.2f), tick = new Color(0.93f, 0.89f, 0.8f);
            c.Shape((x, y) => Mathf.Max(Sdf.Disc(x, y, cx, cy, 120f), 8f - y), body);
            c.Shape((x, y) => Mathf.Max(Mathf.Abs(Sdf.Disc(x, y, cx, cy, 118f)) - 4f, 8f - y), rim);
            c.Fill(6, 4, 244, 5, rim);
            for (int i = 0; i <= 12; i++)
            {
                float a = Mathf.Lerp(-80f, 80f, i / 12f) * Mathf.Deg2Rad;
                float inner = i % 3 == 0 ? 92f : 100f;
                float ax = cx + Mathf.Sin(a) * inner, ay = cy + Mathf.Cos(a) * inner;
                float bx = cx + Mathf.Sin(a) * 110f, by = cy + Mathf.Cos(a) * 110f;
                c.Shape((x, y) => Sdf.Capsule(x, y, ax, ay, bx, by, i % 3 == 0 ? 2f : 1.2f), tick);
            }
        }

        private static void Needle(Canvas c)
        {
            c.Shape((x, y) => Mathf.Abs(x - 6f) - Mathf.Lerp(5f, 0.6f, y / 100f), new Color(0.96f, 0.84f, 0.42f));
        }

        /// <summary>A double rubber-stamp border with worn ink. Tinted; the word goes on top.</summary>
        private static void StampRing(Canvas c)
        {
            var rng = new System.Random(41);
            c.Shape((x, y) => Mathf.Abs(Sdf.Box(x, y, 48f, 24f, 44.5f, 20.5f, 4f)) - 1.6f, Color.white);
            for (int i = 0; i < 160; i++)
            {
                int x = rng.Next(c.W), y = rng.Next(c.H);
                var p = c.Get(x, y);
                c.Set(x, y, new Color(p.r, p.g, p.b, p.a * 0.25f));
            }
        }

        private static void Pin(Canvas c)
        {
            c.Disc2(16, 14, 11, new Color(0f, 0f, 0f, 0.35f));
            c.Disc2(16, 17, 11, new Color(0.62f, 0.09f, 0.11f));
            c.Disc2(16, 18, 9, new Color(0.8f, 0.15f, 0.17f));
            c.Disc2(13, 21, 3, new Color(1f, 0.72f, 0.72f));
        }

        private static void Crosshair(Canvas c)
        {
            c.Disc2(8, 8, 5f, new Color(0f, 0f, 0f, 0.6f));
            c.Disc2(8, 8, 3f, Color.white);
        }

        // ------------------------------------------------------------------ drawing

        private static class Sdf
        {
            public static float Disc(float x, float y, float cx, float cy, float r) => Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r;

            public static float Capsule(float x, float y, float ax, float ay, float bx, float by, float r)
            {
                float px = x - ax, py = y - ay, dx = bx - ax, dy = by - ay;
                float h = Mathf.Clamp01((px * dx + py * dy) / Mathf.Max(0.0001f, dx * dx + dy * dy));
                float qx = px - dx * h, qy = py - dy * h;
                return Mathf.Sqrt(qx * qx + qy * qy) - r;
            }

            public static float Box(float x, float y, float cx, float cy, float hx, float hy, float r)
            {
                float qx = Mathf.Abs(x - cx) - hx + r, qy = Mathf.Abs(y - cy) - hy + r;
                return Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
            }
        }

        private class Canvas
        {
            public readonly int W, H;
            private readonly Color[] px;
            private Func<float, float, float> eraser;
            private bool erasing;

            public Canvas(int w, int h)
            {
                W = w; H = h;
                px = new Color[w * h];
                Array.Fill(px, new Color(1f, 1f, 1f, 0f));
            }

            public Color[] Pixels => px;
            public Color Get(int x, int y) => px[y * W + x];
            public void Set(int x, int y, Color c) => px[y * W + x] = c;

            public void Fill(int x, int y, int w, int h, Color c, bool replace = false)
            {
                for (int j = Mathf.Max(0, y); j < Mathf.Min(H, y + h); j++)
                    for (int i = Mathf.Max(0, x); i < Mathf.Min(W, x + w); i++)
                        px[j * W + i] = replace || c.a >= 1f ? c : Over(px[j * W + i], c, c.a);
            }

            public void Outline(int x, int y, int w, int h, int t, Color c)
            {
                Fill(x, y, w, t, c);
                Fill(x, y + h - t, w, t, c);
                Fill(x, y, t, h, c);
                Fill(x + w - t, y, t, h, c);
            }

            public void Shape(Func<float, float, float> sdf, Color c)
            {
                for (int j = 0; j < H; j++)
                    for (int i = 0; i < W; i++)
                    {
                        float a = Mathf.Clamp01(0.5f - sdf(i + 0.5f, j + 0.5f));
                        if (a <= 0f) continue;
                        if (erasing) { var p = px[j * W + i]; px[j * W + i] = new Color(p.r, p.g, p.b, p.a * (1f - a)); }
                        else px[j * W + i] = Over(px[j * W + i], c, a * c.a);
                    }
            }

            private static Color Over(Color under, Color c, float a)
            {
                float outA = a + under.a * (1f - a);
                if (outA <= 0f) return new Color(c.r, c.g, c.b, 0f);
                return new Color((c.r * a + under.r * under.a * (1f - a)) / outA,
                                 (c.g * a + under.g * under.a * (1f - a)) / outA,
                                 (c.b * a + under.b * under.a * (1f - a)) / outA, outA);
            }

            // White icon shapes.
            public void Disc(float x, float y, float r) => Shape((a, b) => Sdf.Disc(a, b, x, y, r), Color.white);
            public void Disc2(float x, float y, float r, Color c) => Shape((a, b) => Sdf.Disc(a, b, x, y, r), c);
            public void Ring(float x, float y, float r, float t) => Shape((a, b) => Mathf.Abs(Sdf.Disc(a, b, x, y, r)) - t, Color.white);
            public void Capsule(float ax, float ay, float bx, float by, float r) => Shape((a, b) => Sdf.Capsule(a, b, ax, ay, bx, by, r), Color.white);
            public void Box(float x, float y, float hx, float hy, float r) => Shape((a, b) => Sdf.Box(a, b, x, y, hx, hy, r), Color.white);

            /// <summary>Whatever the action draws is cut out instead.</summary>
            public void Clear(Action<Canvas> shapes)
            {
                erasing = true;
                shapes(this);
                erasing = false;
            }
        }

        // ------------------------------------------------------------------ assets

        private static Sprite Icon(string name, Action<Canvas> draw) => Make(name, 64, 64, draw);

        private static Sprite Make(string name, int w, int h, Action<Canvas> draw, int border = 0, bool tile = false)
        {
            var canvas = new Canvas(w, h);
            draw(canvas);
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels(canvas.Pixels);
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);

            string path = $"{Dir}/{name}.png";
            bool changed = !File.Exists(path) || !png.AsSpan().SequenceEqual(File.ReadAllBytes(path));
            if (changed)
            {
                File.WriteAllBytes(path, png);
                AssetDatabase.ImportAsset(path);
            }
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            var border4 = new Vector4(border, border, border, border);
            if (importer.textureType != TextureImporterType.Sprite || importer.spriteBorder != border4 || importer.mipmapEnabled ||
                importer.textureCompression != TextureImporterCompression.Uncompressed)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spriteBorder = border4;
                importer.spritePixelsPerUnit = 100f;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.filterMode = FilterMode.Bilinear;
                importer.wrapMode = tile ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static void EnsureAtlas()
        {
            if (AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AtlasPath) != null) return;
            var atlas = new SpriteAtlas();
            atlas.SetPackingSettings(new SpriteAtlasPackingSettings { enableRotation = false, enableTightPacking = false, padding = 4 });
            atlas.SetTextureSettings(new SpriteAtlasTextureSettings { readable = false, generateMipMaps = false, sRGB = true, filterMode = FilterMode.Bilinear });
            atlas.Add(new UnityEngine.Object[] { AssetDatabase.LoadAssetAtPath<DefaultAsset>(Dir) });
            AssetDatabase.CreateAsset(atlas, AtlasPath);
            AssetDatabase.SaveAssets();
        }
    }
}

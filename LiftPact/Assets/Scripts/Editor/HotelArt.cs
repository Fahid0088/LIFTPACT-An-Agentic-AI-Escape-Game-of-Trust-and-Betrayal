using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using LiftPact.World;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// The art pass over the greybox (MasterPrompts/04): world-scale textures, kit furniture, trim, deco details, decals and
    /// the LIFT neon. It runs AFTER the NavMesh bake and adds no colliders, so layout, colliders, room zones, POIs and
    /// the NavMesh stay exactly the greybox's. A greybox box replaced by a kit prop keeps its collider and only hides its
    /// renderer. Skip the pass (LiftPact ▸ Build Greybox Hotel Scene (no art)) and the plain greybox is still there.
    /// </summary>
    public static class HotelArt
    {
        private const string Furniture = "Assets/ThirdParty/KenneyFurniture/";
        private const string Particles = "Assets/ThirdParty/KenneyParticles/";
        private const string PolyHaven = "Assets/ThirdParty/PolyHaven/";
        private const string Generated = "Assets/Art/Materials/Generated/";

        private static Transform art;
        private static readonly Dictionary<string, Mesh> boxes = new Dictionary<string, Mesh>();

        // ================================================================== textures

        /// <summary>Adds a Poly Haven colour + normal map to a material; the mesh UVs are in metres, so tileMeters sets the scale.</summary>
        public static void Texture(Material m, string set, float tileMeters, float normalScale = 0.6f)
        {
            var color = AssetDatabase.LoadAssetAtPath<Texture2D>($"{PolyHaven}{set}_diff_1k.jpg")
                        ?? AssetDatabase.LoadAssetAtPath<Texture2D>($"{PolyHaven}{set}_diffuse_1k.jpg")
                        ?? AssetDatabase.LoadAssetAtPath<Texture2D>($"{PolyHaven}{set}_col_1_1k.jpg");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>($"{PolyHaven}{set}_nor_gl_1k.jpg");
            if (color == null) { Debug.LogWarning($"[LIFTPACT] missing texture set {set}"); return; }
            m.SetTexture("_BaseMap", color);
            m.SetTextureScale("_BaseMap", Vector2.one / tileMeters);
            if (normal != null)
            {
                m.SetTexture("_BumpMap", normal);
                m.SetFloat("_BumpScale", normalScale);
                m.EnableKeyword("_NORMALMAP");
            }
            EditorUtility.SetDirty(m);
        }

        /// <summary>Gives every box under root UVs in metres, so a texture keeps its scale on any wall or floor size.</summary>
        public static void RetileBoxes(Transform root)
        {
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.sharedMesh.name != "Cube") continue;
                mf.sharedMesh = BoxMesh(mf.transform.lossyScale);
            }
        }

        private static Mesh BoxMesh(Vector3 size)
        {
            size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
            string key = $"{size.x:0.00}_{size.y:0.00}_{size.z:0.00}";
            if (boxes.TryGetValue(key, out var existing)) return existing;

            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tangents = new List<Vector4>();
            var tris = new List<int>();
            var faces = new List<Vector2>();
            void Face(Vector3 n, Vector3 u, Vector3 v, float su, float sv)
            {
                faces.Add(new Vector2(su, sv));
                int b = verts.Count;
                Vector3 c = n * 0.5f;
                verts.Add(c - u * 0.5f - v * 0.5f); uvs.Add(new Vector2(0f, 0f));
                verts.Add(c + u * 0.5f - v * 0.5f); uvs.Add(new Vector2(su, 0f));
                verts.Add(c + u * 0.5f + v * 0.5f); uvs.Add(new Vector2(su, sv));
                verts.Add(c - u * 0.5f + v * 0.5f); uvs.Add(new Vector2(0f, sv));
                for (int i = 0; i < 4; i++) { normals.Add(n); tangents.Add(new Vector4(u.x, u.y, u.z, 1f)); }
                tris.AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });
            }
            Face(Vector3.forward, Vector3.left, Vector3.up, size.x, size.y);
            Face(Vector3.back, Vector3.right, Vector3.up, size.x, size.y);
            Face(Vector3.right, Vector3.forward, Vector3.up, size.z, size.y);
            Face(Vector3.left, Vector3.back, Vector3.up, size.z, size.y);
            Face(Vector3.up, Vector3.right, Vector3.forward, size.x, size.z);
            Face(Vector3.down, Vector3.right, Vector3.back, size.x, size.z);

            var mesh = new Mesh { name = "Box_" + key };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetTangents(tangents);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, LightmapUvs(faces));
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            boxes[key] = mesh;
            return mesh;
        }

        /// <summary>Shelf-packs the faces (sizes in metres) into the unit square, keeping their proportions, with padding.</summary>
        private static List<Vector2> LightmapUvs(List<Vector2> faces)
        {
            const float pad = 0.25f; // metres, about two texels at the bake's resolution
            float area = faces.Sum(f => (f.x + pad) * (f.y + pad));
            float shelfWidth = Mathf.Max(Mathf.Sqrt(area) * 1.1f, faces.Max(f => f.x) + pad);
            var origins = new Vector2[faces.Count];
            float x = pad, y = pad, rowHeight = 0f, extent = 0f;
            foreach (int i in Enumerable.Range(0, faces.Count).OrderByDescending(i => faces[i].y))
            {
                if (x + faces[i].x + pad > shelfWidth)
                {
                    x = pad;
                    y += rowHeight + pad;
                    rowHeight = 0f;
                }
                origins[i] = new Vector2(x, y);
                x += faces[i].x + pad;
                rowHeight = Mathf.Max(rowHeight, faces[i].y);
                extent = Mathf.Max(extent, x);
            }
            extent = Mathf.Max(extent, y + rowHeight + pad);

            var uv2 = new List<Vector2>();
            for (int i = 0; i < faces.Count; i++)
            {
                var o = origins[i];
                var f = faces[i];
                uv2.Add(o / extent);
                uv2.Add(new Vector2(o.x + f.x, o.y) / extent);
                uv2.Add(new Vector2(o.x + f.x, o.y + f.y) / extent);
                uv2.Add(new Vector2(o.x, o.y + f.y) / extent);
            }
            return uv2;
        }

        // ================================================================== the pass

        public static void Build(float wallHeight, Material brass, Material darkWood, Material metal, Material fabric, Material wood, Material paper, Material screen)
        {
            boxes.Clear();
            art = new GameObject("Art").transform;
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/ThirdParty/PolyHaven" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is TextureImporter t && t.anisoLevel != 8) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { Furniture.TrimEnd('/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is ModelImporter { isReadable: false }) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }

            RetileBoxes(GameObject.Find("Geometry").transform);
            RetileBoxes(GameObject.Find("Props").transform);
            RetileBoxes(GameObject.Find("Doors").transform);
            RetileBoxes(GameObject.Find("RepairStations").transform);
            RetileBoxes(GameObject.Find("Elevator").transform);

            WallTrim(wallHeight, darkWood, brass);
            Fixtures(brass);
            Lobby(brass, darkWood, metal);
            Generator(brass, metal, wood);
            Storage(metal);
            Security(metal, screen);
            Lounge(darkWood, paper);
            ElevatorDeco(darkWood);
            Neon();
        }

        /// <summary>Skirting and a brass dado + crown rail around every full-height wall: the cheapest way to say "art deco".</summary>
        private static void WallTrim(float h, Material darkWood, Material brass)
        {
            var parent = Group("Trim");
            foreach (Transform wall in GameObject.Find("Geometry").transform)
            {
                if (!wall.name.StartsWith("Wall_") && !wall.name.StartsWith("Elevator_Wall")) continue;
                if (wall.name.Contains("Lintel")) continue;
                var s = wall.localScale;
                var p = wall.position;
                Strip(parent, "Skirt", new Vector3(p.x, 0.09f, p.z), new Vector3(s.x + 0.01f, 0.18f, s.z + 0.03f), s, darkWood);
                Strip(parent, "Dado", new Vector3(p.x, 1.02f, p.z), new Vector3(s.x + 0.01f, 0.035f, s.z + 0.02f), s, brass);
                Strip(parent, "Crown", new Vector3(p.x, h - 0.12f, p.z), new Vector3(s.x + 0.01f, 0.05f, s.z + 0.02f), s, brass);
            }
        }

        private static void Strip(Transform parent, string name, Vector3 pos, Vector3 size, Vector3 wallScale, Material m) =>
            Box(parent, name, pos, size, m);

        /// <summary>A brass frame around each ceiling panel. (The kit's ceiling lamp hangs a metre down: too low for these rooms.)</summary>
        private static void Fixtures(Material brass)
        {
            var g = Group("Fixtures");
            foreach (var r in GameObject.Find("Props").GetComponentsInChildren<MeshRenderer>(true).Where(x => x.name.EndsWith("_Fixture")).ToList())
            {
                Box(g, r.name + "_Frame", r.transform.position + Vector3.up * 0.015f, new Vector3(0.64f, 0.05f, 0.64f), brass);
            }
        }

        // ------------------------------------------------------------------ rooms

        private static void Lobby(Material brass, Material darkWood, Material metal)
        {
            var g = Group("Lobby");
            Prop(g, "rugRectangle", new Vector3(0f, 0.005f, -1.5f), 0f, fitWidth: 6f, cloth: new Color(0.42f, 0.27f, 0.07f));
            Prop(g, "pottedPlant", new Vector3(-6.3f, 0f, 5.2f), 0f, fitHeight: 1.4f);
            Prop(g, "pottedPlant", new Vector3(6.3f, 0f, 5.2f), 90f, fitHeight: 1.4f);
            Prop(g, "pottedPlant", new Vector3(6.3f, 0f, -5.2f), 200f, fitHeight: 1.4f);
            Prop(g, "coatRackStanding", new Vector3(-6.4f, 0f, -5.3f), 30f, fitHeight: 1.8f);
            Prop(g, "bookcaseOpen", new Vector3(-4.2f, 0f, -5.72f), 0f, fitHeight: 2.1f);
            Prop(g, "lampRoundTable", new Vector3(-5.3f, 1.145f, -4f), 0f, fitHeight: 0.5f);
            Prop(g, "books", new Vector3(-3.3f, 1.145f, -4.1f), 40f, fitHeight: 0.12f);
            // The reception bell.
            Cylinder(g, "Bell_Base", new Vector3(-3.9f, 1.155f, -3.8f), new Vector3(0.14f, 0.01f, 0.14f), brass);
            Sphere(g, "Bell", new Vector3(-3.9f, 1.2f, -3.8f), new Vector3(0.11f, 0.09f, 0.11f), brass);

            Hide("Bench");
            Prop(g, "benchCushion", new Vector3(4.6f, 0f, -1f), 90f, fitWidth: 2.2f);
            Prop(g, "sideTable", new Vector3(4.6f, 0f, 1f), 0f, fitHeight: 0.5f);
            Prop(g, "radio", new Vector3(4.6f, 0.5f, 1f), 200f, fitHeight: 0.22f);

            // Sconces either side of the elevator and on the long walls.
            foreach (var (x, z, yaw) in new[] { (-2.6f, 5.9f, 0f), (-5f, 5.9f, 0f), (5f, 5.9f, 0f), (-5f, -5.9f, 180f), (5f, -5.9f, 180f), (0f, -5.9f, 180f) })
                Prop(g, "lampWall", new Vector3(x, 1.7f, z), yaw, fitHeight: 0.42f);
            // Pillars: brass collars.
            foreach (float x in new[] { -3.5f, 3.5f })
                foreach (float y in new[] { 0.1f, 1.02f, 2.88f })
                    Box(g, "PillarCollar", new Vector3(x, y, 1.5f), new Vector3(0.56f, y < 0.5f ? 0.2f : 0.05f, 0.56f), y < 0.5f ? darkWood : brass);
        }

        private static void Generator(Material brass, Material metal, Material wood)
        {
            var g = Group("Generator");
            // Machinery around the generator block.
            Box(g, "Gen_Rib", new Vector3(-13f, 1.1f, 3.98f), new Vector3(1.9f, 0.07f, 0.05f), metal);
            Box(g, "Gen_Rib", new Vector3(-13f, 0.8f, 3.98f), new Vector3(1.9f, 0.07f, 0.05f), metal);
            Box(g, "Gen_Rib", new Vector3(-13f, 0.5f, 3.98f), new Vector3(1.9f, 0.07f, 0.05f), metal);
            foreach (float x in new[] { -13.5f, -12.5f })
            {
                var dial = Cylinder(g, "Gen_Gauge", new Vector3(x, 1.3f, 3.97f), new Vector3(0.28f, 0.015f, 0.28f), brass);
                dial.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            }
            var wheel = Cylinder(g, "Gen_Flywheel", new Vector3(-11.95f, 0.75f, 4.6f), new Vector3(0.9f, 0.05f, 0.9f), metal);
            wheel.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            var duct = Cylinder(g, "Gen_Duct", new Vector3(-13f, 2.25f, 4.6f), new Vector3(0.32f, 0.72f, 0.32f), metal);
            duct.transform.rotation = Quaternion.identity;
            var pipe = Cylinder(g, "Pipe_Run", new Vector3(-12f, 2.75f, 5.6f), new Vector3(0.14f, 3f, 0.14f), metal);
            pipe.transform.rotation = Quaternion.Euler(0f, 0f, 90f);

            Prop(g, "cardboardBoxClosed", new Vector3(-9.4f, 0f, 0.6f), 15f, fitHeight: 0.45f);
            Prop(g, "trashcan", new Vector3(-7.8f, 0f, 5.4f), 0f, fitHeight: 0.6f);
            Prop(g, "chair", new Vector3(-9.2f, 0f, 4.3f), 200f, fitHeight: 0.85f);
            Decal(g, "Scorch", "scorch_01", new Vector3(-12.2f, 0.012f, 3.4f), Vector3.up, 1.5f, new Color(0f, 0f, 0f, 0.8f));
            Decal(g, "Oil", "dirt_01", new Vector3(-13.9f, 0.012f, 3f), Vector3.up, 1.2f, new Color(0f, 0f, 0f, 0.7f));
            Decal(g, "ScorchWall", "scorch_03", new Vector3(-14.7f, 1.1f, 3.6f), Vector3.right, 1.3f, new Color(0f, 0f, 0f, 0.65f));
        }

        private static void Storage(Material metal)
        {
            var g = Group("Storage");
            Prop(g, "cardboardBoxClosed", new Vector3(-14.4f, 0.425f, -1.3f), 90f, fitHeight: 0.3f);
            Prop(g, "cardboardBoxOpen", new Vector3(-14.4f, 1.025f, -2.3f), 80f, fitHeight: 0.3f);
            Prop(g, "cardboardBoxClosed", new Vector3(-14.4f, 1.625f, -1.7f), 95f, fitHeight: 0.3f);
            Prop(g, "cardboardBoxOpen", new Vector3(-14.4f, 1.025f, -3.8f), 90f, fitHeight: 0.3f);
            Prop(g, "cardboardBoxClosed", new Vector3(-14.4f, 1.625f, -4.4f), 85f, fitHeight: 0.3f);
            Prop(g, "cardboardBoxClosed", new Vector3(-8.1f, 0f, -4.2f), 30f, fitHeight: 0.5f);
            Prop(g, "cardboardBoxOpen", new Vector3(-10.3f, 0f, -5.4f), 10f, fitHeight: 0.45f);
            Prop(g, "trashcan", new Vector3(-7.8f, 0f, -0.6f), 0f, fitHeight: 0.6f);
            // Hazard-orange accent (04 §1: Storage is grey + hazard orange).
            var hazard = Generated_Mat("Hazard", new Color(0.85f, 0.42f, 0.06f), 0.2f);
            Box(g, "HazardStripe", new Vector3(-7.92f, 0.012f, -3f), new Vector3(0.14f, 0.012f, 2f), hazard);
            Box(g, "HazardStripe", new Vector3(-14.9f, 1.6f, -3f), new Vector3(0.02f, 0.14f, 5.7f), hazard);
            Decal(g, "Footprint", "circle_05", new Vector3(-9.8f, 0.012f, -2.6f), Vector3.up, 0.17f, new Color(0f, 0f, 0f, 0.55f));
            Decal(g, "Footprint", "circle_05", new Vector3(-10.25f, 0.012f, -3.05f), Vector3.up, 0.17f, new Color(0f, 0f, 0f, 0.55f));
            Decal(g, "Footprint", "circle_05", new Vector3(-10.55f, 0.012f, -3.6f), Vector3.up, 0.17f, new Color(0f, 0f, 0f, 0.5f));
            Decal(g, "Footprint", "circle_05", new Vector3(-11f, 0.012f, -4.05f), Vector3.up, 0.17f, new Color(0f, 0f, 0f, 0.45f));
            Decal(g, "Stain", "dirt_03", new Vector3(-12.5f, 0.012f, -1.4f), Vector3.up, 1.4f, new Color(0f, 0f, 0f, 0.6f));
        }

        private static void Security(Material metal, Material screen)
        {
            var g = Group("Security");
            Prop(g, "chairDesk", new Vector3(12.5f, 0f, 4.1f), 20f, fitHeight: 1f);
            Prop(g, "chairDesk", new Vector3(10.9f, 0f, 3.9f), 330f, fitHeight: 1f);
            Prop(g, "computerKeyboard", new Vector3(11.6f, 0.8f, 5.05f), 180f, fitWidth: 0.42f);
            Prop(g, "trashcan", new Vector3(14.4f, 0f, 3.6f), 0f, fitHeight: 0.55f);
            // The monitor wall: a second row and brass-less steel frames, blue glow (Security's accent).
            var glow = Generated_Mat("Screen_Blue", new Color(0.03f, 0.08f, 0.12f), 0.85f, new Color(0.08f, 0.34f, 0.55f));
            for (int m = 0; m < 3; m++)
                Box(g, "Monitor_Top", new Vector3(10.6f + m * 0.75f, 2.58f, 5.86f), new Vector3(0.65f, 0.42f, 0.06f), glow);
            Box(g, "MonitorFrame", new Vector3(11.35f, 2.34f, 5.9f), new Vector3(2.5f, 1.1f, 0.04f), metal);
            Box(g, "Filing", new Vector3(8f, 0.55f, 5.6f), new Vector3(0.7f, 1.1f, 0.5f), metal);
            Decal(g, "Scuff", "dirt_01", new Vector3(12.4f, 0.012f, 3.4f), Vector3.up, 1.3f, new Color(0f, 0f, 0f, 0.4f));
        }

        private static void Lounge(Material darkWood, Material paper)
        {
            var g = Group("Lounge");
            Hide("Sofa_Seat");
            Hide("Sofa_Back");
            Hide("Coffee_Table");
            Hide("Fallen_Chair");
            Prop(g, "rugRound", new Vector3(12.2f, 0.005f, -3f), 0f, fitWidth: 3.4f, cloth: new Color(0.2f, 0.09f, 0.27f));
            Prop(g, "loungeSofaLong", new Vector3(13.85f, 0f, -3f), 270f, fitWidth: 2.7f, cloth: new Color(0.26f, 0.09f, 0.3f));
            Prop(g, "tableCoffee", new Vector3(12.3f, 0f, -3f), 90f, fitHeight: 0.44f);
            Prop(g, "loungeChair", new Vector3(11.8f, 0f, -0.9f), 150f, fitHeight: 0.9f, cloth: new Color(0.26f, 0.09f, 0.3f));
            Prop(g, "lampRoundFloor", new Vector3(14.4f, 0f, -5.3f), 0f, fitHeight: 1.7f);
            Prop(g, "bookcaseOpen", new Vector3(13f, 0f, -5.74f), 0f, fitHeight: 2.1f);
            foreach (float x in new[] { 8.8f, 9.6f, 10.4f })
                Prop(g, "stoolBar", new Vector3(x, 0f, -4.6f), x * 40f, fitHeight: 0.8f, cloth: new Color(0.3f, 0.08f, 0.09f));

            // Damage: the chair on its side, the frame hanging crooked, water on the wall and floor.
            var chair = Prop(g, "chairRounded", new Vector3(10.6f, 0f, -1.4f), 35f, fitHeight: 0.85f);
            if (chair != null)
            {
                chair.transform.rotation = Quaternion.Euler(0f, 35f, 88f);
                chair.transform.position += Vector3.up * 0.35f;
            }
            Decal(g, "Water", "dirt_03", new Vector3(14.88f, 2.1f, -2f), Vector3.left, 2.4f, new Color(0.02f, 0.02f, 0.03f, 0.75f));
            Decal(g, "WaterFloor", "dirt_01", new Vector3(14f, 0.012f, -1.1f), Vector3.up, 1.6f, new Color(0f, 0f, 0.02f, 0.65f));
            Decal(g, "CeilingStain", "dirt_03", new Vector3(12f, 2.99f, -4.4f), Vector3.down, 2.2f, new Color(0f, 0f, 0f, 0.6f));
            Box(g, "FrameCanvas", new Vector3(14.84f, 1.8f, -0.9f), new Vector3(0.02f, 0.62f, 0.92f), darkWood).transform.rotation = Quaternion.Euler(12f, 0f, 0f);
        }

        /// <summary>A brass chevron pattern on the elevator doors (children, so it moves with them).</summary>
        private static void ElevatorDeco(Material darkWood)
        {
            foreach (var (door, sign) in new[] { ("Elevator_Door_L", 1f), ("Elevator_Door_R", -1f) })
            {
                var d = GameObject.Find(door);
                if (d == null) continue;
                var holder = new GameObject("Deco").transform;
                holder.SetParent(d.transform, false);
                var s = d.transform.lossyScale;
                holder.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
                for (int i = 0; i < 5; i++)
                {
                    var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Object.DestroyImmediate(bar.GetComponent<Collider>());
                    bar.name = "Chevron";
                    bar.transform.SetParent(holder, false);
                    bar.transform.localPosition = new Vector3(sign * 0.02f, -0.75f + i * 0.42f, -0.056f);
                    bar.transform.localRotation = Quaternion.Euler(0f, 0f, sign * 32f);
                    bar.transform.localScale = new Vector3(1.05f, 0.05f, 0.012f);
                    bar.GetComponent<Renderer>().sharedMaterial = darkWood;
                }
            }
        }

        private static void Neon()
        {
            var go = new GameObject("LIFT_Neon");
            go.transform.SetParent(art, false);
            go.transform.position = new Vector3(0f, 2.72f, 5.84f);
            go.transform.rotation = Quaternion.Euler(0f, 0f, 0f);
            var t = go.AddComponent<TextMeshPro>();
            t.text = "LIFT";
            t.fontSize = 4.2f;
            t.fontStyle = FontStyles.Bold;
            t.alignment = TextAlignmentOptions.Center;
            t.rectTransform.sizeDelta = new Vector2(2.4f, 0.5f);
            var limelight = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/UI/Fonts/Limelight-Regular SDF.asset");
            if (limelight != null) t.font = limelight;
            t.color = new Color(1f, 0.32f, 0.2f);
            go.AddComponent<NeonSign>();
        }

        // ================================================================== helpers

        private static Transform Group(string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(art, false);
            return t;
        }

        private static void Hide(string name)
        {
            var go = GameObject.Find(name);
            if (go != null && go.TryGetComponent<MeshRenderer>(out var r)) r.enabled = false;
        }

        /// <summary>A kit model on the floor at pos, scaled uniformly to a height or width, no colliders, statically batched.</summary>
        private static GameObject Prop(Transform parent, string model, Vector3 pos, float yaw, float fitHeight = 0f, float fitWidth = 0f, Color? cloth = null)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{Furniture}{model}.fbx");
            if (asset == null) { Debug.LogWarning($"[LIFTPACT] missing model {model}"); return null; }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = model;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.position = pos;
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);

            var b = Bounds(go);
            float scale = 1f;
            if (fitHeight > 0f && b.size.y > 1e-4f) scale = fitHeight / b.size.y;
            else if (fitWidth > 0f) scale = fitWidth / Mathf.Max(b.size.x, b.size.z, 1e-4f);
            go.transform.localScale = go.transform.localScale * scale;
            b = Bounds(go);
            go.transform.position += new Vector3(pos.x - b.center.x, pos.y - b.min.y, pos.z - b.center.z);

            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterials = r.sharedMaterials.Select(m => Palette(m != null ? m.name : "wood", cloth ?? DefaultCloth)).ToArray();
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic);
            }
            return go;
        }

        private static readonly Color DefaultCloth = new Color(0.12f, 0.36f, 0.29f); // emerald

        /// <summary>The kit's material slots mapped onto the 04 palette, so all furniture shares a few batched materials.</summary>
        private static Material Palette(string slot, Color cloth)
        {
            string s = slot.Split(' ')[0];
            switch (s)
            {
                case "woodDark": return Generated_Mat("Kit_WoodDark", new Color(0.13f, 0.08f, 0.055f), 0.35f);
                case "wood": return Generated_Mat("Kit_Wood", new Color(0.27f, 0.16f, 0.09f), 0.35f);
                case "metal": return Generated_Mat("Kit_Metal", new Color(0.42f, 0.36f, 0.24f), 0.5f);
                case "metalMedium": return Generated_Mat("Kit_MetalMedium", new Color(0.2f, 0.2f, 0.21f), 0.45f);
                case "metalDark": return Generated_Mat("Kit_MetalDark", new Color(0.09f, 0.09f, 0.1f), 0.4f);
                case "lamp": return Generated_Mat("Kit_Lamp", new Color(0.55f, 0.45f, 0.3f), 0.2f, new Color(0.55f, 0.42f, 0.24f));
                case "plant": return Generated_Mat("Kit_Plant", new Color(0.08f, 0.22f, 0.1f), 0.25f);
                case "carpetWhite": return Generated_Mat("Kit_CarpetWhite", new Color(0.42f, 0.38f, 0.3f), 0.1f);
                case "carpetDarker": return ClothMat(cloth * 0.6f);
                default: return ClothMat(cloth);
            }
        }

        private static Material ClothMat(Color c) =>
            Generated_Mat($"Kit_Cloth_{ColorUtility.ToHtmlStringRGB(c)}", new Color(c.r, c.g, c.b, 1f), 0.1f);

        private static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        private static GameObject Shape(PrimitiveType type, Transform parent, string name, Vector3 pos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = m;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            return go;
        }

        private static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 size, Material m)
        {
            var go = Shape(PrimitiveType.Cube, parent, name, pos, size, m);
            go.GetComponent<MeshFilter>().sharedMesh = BoxMesh(size);
            return go;
        }

        private static GameObject Cylinder(Transform parent, string name, Vector3 pos, Vector3 size, Material m) => Shape(PrimitiveType.Cylinder, parent, name, pos, size, m);
        private static GameObject Sphere(Transform parent, string name, Vector3 pos, Vector3 size, Material m) => Shape(PrimitiveType.Sphere, parent, name, pos, size, m);

        /// <summary>A flat stain facing along normal: a Kenney mask as an alpha-blended, unlit quad (one shared material per mask).</summary>
        private static void Decal(Transform parent, string name, string mask, Vector3 pos, Vector3 normal, float size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.LookRotation(-normal, Mathf.Abs(normal.y) > 0.9f ? Vector3.forward : Vector3.up);
            go.transform.localScale = Vector3.one * size;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = DecalMaterial(mask, color);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static Material DecalMaterial(string mask, Color color)
        {
            EnsureGeneratedFolder();
            string path = $"{Generated}Decal_{mask}_{ColorUtility.ToHtmlStringRGBA(color)}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{Particles}{mask}.png"));
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Material Generated_Mat(string name, Color color, float smoothness, Color? emission = null)
        {
            EnsureGeneratedFolder();
            string path = $"{Generated}{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        private static void EnsureGeneratedFolder()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Art/Materials/Generated"))
                AssetDatabase.CreateFolder("Assets/Art/Materials", "Generated");
        }
    }
}

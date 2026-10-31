using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using TMPro;
using Unity.AI.Navigation;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.DebugTools;
using LiftPact.Interaction;
using LiftPact.Items;
using LiftPact.Player;
using LiftPact.Tasks;
using LiftPact.UI;
using LiftPact.World;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// Menu: LiftPact > Build Greybox Hotel Scene.
    /// Generates the whole MVP hotel floor (lobby + elevator + 4 rooms), items, doors, repair stations,
    /// lighting, post-processing, points of interest, the baked NavMesh, the five NPCs, player and systems,
    /// then saves Assets/Scenes/Hotel_Greybox.unity.
    /// Safe to re-run: it rebuilds the scene from scratch and reuses the generated material/item assets.
    /// Edit the layout here instead of hand-editing scene YAML.
    /// </summary>
    public static class HotelSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/Hotel_Greybox.unity";
        private const string MatDir = "Assets/Art/Materials";
        private const string ItemDir = "Assets/Data/Items";
        private const string VolumePath = "Assets/Settings/Hotel_VolumeProfile.asset";
        private const string NavMeshPath = "Assets/Scenes/Hotel_Greybox_NavMesh.asset";
        private const string TmpSettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";

        private const float H = 3.2f;   // wall height
        private const float T = 0.2f;   // wall thickness
        private const float Gap = 2f;   // doorway width

        // Task ids are shared between stations, doors and the elevator.
        private const string TaskPower = "restore_power";
        private const string TaskFuse = "install_fuse";
        private const string TaskAuth = "authorize_elevator";

        private static Transform geo, props, lights, points;
        private static LiftPact.Agents.Memory.MemoryConfig memoryConfig;
        private static LiftPact.Agents.Beliefs.TrustConfig trustConfig;
        private static LiftPact.Agents.Decision.GameTheoryConfig gameTheoryConfig;

        private static Material matWall, matTrim, matCeiling, matCarpetLobby, matConcrete, matTile, matCarpetLounge,
                                matMetal, matBrass, matWood, matDarkWood, matFabric, matGenerator, matScreen,
                                matRed, matGreen, matKey, matCard, matFuse, matPaper;

        [MenuItem("LiftPact/Build Greybox Hotel Scene")]
        public static void BuildFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Build();
            EditorUtility.DisplayDialog("LIFTPACT", $"Hotel scene built and saved to\n{ScenePath}\n\nPress Play to test.", "OK");
        }

        /// <summary>The plain greybox, without the art pass (the fallback if art ever gets in the way).</summary>
        [MenuItem("LiftPact/Build Greybox Hotel Scene (no art)")]
        public static void BuildGreyboxFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildGreybox();
        }

        public static void BuildGreybox()
        {
            withArt = false;
            try { Build(); }
            finally { withArt = true; }
        }

        private static bool withArt = true;

        /// <summary>Entry point for batch mode: Unity.exe -batchmode -executeMethod LiftPact.EditorTools.HotelSceneBuilder.Build -quit</summary>
        public static void Build()
        {
            EnsureFolder(MatDir);
            EnsureFolder(ItemDir);
            if (!ImportTmpEssentials())
                Debug.LogWarning("[LIFTPACT] TMP Essential Resources missing: NPC name labels will be blank. Run Window > TextMeshPro > Import TMP Essential Resources, then rebuild the scene.");
            CreateMaterials();
            CastAssetFactory.EnsureCast(overwrite: false, out var cast, out var roundConfig);
            memoryConfig = CastAssetFactory.EnsureMemoryConfig();
            trustConfig = CastAssetFactory.EnsureTrustConfig();
            gameTheoryConfig = CastAssetFactory.EnsureGameTheoryConfig();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            geo = new GameObject("Geometry").transform;
            props = new GameObject("Props").transform;
            lights = new GameObject("Lights").transform;
            points = new GameObject("SpawnPoints").transform;

            BuildShell();
            BuildRoomZones();
            BuildProps();
            var items = CreateItems();
            BuildItems(items);
            BuildDoors(items);
            BuildRepairStationsAndElevator(items);
            BuildLighting();
            BuildPointsOfInterest();
            BakeNavMesh();                 // before characters and art, so neither shapes the NavMesh
            if (withArt)
            {
                HotelArt.Build(H, matBrass, matDarkWood, matMetal, matFabric, matWood, matPaper, matScreen);
                CharacterBuilder.BuildAll();
            }
            BuildEvidenceBoard();          // after the NavMesh bake: a board on a wall shouldn't shape it
            SpawnNpcs(cast);
            var player = BuildPlayer();
            BuildSystems(player, roundConfig, cast);

            if (withArt) HotelLighting.Prepare();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            if (withArt) HotelLighting.BakeStates(scene, ScenePath);
            Debug.Log($"[LIFTPACT] Built {ScenePath}");
        }

        // ================================================================== shell

        private static void BuildShell()
        {
            // Floors (each room gets its own look)
            Box("Floor_Lobby", geo, new Vector3(0, -0.05f, 0), new Vector3(14, 0.1f, 12), matCarpetLobby);
            Box("Floor_Generator", geo, new Vector3(-11, -0.05f, 3), new Vector3(8, 0.1f, 6), matConcrete);
            Box("Floor_Storage", geo, new Vector3(-11, -0.05f, -3), new Vector3(8, 0.1f, 6), matConcrete);
            Box("Floor_Security", geo, new Vector3(11, -0.05f, 3), new Vector3(8, 0.1f, 6), matTile);
            Box("Floor_Lounge", geo, new Vector3(11, -0.05f, -3), new Vector3(8, 0.1f, 6), matCarpetLounge);
            Box("Floor_Elevator", geo, new Vector3(0, -0.05f, 7.3f), new Vector3(3, 0.1f, 2.6f), matMetal);
            var ceiling = Box("Ceiling", geo, new Vector3(0, H + 0.05f, 1.3f), new Vector3(30.4f, 0.1f, 15.2f), matCeiling);
            IgnoreInNavMesh(ceiling);

            // Outer and dividing walls
            WallX("Wall_North", 6f, -15f, 15f, 0f);          // gap = elevator opening
            WallX("Wall_South", -6f, -15f, 15f);
            WallX("Wall_West_Divider", 0f, -15f, -7f);
            WallX("Wall_East_Divider", 0f, 7f, 15f);
            WallZ("Wall_West_Outer", -15f, -6f, 6f);
            WallZ("Wall_East_Outer", 15f, -6f, 6f);
            WallZ("Wall_Lobby_West", -7f, -6f, 6f, -3f, 3f);  // doorways to storage and generator
            WallZ("Wall_Lobby_East", 7f, -6f, 6f, -3f, 3f);   // doorways to lounge and security

            // Elevator car
            WallZ("Elevator_Wall_L", -1.5f, 6f, 8.6f);
            WallZ("Elevator_Wall_R", 1.5f, 6f, 8.6f);
            WallX("Elevator_Wall_Back", 8.6f, -1.5f, 1.5f);

            // Brass elevator frame on the lobby side
            Box("Elevator_Frame_L", props, new Vector3(-1.08f, 1.25f, 5.86f), new Vector3(0.14f, 2.5f, 0.08f), matBrass, collider: false);
            Box("Elevator_Frame_R", props, new Vector3(1.08f, 1.25f, 5.86f), new Vector3(0.14f, 2.5f, 0.08f), matBrass, collider: false);
            Box("Elevator_Frame_Top", props, new Vector3(0, 2.5f, 5.86f), new Vector3(2.3f, 0.14f, 0.08f), matBrass, collider: false);

            // Skirting trim along the lobby walls
            Box("Trim_Lobby_S", props, new Vector3(0, 0.08f, -5.88f), new Vector3(14, 0.16f, 0.04f), matDarkWood, collider: false);
        }

        private static void WallX(string name, float z, float x0, float x1, params float[] gaps)
        {
            float cursor = x0 - T / 2f;
            int i = 0;
            foreach (float g in gaps.OrderBy(v => v))
            {
                Seg($"{name}_{i++}", (cursor + g - Gap / 2f) / 2f, z, g - Gap / 2f - cursor, true, 0f, H);
                Seg($"{name}_Lintel{i}", g, z, Gap, true, 2.4f, H);
                cursor = g + Gap / 2f;
            }
            Seg($"{name}_{i}", (cursor + x1 + T / 2f) / 2f, z, x1 + T / 2f - cursor, true, 0f, H);
        }

        private static void WallZ(string name, float x, float z0, float z1, params float[] gaps)
        {
            float cursor = z0 - T / 2f;
            int i = 0;
            foreach (float g in gaps.OrderBy(v => v))
            {
                Seg($"{name}_{i++}", x, (cursor + g - Gap / 2f) / 2f, g - Gap / 2f - cursor, false, 0f, H);
                Seg($"{name}_Lintel{i}", x, g, Gap, false, 2.4f, H);
                cursor = g + Gap / 2f;
            }
            Seg($"{name}_{i}", x, (cursor + z1 + T / 2f) / 2f, z1 + T / 2f - cursor, false, 0f, H);
        }

        /// <summary>One wall box. alongX: length runs along X at fixed z, otherwise along Z at fixed x.</summary>
        private static void Seg(string name, float a, float b, float length, bool alongX, float y0, float y1)
        {
            if (length < 0.01f) return;
            var center = new Vector3(a, (y0 + y1) / 2f, b); // (a, b) = (x, z) of the segment center
            Vector3 size = alongX ? new Vector3(length, y1 - y0, T) : new Vector3(T, y1 - y0, length);
            Box(name, geo, center, size, matWall);
        }

        private static void BuildRoomZones()
        {
            var parent = new GameObject("Rooms").transform;
            Zone(parent, "Lobby", "Elevator Lobby", new Vector3(0, 1.5f, 0), new Vector3(14, 3.2f, 12));
            Zone(parent, "Generator", "Generator Room", new Vector3(-11, 1.5f, 3), new Vector3(8, 3.2f, 6));
            Zone(parent, "Storage", "Storage Room", new Vector3(-11, 1.5f, -3), new Vector3(8, 3.2f, 6));
            Zone(parent, "Security", "Security Office", new Vector3(11, 1.5f, 3), new Vector3(8, 3.2f, 6));
            Zone(parent, "Lounge", "Guest Lounge", new Vector3(11, 1.5f, -3), new Vector3(8, 3.2f, 6));
            Zone(parent, "Elevator", "Elevator", new Vector3(0, 1.5f, 7.35f), new Vector3(3, 3.2f, 2.5f));
        }

        private static void Zone(Transform parent, string id, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject($"Room_{id}");
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.AddComponent<RoomZone>().Configure(id, name, size);
        }

        // ================================================================== props

        private static void BuildProps()
        {
            // Lobby: reception, pillars, abandoned luggage
            Box("Reception_Desk", props, new Vector3(-4.2f, 0.55f, -4f), new Vector3(3f, 1.1f, 0.8f), matDarkWood);
            Box("Reception_Top", props, new Vector3(-4.2f, 1.12f, -4f), new Vector3(3.1f, 0.05f, 0.9f), matBrass, collider: false);
            Box("Pillar_L", props, new Vector3(-3.5f, H / 2f, 1.5f), new Vector3(0.5f, H, 0.5f), matTrim);
            Box("Pillar_R", props, new Vector3(3.5f, H / 2f, 1.5f), new Vector3(0.5f, H, 0.5f), matTrim);
            Box("Luggage_1", props, new Vector3(-3.6f, 0.3f, 4.8f), new Vector3(0.5f, 0.6f, 0.3f), matFabric);
            Box("Luggage_2", props, new Vector3(-3.05f, 0.2f, 5.1f), new Vector3(0.45f, 0.4f, 0.28f), matWood).transform.rotation = Quaternion.Euler(0, 20, 0);
            Box("Bench", props, new Vector3(4.6f, 0.25f, -1f), new Vector3(0.6f, 0.5f, 2.2f), matFabric);

            // Generator room: workbench, pipes
            Box("Workbench", props, new Vector3(-9.2f, 0.45f, 5.3f), new Vector3(2.2f, 0.9f, 0.8f), matWood);
            Cyl("Pipe_1", props, new Vector3(-14.7f, 1.6f, 2f), new Vector3(0.2f, 1.6f, 0.2f), matMetal);
            Cyl("Pipe_2", props, new Vector3(-14.7f, 1.6f, 1.4f), new Vector3(0.15f, 1.6f, 0.15f), matMetal);
            Cyl("Fuel_Drum", props, new Vector3(-10f, 0.45f, 0.8f), new Vector3(0.6f, 0.45f, 0.6f), matRed);

            // Storage: shelving units and crates
            for (int s = 0; s < 2; s++)
            {
                float z = s == 0 ? -1.9f : -4.1f;
                for (int b = 0; b < 3; b++)
                    Box($"Shelf_{s}_{b}", props, new Vector3(-14.4f, 0.4f + b * 0.6f, z), new Vector3(0.6f, 0.05f, 1.8f), matWood);
                Box($"ShelfPost_{s}_a", props, new Vector3(-14.4f, 0.9f, z - 0.9f), new Vector3(0.6f, 1.8f, 0.05f), matMetal);
                Box($"ShelfPost_{s}_b", props, new Vector3(-14.4f, 0.9f, z + 0.9f), new Vector3(0.6f, 1.8f, 0.05f), matMetal);
            }
            Box("Crate_1", props, new Vector3(-9.2f, 0.4f, -5f), new Vector3(0.8f, 0.8f, 0.8f), matWood);
            Box("Crate_2", props, new Vector3(-8.3f, 0.3f, -5.2f), new Vector3(0.6f, 0.6f, 0.6f), matWood).transform.rotation = Quaternion.Euler(0, 15, 0);

            // Security office: desk, monitor bank, lockers
            Box("Security_Desk", props, new Vector3(12.5f, 0.4f, 5.2f), new Vector3(3f, 0.8f, 0.9f), matMetal);
            for (int m = 0; m < 3; m++)
                Box($"Monitor_{m}", props, new Vector3(10.6f + m * 0.75f, 2.1f, 5.86f), new Vector3(0.65f, 0.45f, 0.06f), matScreen, collider: false);
            Box("Lockers", props, new Vector3(14.6f, 1f, 1.5f), new Vector3(0.6f, 2f, 2.2f), matMetal);

            // Guest lounge (damaged): sofa, coffee table, bar, fallen chair
            Box("Sofa_Seat", props, new Vector3(13.8f, 0.35f, -3f), new Vector3(1f, 0.7f, 2.6f), matFabric);
            Box("Sofa_Back", props, new Vector3(14.35f, 0.8f, -3f), new Vector3(0.3f, 0.9f, 2.6f), matFabric);
            Box("Coffee_Table", props, new Vector3(12.3f, 0.22f, -3f), new Vector3(1f, 0.44f, 1.4f), matDarkWood);
            Box("Bar_Counter", props, new Vector3(9.6f, 0.55f, -5.4f), new Vector3(2.6f, 1.1f, 0.6f), matDarkWood);
            Box("Fallen_Chair", props, new Vector3(10.6f, 0.25f, -1.4f), new Vector3(0.5f, 0.5f, 0.9f), matWood).transform.rotation = Quaternion.Euler(0, 35, 80);
            Box("Broken_Frame", props, new Vector3(14.86f, 1.8f, -0.9f), new Vector3(0.04f, 0.8f, 1.1f), matBrass, collider: false).transform.rotation = Quaternion.Euler(12, 0, 0);
        }

        // ================================================================== items

        private class ItemSet { public ItemDefinition key, card, fuse, note; }

        private static ItemSet CreateItems()
        {
            return new ItemSet
            {
                key = Item("maintenance_key", "Maintenance Key", "Stamped GEN-ROOM. Someone left in a hurry.", false),
                card = Item("security_keycard", "Security Keycard", "Level 2 access. The photo is scratched out.", false),
                fuse = Item("elevator_fuse", "Elevator Fuse", "A heavy ceramic fuse labelled LIFT-MAIN.", false),
                note = Item("torn_guest_note", "Torn Guest Note", "\"Don't trust the one who smiles. -R\"", true),
            };
        }

        private static void BuildItems(ItemSet items)
        {
            var parent = new GameObject("Items").transform;
            IgnoreInNavMesh(parent.gameObject); // items get picked up; they shouldn't shape the NavMesh

            // Seeded: the key can be in one of three lounge spots, the fuse in one of three storage spots.
            Pickup(parent, items.key, matKey, new Vector3(0.22f, 0.04f, 0.08f), "key",
                   new Vector3(12.3f, 0.45f, -2.8f), new Vector3(9.2f, 1.11f, -5.4f), new Vector3(13.6f, 0.71f, -2.1f));
            Pickup(parent, items.fuse, matFuse, new Vector3(0.1f, 0.24f, 0.1f), "fuse",
                   new Vector3(-14.35f, 1.03f, -1.6f), new Vector3(-14.35f, 0.43f, -4.3f), new Vector3(-9.2f, 0.81f, -5f));
            Pickup(parent, items.card, matCard, new Vector3(0.14f, 0.01f, 0.09f), null, new Vector3(-9.5f, 0.91f, 5.3f));
            Pickup(parent, items.note, matPaper, new Vector3(0.2f, 0.005f, 0.27f), null, new Vector3(-4.6f, 1.15f, -4f));
        }

        private static void Pickup(Transform parent, ItemDefinition def, Material mat, Vector3 visualSize,
                                   string placementKey, params Vector3[] positions)
        {
            var go = new GameObject($"Pickup_{def.itemId}");
            go.transform.SetParent(parent, false);
            go.transform.position = positions[0];

            // Generous collider so small items are easy to aim at.
            var col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(0.45f, 0.3f, 0.45f);
            col.center = new Vector3(0, 0.12f, 0);

            var visual = Box("Visual", go.transform, Vector3.zero, visualSize, mat, isStatic: false, collider: false);
            visual.transform.localPosition = new Vector3(0, visualSize.y / 2f, 0);
            visual.transform.localRotation = Quaternion.Euler(0, 25, 0);

            go.AddComponent<PickupItem>().Configure(def);

            if (placementKey != null && positions.Length > 1)
            {
                var spots = new Transform[positions.Length];
                for (int i = 0; i < positions.Length; i++)
                {
                    spots[i] = new GameObject($"Spot_{placementKey}_{i}").transform;
                    spots[i].SetParent(points, false);
                    spots[i].position = positions[i];
                }
                go.AddComponent<SeededPlacement>().Configure(placementKey, spots);
            }
        }

        // ================================================================== doors

        private static void BuildDoors(ItemSet items)
        {
            var parent = new GameObject("Doors").transform;
            IgnoreInNavMesh(parent.gameObject); // doorways are walkable; locked panels carve them at runtime
            Door(parent, "door_generator", "Generator Room Door", "Generator", items.key, new Vector3(-7f, 1.175f, 3f), new Vector3(-6.86f, 1.4f, 4.3f));
            Door(parent, "door_security", "Security Office Door", "Security", items.card, new Vector3(7f, 1.175f, 3f), new Vector3(6.86f, 1.4f, 4.3f));
        }

        private static void Door(Transform parent, string id, string name, string room, ItemDefinition key, Vector3 pos, Vector3 indicatorPos)
        {
            var panel = Box(name, parent, pos, new Vector3(0.12f, 2.35f, 1.8f), matDarkWood, isStatic: false);
            var handle = Box("Handle", panel.transform, Vector3.zero, Vector3.one, matBrass, isStatic: false, collider: false);
            handle.transform.localPosition = new Vector3(0.9f, -0.03f, -0.38f);
            handle.transform.localScale = new Vector3(0.6f, 0.02f, 0.06f);

            var indicator = Box($"{name}_Lock", parent, indicatorPos, new Vector3(0.04f, 0.18f, 0.12f), matRed, isStatic: false, collider: false);
            panel.AddComponent<LockedDoor>().Configure(id, name, room, true, key, panel.transform, new Vector3(0, 0, 1.9f),
                                                       indicator.GetComponent<Renderer>(), matRed, matGreen, AddCarvingObstacle(panel));
        }

        // ================================================================== repairs + elevator

        private static void BuildRepairStationsAndElevator(ItemSet items)
        {
            var parent = new GameObject("RepairStations").transform;

            // 1. Generator (Generator room) — no prerequisite, no item. The room itself is gated by the maintenance key.
            var gen = Box("Generator", parent, new Vector3(-13f, 0.75f, 4.6f), new Vector3(2f, 1.5f, 1.2f), matGenerator, isStatic: false);
            var genInd = Box("Generator_Indicator", parent, new Vector3(-13f, 1.53f, 4.6f), new Vector3(0.3f, 0.06f, 0.3f), matRed, isStatic: false, collider: false);
            var genLight = PointLight("Generator_Status", parent, new Vector3(-12.2f, 2f, 4.2f), Color.red, 3f, 3f);
            gen.AddComponent<RepairStation>().Configure(TaskPower, "Restore generator power", "Pull the generator start lever", 0,
                null, new string[0], "", "The generator coughs to life. Lights return across the floor.",
                genInd.GetComponent<Renderer>(), matRed, matGreen, genLight);

            // 2. Elevator fuse box (Lobby, next to the elevator) — needs power + the fuse.
            var fuse = Box("Elevator_FuseBox", parent, new Vector3(2.4f, 1.3f, 5.8f), new Vector3(0.6f, 0.8f, 0.18f), matMetal, isStatic: false);
            var fuseInd = Box("FuseBox_Indicator", parent, new Vector3(2.4f, 1.78f, 5.8f), new Vector3(0.14f, 0.08f, 0.2f), matRed, isStatic: false, collider: false);
            var fuseLight = PointLight("FuseBox_Status", parent, new Vector3(2.4f, 1.9f, 5.4f), Color.red, 2f, 2.5f);
            fuse.AddComponent<RepairStation>().Configure(TaskFuse, "Install the elevator fuse", "Install the fuse", 1,
                items.fuse, new[] { TaskPower }, "The fuse box is dead. The generator must be running first.",
                "The fuse clicks into place. The elevator panel hums.",
                fuseInd.GetComponent<Renderer>(), matRed, matGreen, fuseLight);

            // 3. Authorization terminal (Security office) — needs power. The office is gated by the keycard.
            var term = Box("Security_Terminal", parent, new Vector3(12.5f, 1.05f, 5.35f), new Vector3(0.7f, 0.5f, 0.15f), matMetal, isStatic: false);
            var screen = Box("Terminal_Screen", parent, new Vector3(12.5f, 1.07f, 5.27f), new Vector3(0.6f, 0.38f, 0.02f), matRed, isStatic: false, collider: false);
            var termLight = PointLight("Terminal_Status", parent, new Vector3(12.5f, 1.6f, 4.6f), Color.red, 2f, 2.5f);
            term.AddComponent<RepairStation>().Configure(TaskAuth, "Authorize the elevator override", "Authorize the elevator override", 2,
                null, new[] { TaskPower }, "The terminal screen is black. No power.",
                "OVERRIDE ACCEPTED. The elevator will carry three passengers.",
                screen.GetComponent<Renderer>(), matRed, matGreen, termLight);

            // Elevator doors + controller
            var elevator = new GameObject("Elevator");
            IgnoreInNavMesh(elevator);
            var left = Box("Elevator_Door_L", elevator.transform, new Vector3(-0.5f, 1.2f, 6f), new Vector3(1f, 2.4f, 0.1f), matBrass, isStatic: false);
            var right = Box("Elevator_Door_R", elevator.transform, new Vector3(0.5f, 1.2f, 6f), new Vector3(1f, 2.4f, 0.1f), matBrass, isStatic: false);
            AddCarvingObstacle(left);
            AddCarvingObstacle(right);
            var carLight = PointLight("Elevator_Light", elevator.transform, new Vector3(0, 2.8f, 7.3f), new Color(1f, 0.92f, 0.75f), 8f, 5f);
            elevator.AddComponent<ElevatorController>().Configure(new[] { TaskPower, TaskFuse, TaskAuth }, left.transform, right.transform, carLight);
        }

        // ================================================================== lighting + post

        private static void BuildLighting()
        {
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.30f, 0.25f, 0.30f); // runtime: SceneLightingSetup
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.012f;
            RenderSettings.fogColor = new Color(0.03f, 0.025f, 0.035f);

            Powered("Light_Lobby_W", new Vector3(-3.5f, 2.8f, -1f), 14f, 13f);
            Powered("Light_Lobby_E", new Vector3(3.5f, 2.8f, -1f), 14f, 13f);
            Powered("Light_Lobby_Elevator", new Vector3(0, 2.8f, 4.5f), 10f, 10f);
            Powered("Light_Lobby_South", new Vector3(0, 2.8f, -4.5f), 8f, 10f);
            Powered("Light_Generator", new Vector3(-11f, 2.8f, 3f), 12f, 11f);
            Powered("Light_Storage", new Vector3(-11f, 2.8f, -3f), 11f, 11f);
            Powered("Light_Security", new Vector3(11f, 2.8f, 3f), 11f, 11f);

            // The damaged lounge only has a flickering lamp, power or not.
            var lounge = PointLight("Light_Lounge_Flicker", lights, new Vector3(11.5f, 2.6f, -3f), new Color(1f, 0.7f, 0.45f), 14f, 11f);
            lounge.gameObject.AddComponent<FlickerLight>();

            // Post-processing volume
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumePath);
            }
            // (Re)apply the grade every build so tuning here always reaches the asset.
            Override<Tonemapping>(profile, t => t.mode.Override(TonemappingMode.ACES));
            Override<Bloom>(profile, b => { b.intensity.Override(0.8f); b.threshold.Override(0.95f); b.scatter.Override(0.6f); });
            Override<Vignette>(profile, v => { v.intensity.Override(0.28f); v.smoothness.Override(0.5f); });
            Override<ColorAdjustments>(profile, c => { c.postExposure.Override(1.0f); c.contrast.Override(10f); c.saturation.Override(-4f); });
            Override<FilmGrain>(profile, g => g.intensity.Override(0.12f));
            EditorUtility.SetDirty(profile);
            var volume = new GameObject("PostProcessVolume").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        private static void Override<T>(VolumeProfile profile, System.Action<T> set) where T : VolumeComponent
        {
            if (!profile.TryGet<T>(out var component))
            {
                component = profile.Add<T>(true);
                AssetDatabase.AddObjectToAsset(component, profile);
            }
            set(component);
            EditorUtility.SetDirty(component);
        }

        private static void Powered(string name, Vector3 pos, float intensity, float range)
        {
            // Starts in the unpowered emergency state; PoweredLight switches it when power is restored.
            const float emergency = 0.55f; // emergency lighting: dimmer and red, but still readable
            var l = PointLight(name, lights, pos, new Color(1f, 0.32f, 0.24f), intensity * emergency, range);
            l.gameObject.AddComponent<PoweredLight>().Configure(TaskPower, intensity, intensity * emergency);
            // Small emissive fixture so the light has a visible source.
            Box($"{name}_Fixture", props, pos + Vector3.up * 0.33f, new Vector3(0.5f, 0.05f, 0.5f), matPaper, collider: false);
        }

        private static Light PointLight(string name, Transform parent, Vector3 pos, Color color, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None; // cheap for Web builds
            return l;
        }

        // ================================================================== points of interest + NavMesh + NPCs

        private static void BuildPointsOfInterest()
        {
            var parent = new GameObject("PointsOfInterest").transform;
            // id, room, position (floor), facing yaw in degrees, weight
            Poi(parent, "lobby_reception", "Lobby", new Vector3(-4.2f, 0, -3.1f), 180, 1f);
            Poi(parent, "lobby_bench", "Lobby", new Vector3(3.8f, 0, -1f), 90, 1f);
            Poi(parent, "lobby_elevator", "Lobby", new Vector3(-0.6f, 0, 4.6f), 0, 1.2f);
            Poi(parent, "lobby_fusebox", "Lobby", new Vector3(2.4f, 0, 4.9f), 0, 0.8f);
            Poi(parent, "lobby_center", "Lobby", new Vector3(1.2f, 0, 0.4f), 200, 1f);
            Poi(parent, "lobby_luggage", "Lobby", new Vector3(-2.4f, 0, 4.1f), 300, 0.6f);
            Poi(parent, "gen_generator", "Generator", new Vector3(-11.5f, 0, 4.4f), 270, 1.2f);
            Poi(parent, "gen_workbench", "Generator", new Vector3(-9.2f, 0, 4.4f), 0, 1f);
            Poi(parent, "gen_drum", "Generator", new Vector3(-10.8f, 0, 1.5f), 120, 0.6f);
            Poi(parent, "sto_shelves", "Storage", new Vector3(-13.2f, 0, -2.6f), 270, 1f);
            Poi(parent, "sto_crates", "Storage", new Vector3(-9.4f, 0, -3.9f), 180, 1f);
            Poi(parent, "sto_center", "Storage", new Vector3(-11f, 0, -1.6f), 200, 0.6f);
            Poi(parent, "sec_terminal", "Security", new Vector3(12.5f, 0, 4.3f), 0, 1.2f);
            Poi(parent, "sec_lockers", "Security", new Vector3(13.4f, 0, 1.5f), 90, 0.8f);
            Poi(parent, "sec_monitors", "Security", new Vector3(10.7f, 0, 4.4f), 0, 1f);
            Poi(parent, "lou_sofa", "Lounge", new Vector3(12.9f, 0, -1.1f), 160, 1f);
            Poi(parent, "lou_bar", "Lounge", new Vector3(9.6f, 0, -4.5f), 180, 1.2f);
            Poi(parent, "lou_center", "Lounge", new Vector3(10.4f, 0, -2.6f), 60, 0.6f);
        }

        private static void Poi(Transform parent, string id, string room, Vector3 pos, float yaw, float weight)
        {
            var go = new GameObject($"POI_{id}");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
            go.AddComponent<PointOfInterest>().Configure(id, room, weight);
        }

        private static void BakeNavMesh()
        {
            var surface = new GameObject("NavMesh").AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            surface.BuildNavMesh();

            // Store the NavMesh as an asset so the saved scene keeps a reference to it.
            AssetDatabase.DeleteAsset(NavMeshPath);
            AssetDatabase.CreateAsset(surface.navMeshData, NavMeshPath);
        }

        private static void IgnoreInNavMesh(GameObject go)
        {
            go.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
        }

        private static NavMeshObstacle AddCarvingObstacle(GameObject go)
        {
            var obstacle = go.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = Vector3.zero;
            obstacle.size = Vector3.one; // local space: matches the scaled cube exactly
            obstacle.carving = true;
            obstacle.carveOnlyStationary = false;
            return obstacle;
        }

        private static readonly Vector3[] NpcSpawns =
        {
            new Vector3(-2f, 0, 0.6f), new Vector3(2.2f, 0, 0.9f), new Vector3(-1.2f, 0, 3f),
            new Vector3(1.6f, 0, -0.4f), new Vector3(-2.8f, 0, -1.6f)
        };

        private static void SpawnNpcs(AgentProfile[] cast)
        {
            var parent = new GameObject("NPCs").transform;
            for (int i = 0; i < cast.Length; i++)
                SpawnNpc(parent, cast[i], NpcSpawns[i % NpcSpawns.Length]);
        }

        private static void SpawnNpc(Transform parent, AgentProfile profile, Vector3 position)
        {
            var root = new GameObject($"NPC_{profile.displayName}");
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(position, Quaternion.Euler(0, 180, 0));

            var nav = root.AddComponent<NavMeshAgent>();
            nav.radius = 0.35f; nav.height = 1.8f; nav.speed = 1.6f;
            nav.angularSpeed = 360f; nav.acceleration = 8f; nav.stoppingDistance = 0.2f;

            root.AddComponent<CharacterIdentity>().Configure(profile.agentId, profile.displayName);
            root.AddComponent<RoomLocator>();
            root.AddComponent<AgentController>().Configure(profile, memoryConfig, trustConfig);
            root.AddComponent<NpcController>();
            root.AddComponent<NpcRoutine>();
            root.AddComponent<NpcGossip>();
            root.AddComponent<NpcInteractable>();

            // The capsule is the physical body in every build (its collider is what raycasts and interaction hit). The art
            // build hides it behind the character model; the greybox shows it with a head and a nose for facing.
            var mat = Mat($"NPC_{profile.agentId}", profile.signatureColor, 0.35f);
            var body = Primitive(PrimitiveType.Capsule, "Body", root.transform, Vector3.zero, new Vector3(0.6f, 0.82f, 0.6f), mat, false, true);
            body.transform.localPosition = new Vector3(0, 0.82f, 0);
            var model = withArt ? CharacterBuilder.PrefabFor(profile.displayName) : null;
            if (model != null)
            {
                body.GetComponent<Renderer>().enabled = false;
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
                visual.name = "Visual";
                root.AddComponent<NpcAnimator>().Configure(visual.GetComponent<Animator>());
            }
            else
            {
                var head = Primitive(PrimitiveType.Sphere, "Head", root.transform, Vector3.zero, Vector3.one * 0.34f, matPaper, false, false);
                head.transform.localPosition = new Vector3(0, 1.62f, 0);
                var nose = Box("Nose", root.transform, Vector3.zero, new Vector3(0.07f, 0.07f, 0.12f), mat, false, false);
                nose.transform.localPosition = new Vector3(0, 1.62f, 0.18f);
            }

            var label = new GameObject("NameLabel");
            label.transform.SetParent(root.transform, false);
            label.transform.localPosition = new Vector3(0, 2.12f, 0);
            label.AddComponent<FaceCamera>();
            if (AssetDatabase.LoadAssetAtPath<Object>(TmpSettingsPath) != null)
            {
                var text = label.AddComponent<TextMeshPro>();
                label.AddComponent<NpcNameLabel>();
                text.text = profile.displayName;
                text.fontSize = 1.5f;
                text.fontStyle = FontStyles.Bold;
                text.alignment = TextAlignmentOptions.Center;
                text.color = Color.Lerp(profile.signatureColor, Color.white, 0.35f);
                text.rectTransform.sizeDelta = new Vector2(3f, 0.5f);
            }

            var emote = new GameObject("EmoteSlot");
            emote.transform.SetParent(root.transform, false);
            emote.transform.localPosition = new Vector3(0, 2.45f, 0);

            // Speech bubble (barks, requests) + the brain that decides what to do.
            TextMeshPro bubble = null;
            if (AssetDatabase.LoadAssetAtPath<Object>(TmpSettingsPath) != null)
            {
                var bubbleGo = new GameObject("SpeechBubble");
                bubbleGo.transform.SetParent(root.transform, false);
                bubbleGo.transform.localPosition = new Vector3(0, 2.5f, 0);
                bubbleGo.AddComponent<FaceCamera>();
                bubble = bubbleGo.AddComponent<TextMeshPro>();
                bubble.fontSize = 1.8f;
                bubble.alignment = TextAlignmentOptions.Center;
                bubble.color = new Color(1f, 0.97f, 0.88f);
                bubble.rectTransform.sizeDelta = new Vector2(3.2f, 0.8f);
                bubble.text = "";
            }
            root.AddComponent<NpcBody>().Configure(bubble);
            root.AddComponent<NpcBrainDriver>().Configure(gameTheoryConfig);
            root.AddComponent<NpcEmote>().Configure(emote.transform, bubble);
        }

        /// <summary>Imports TextMesh Pro's default font/shaders into Assets once. Returns true if available.</summary>
        [MenuItem("LiftPact/Setup/Import TMP Essentials")]
        public static bool ImportTmpEssentials()
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(TmpSettingsPath) != null) return true;
            var ugui = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.unity.ugui/package.json");
            if (ugui == null) return false;
            string package = System.IO.Path.Combine(ugui.resolvedPath, "Package Resources", "TMP Essential Resources.unitypackage");
            if (!System.IO.File.Exists(package)) return false;
            AssetDatabase.ImportPackage(package, false);
            AssetDatabase.Refresh();
            return AssetDatabase.LoadAssetAtPath<Object>(TmpSettingsPath) != null;
        }

        // ================================================================== player + systems

        /// <summary>The physical cork board on the lobby's south wall. Its face is drawn at runtime (EvidenceBoardProp).</summary>
        private static void BuildEvidenceBoard()
        {
            // Its own root, not Props: everything there gets merged into one mesh per room, and this face changes at runtime.
            var root = new GameObject("EvidenceBoard").transform;
            var board = Box("Evidence_Board", root, new Vector3(1.6f, 1.62f, -5.87f), new Vector3(2.5f, 1.32f, 0.06f), matDarkWood);
            var face = GameObject.CreatePrimitive(PrimitiveType.Quad);
            face.name = "Evidence_Board_Face";
            Object.DestroyImmediate(face.GetComponent<Collider>());
            face.transform.SetParent(root, false);
            face.transform.SetPositionAndRotation(new Vector3(1.6f, 1.62f, -5.835f), Quaternion.Euler(0f, 180f, 0f));
            face.transform.localScale = new Vector3(2.36f, 1.18f, 1f);
            face.GetComponent<Renderer>().sharedMaterial = Mat("Evidence_Board", new Color(0.61f, 0.45f, 0.28f), 0.15f);
            board.AddComponent<EvidenceBoardProp>().Configure(face.GetComponent<Renderer>());
        }

        private static GameObject BuildPlayer()
        {
            var player = new GameObject("Player");
            player.transform.position = new Vector3(0, 0.05f, -2f);

            var cc = player.AddComponent<CharacterController>();
            cc.height = 1.8f; cc.radius = 0.35f; cc.center = new Vector3(0, 0.9f, 0);

            var pivot = new GameObject("CameraPivot").transform;
            pivot.SetParent(player.transform, false);
            pivot.localPosition = new Vector3(0, 1.62f, 0);

            var camGo = new GameObject("PlayerCamera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(pivot, false);
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.fieldOfView = 70f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            camGo.AddComponent<AudioListener>();

            var torchGo = new GameObject("Flashlight");
            torchGo.transform.SetParent(camGo.transform, false);
            torchGo.transform.localPosition = new Vector3(0.18f, -0.15f, 0.1f);
            var torch = torchGo.AddComponent<Light>();
            torch.type = LightType.Spot;
            torch.color = new Color(1f, 0.93f, 0.82f);
            torch.intensity = 16f;
            torch.range = 18f;
            torch.spotAngle = 62f;
            torch.innerSpotAngle = 30f;
            torch.shadows = LightShadows.None;
            torchGo.AddComponent<Flashlight>();
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;

            player.AddComponent<CharacterIdentity>().Configure(CharacterIdentity.PlayerId, "You");
            player.AddComponent<RoomLocator>();
            player.AddComponent<FirstPersonController>().Configure(pivot);
            player.AddComponent<PlayerInteractor>().Configure(cam);
            return player;
        }

        private static void BuildSystems(GameObject player, RoundConfig roundConfig, AgentProfile[] cast)
        {
            var systems = new GameObject("_Systems");
            systems.AddComponent<RoundManager>().Configure(roundConfig, cast);
            systems.AddComponent<SceneLightingSetup>();
            // Research mode only (ResearchTools switches these on and off)
            systems.AddComponent<WorldDebugPanel>();
            systems.AddComponent<AgentInspector>();
            systems.AddComponent<TellDebugMenu>();
            systems.AddComponent<PactMenu>();
            // Phase 7: LLM backend client + themed dialogue (replaces the E give/ask menu)
            var (theme, dialoguePrefab, backend) = DialogueUiBuilder.EnsureAssets();
            // Phase 10: HUD, screens, menu and intro. All of them stay out of experiments.
            systems.AddComponent<ResearchTools>().Configure(theme);
            systems.AddComponent<GameUi>().Configure(theme, UiPrefabBuilder.Library, player.GetComponent<PlayerInteractor>(), player.GetComponent<RoomLocator>());
            systems.AddComponent<FrontEnd>();
            systems.AddComponent<LiftPact.Networking.LlmService>().Configure(backend);
            systems.AddComponent<DialogueController>().Configure(theme, dialoguePrefab);
            // Phase 8: the finale (vote, seats, results)
            systems.AddComponent<LiftPact.Finale.FinaleDirector>().Configure(theme);
            // Phase 9: mood grades, VFX, audio. All of them switch themselves off in experiments.
            if (withArt)
            {
                var mood = MoodAssets.Ensure();
                systems.AddComponent<MoodDirector>().Configure(mood.blackout, mood.powered, mood.finale, mood.tension);
                systems.AddComponent<VfxDirector>().Configure(MoodAssets.ParticleMaterial("spark_05", true), MoodAssets.ParticleMaterial("smoke_04", false),
                                                              MoodAssets.ParticleMaterial("circle_05", true), MoodAssets.ParticleMaterial("star_01", true),
                                                              MoodAssets.ParticleMaterial("light_01", true));
                var (library, mixer) = AudioAssets.Ensure();
                systems.AddComponent<AudioDirector>().Configure(library, mixer);
                systems.AddComponent<LightmapStateSwitcher>().Configure(HotelLighting.EnsureStates());
                systems.AddComponent<LightBudget>();
            }
        }

        // ================================================================== asset helpers

        private static void CreateMaterials()
        {
            matWall = Mat("Wall_Wallpaper", new Color(0.36f, 0.33f, 0.27f));
            matTrim = Mat("Trim_Marble", new Color(0.55f, 0.52f, 0.48f), 0.6f);
            matCeiling = Mat("Ceiling", new Color(0.16f, 0.15f, 0.15f));
            matCarpetLobby = Mat("Carpet_Lobby", new Color(0.32f, 0.07f, 0.08f), 0.05f);
            matConcrete = Mat("Concrete", new Color(0.3f, 0.3f, 0.3f), 0.1f);
            matTile = Mat("Tile_Security", new Color(0.18f, 0.22f, 0.26f), 0.45f);
            matCarpetLounge = Mat("Carpet_Lounge", new Color(0.2f, 0.12f, 0.24f), 0.05f);
            matMetal = Mat("Metal", new Color(0.42f, 0.44f, 0.46f), 0.55f, metallic: 0.7f);
            matBrass = Mat("Brass", new Color(0.78f, 0.6f, 0.3f), 0.7f, metallic: 0.9f);
            matWood = Mat("Wood", new Color(0.42f, 0.28f, 0.17f), 0.3f);
            matDarkWood = Mat("Wood_Dark", new Color(0.2f, 0.12f, 0.08f), 0.4f);
            matFabric = Mat("Fabric", new Color(0.18f, 0.24f, 0.22f), 0.05f);
            matGenerator = Mat("Generator", new Color(0.16f, 0.3f, 0.18f), 0.35f, metallic: 0.4f);
            matScreen = Mat("Screen_Idle", new Color(0.02f, 0.05f, 0.06f), 0.8f, emission: new Color(0.02f, 0.12f, 0.14f));
            matRed = Mat("Indicator_Red", new Color(0.5f, 0.05f, 0.04f), 0.5f, emission: new Color(2.2f, 0.12f, 0.08f));
            matGreen = Mat("Indicator_Green", new Color(0.05f, 0.5f, 0.15f), 0.5f, emission: new Color(0.2f, 2.2f, 0.5f));
            matKey = Mat("Item_Key", new Color(0.9f, 0.7f, 0.25f), 0.8f, metallic: 1f, emission: new Color(0.25f, 0.18f, 0.04f));
            matCard = Mat("Item_Keycard", new Color(0.2f, 0.45f, 0.9f), 0.6f, emission: new Color(0.05f, 0.15f, 0.4f));
            matFuse = Mat("Item_Fuse", new Color(0.9f, 0.45f, 0.15f), 0.4f, emission: new Color(0.35f, 0.12f, 0.02f));
            matPaper = Mat("Paper", new Color(0.9f, 0.86f, 0.75f), 0.1f, emission: new Color(0.25f, 0.23f, 0.2f));
            if (withArt) TextureMaterials();
        }

        /// <summary>Poly Haven surfaces (CC0), tinted to the room accents of 04 §1. UVs are in metres (HotelArt.RetileBoxes).</summary>
        private static void TextureMaterials()
        {
            matWall.SetColor("_BaseColor", new Color(1f, 0.93f, 0.8f));
            HotelArt.Texture(matWall, "decrepit_wallpaper", 2.2f, 0.5f);
            HotelArt.Texture(matCarpetLobby, "fabric_pattern_07", 1.6f, 0.8f);
            matCarpetLobby.SetColor("_BaseColor", new Color(0.46f, 0.12f, 0.12f));
            HotelArt.Texture(matCarpetLounge, "fabric_pattern_07", 1.3f, 0.8f);
            matCarpetLounge.SetColor("_BaseColor", new Color(0.5f, 0.3f, 0.62f));
            matConcrete.SetColor("_BaseColor", new Color(0.95f, 0.95f, 0.92f));
            HotelArt.Texture(matConcrete, "gravel_concrete_03", 2.4f, 0.7f);
            matTile.SetColor("_BaseColor", new Color(0.62f, 0.78f, 0.95f));
            HotelArt.Texture(matTile, "tiled_floor_001", 1.4f, 0.6f);
            matMetal.SetColor("_BaseColor", new Color(0.82f, 0.85f, 0.88f));
            matMetal.SetFloat("_Metallic", 0.35f);
            HotelArt.Texture(matMetal, "metal_plate", 1.4f, 0.7f);
            // Polished, plain brass: no reflections in a dark corridor means a high metallic value would just read as black.
            // (Material assets outlive a rebuild, so clear what an earlier look left behind.)
            matBrass.SetTexture("_BaseMap", null);
            matBrass.SetTexture("_BumpMap", null);
            matBrass.DisableKeyword("_NORMALMAP");
            matBrass.SetTextureScale("_BaseMap", Vector2.one);
            matBrass.SetColor("_BaseColor", new Color(0.3f, 0.2f, 0.07f));
            matBrass.SetFloat("_Metallic", 0.35f);
            matBrass.SetFloat("_Smoothness", 0.45f);
            matWood.SetColor("_BaseColor", new Color(1f, 0.82f, 0.64f));
            HotelArt.Texture(matWood, "oak_veneer_01", 1.4f, 0.4f);
            matDarkWood.SetColor("_BaseColor", new Color(0.5f, 0.32f, 0.24f));
            HotelArt.Texture(matDarkWood, "oak_veneer_01", 1.2f, 0.4f);
            matFabric.SetColor("_BaseColor", new Color(0.4f, 0.62f, 0.56f));
            HotelArt.Texture(matFabric, "fabric_pattern_07", 0.8f, 0.8f);
            matGenerator.SetColor("_BaseColor", new Color(0.45f, 0.78f, 0.55f));
            HotelArt.Texture(matGenerator, "metal_plate", 1f, 0.7f);
            matCeiling.SetColor("_BaseColor", new Color(0.8f, 0.74f, 0.66f));
            HotelArt.Texture(matCeiling, "gravel_concrete_03", 3f, 0.3f);
        }

        private static Material Mat(string name, Color color, float smoothness = 0.2f, float metallic = 0f, Color? emission = null)
        {
            string path = $"{MatDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            else m.DisableKeyword("_EMISSION");
            EditorUtility.SetDirty(m);
            return m;
        }

        private static ItemDefinition Item(string id, string name, string description, bool evidence)
        {
            string path = $"{ItemDir}/{id}.asset";
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
            if (item == null)
            {
                item = ScriptableObject.CreateInstance<ItemDefinition>();
                AssetDatabase.CreateAsset(item, path);
            }
            item.itemId = id;
            item.displayName = name;
            item.description = description;
            item.isEvidence = evidence;
            EditorUtility.SetDirty(item);
            return item;
        }

        private static GameObject Box(string name, Transform parent, Vector3 position, Vector3 size, Material mat,
                                      bool isStatic = true, bool collider = true)
        {
            return Primitive(PrimitiveType.Cube, name, parent, position, size, mat, isStatic, collider);
        }

        private static GameObject Cyl(string name, Transform parent, Vector3 position, Vector3 size, Material mat)
        {
            return Primitive(PrimitiveType.Cylinder, name, parent, position, size, mat, true, true);
        }

        private static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 position, Vector3 size,
                                            Material mat, bool isStatic, bool collider)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            return go;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}

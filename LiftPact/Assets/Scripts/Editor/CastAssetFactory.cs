using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// Creates the five NPC profiles, their private objectives and the RoundConfig as editable assets in
    /// Assets/Data. Existing assets are NOT overwritten by the scene builder, so your tuning in the Inspector
    /// survives rebuilds. Use "Regenerate Cast Assets (overwrite)" to reset them to these defaults.
    /// Parameters follow MasterPrompts/03_GAME_THEORY_DESIGN.md §3.
    /// </summary>
    public static class CastAssetFactory
    {
        private const string AgentDir = "Assets/Data/Agents";
        private const string ObjectiveDir = "Assets/Data/Objectives";
        private const string RoundConfigPath = "Assets/Data/RoundConfig.asset";
        private const string MemoryConfigPath = "Assets/Data/MemoryConfig.asset";
        private const string TrustConfigPath = "Assets/Data/TrustConfig.asset";
        private const string GameTheoryConfigPath = "Assets/Data/GameTheoryConfig.asset";

        /// <summary>Decision-brain weights (created with defaults if missing; never overwritten).</summary>
        public static LiftPact.Agents.Decision.GameTheoryConfig EnsureGameTheoryConfig()
        {
            var cfg = AssetDatabase.LoadAssetAtPath<LiftPact.Agents.Decision.GameTheoryConfig>(GameTheoryConfigPath);
            if (cfg != null) return cfg;
            cfg = ScriptableObject.CreateInstance<LiftPact.Agents.Decision.GameTheoryConfig>();
            AssetDatabase.CreateAsset(cfg, GameTheoryConfigPath);
            AssetDatabase.SaveAssets();
            return cfg;
        }

        /// <summary>Shared trust/belief/gossip tuning asset (created with defaults if missing; never overwritten).</summary>
        public static LiftPact.Agents.Beliefs.TrustConfig EnsureTrustConfig()
        {
            var cfg = AssetDatabase.LoadAssetAtPath<LiftPact.Agents.Beliefs.TrustConfig>(TrustConfigPath);
            if (cfg != null) return cfg;
            cfg = ScriptableObject.CreateInstance<LiftPact.Agents.Beliefs.TrustConfig>();
            AssetDatabase.CreateAsset(cfg, TrustConfigPath);
            AssetDatabase.SaveAssets();
            return cfg;
        }

        /// <summary>Shared memory tuning asset (created with defaults if missing; never overwritten).</summary>
        public static LiftPact.Agents.Memory.MemoryConfig EnsureMemoryConfig()
        {
            var cfg = AssetDatabase.LoadAssetAtPath<LiftPact.Agents.Memory.MemoryConfig>(MemoryConfigPath);
            if (cfg != null) return cfg;
            cfg = ScriptableObject.CreateInstance<LiftPact.Agents.Memory.MemoryConfig>();
            AssetDatabase.CreateAsset(cfg, MemoryConfigPath);
            AssetDatabase.SaveAssets();
            return cfg;
        }

        public static readonly string[] CastOrder = { "npc_marco", "npc_iris", "npc_vivian", "npc_tomas", "npc_kade" };

        [MenuItem("LiftPact/Regenerate Cast Assets (overwrite)")]
        private static void RegenerateMenu()
        {
            if (!EditorUtility.DisplayDialog("LIFTPACT", "Overwrite all NPC profiles, objectives and RoundConfig with defaults?", "Overwrite", "Cancel"))
                return;
            EnsureCast(overwrite: true, out _, out _);
        }

        public static void EnsureCast(bool overwrite, out AgentProfile[] cast, out RoundConfig config)
        {
            EnsureFolder(AgentDir);
            EnsureFolder(ObjectiveDir);

            // ---------------------------------------------------------------- objectives (engine-evaluable)
            var o = new Dictionary<string, ObjectiveDefinition>
            {
                ["obj_marco_generator"] = Objective(overwrite, "obj_marco_generator", ObjectivePredicate.CompleteTask,
                    "I'm the only one here who understands that generator. I'll be the one who restarts it.", taskId: "restore_power", requireSelf: true),
                ["obj_marco_escape"] = Objective(overwrite, "obj_marco_escape", ObjectivePredicate.EscapeSelf,
                    "Get a seat on that elevator. My daughter is waiting downstairs."),
                ["obj_iris_evidence"] = Objective(overwrite, "obj_iris_evidence", ObjectivePredicate.HoldItemAtEnd,
                    "Somebody planned this blackout. Keep the evidence until the end.", itemId: "torn_guest_note"),
                ["obj_iris_escape"] = Objective(overwrite, "obj_iris_escape", ObjectivePredicate.EscapeSelf,
                    "Leave on the elevator. Logically, I am the most useful person to save."),
                ["obj_vivian_escape"] = Objective(overwrite, "obj_vivian_escape", ObjectivePredicate.EscapeSelf,
                    "Be on that elevator, darling. Whatever it takes."),
                ["obj_vivian_keycard"] = Objective(overwrite, "obj_vivian_keycard", ObjectivePredicate.HoldItemAtEnd,
                    "Whoever holds the security keycard controls this floor. Make sure it's me.", itemId: "security_keycard"),
                ["obj_tomas_iris"] = Objective(overwrite, "obj_tomas_iris", ObjectivePredicate.EscapeWith,
                    "Get Iris out. Even if I have to stay behind.", characterId: "npc_iris"),
                ["obj_tomas_fuse"] = Objective(overwrite, "obj_tomas_fuse", ObjectivePredicate.CompleteTask,
                    "Install the elevator fuse myself. I don't trust anyone else with it.", taskId: "install_fuse", requireSelf: true),
                ["obj_kade_escape"] = Objective(overwrite, "obj_kade_escape", ObjectivePredicate.EscapeSelf,
                    "Survive. Nothing else matters."),
                ["obj_kade_rival"] = Objective(overwrite, "obj_kade_rival", ObjectivePredicate.PreventEscape,
                    "Marco knows what I did. He must not leave this floor.", characterId: "npc_marco"),
                ["obj_saboteur_delay"] = Objective(overwrite, "obj_saboteur_delay", ObjectivePredicate.SaboteurDelay,
                    "Keep the elevator dead for eight minutes. Then make sure you're on it.", delay: 480f),
            };

            // ---------------------------------------------------------------- the cast
            var marco = Profile(overwrite, "npc_marco", p =>
            {
                p.displayName = "Marco Reyes";
                p.shortBio = "Maintenance contractor. Was fixing the boiler when the lights died.";
                p.archetype = AgentArchetype.Mechanic;
                p.personalityTraits = new[] { "practical", "blunt", "fair dealer" };
                p.conversationStyle = "Short, practical sentences. Thinks in trades: 'You help me, I help you.' Occasional Spanish exclamations.";
                p.signatureColor = new Color(0.95f, 0.55f, 0.15f);
                Params(p, risk: 0.5f, loyalty: 0.6f, truth: 0.8f, lambda: 2.5f, theta: 0.10f);
                p.saboteurEligible = true;
                p.initialRelationships = new[] { Rel("npc_kade", -10) };
                p.privateObjectivePool = new[] { o["obj_marco_generator"], o["obj_marco_escape"] };
                p.roomPreferences = new[] { Room("Generator", 3), Room("Storage", 2), Room("Lobby", 1.5f) };
                p.barks = new[] { "That generator won't fix itself.", "Got something to trade?", "Ay, this place is falling apart." };
            });
            var iris = Profile(overwrite, "npc_iris", p =>
            {
                p.displayName = "Dr. Iris Chen";
                p.shortBio = "Forensic accountant in town for a conference. Notices everything.";
                p.archetype = AgentArchetype.Analyst;
                p.personalityTraits = new[] { "methodical", "skeptical", "precise" };
                p.conversationStyle = "Precise and measured. Asks for proof. Often says 'Show me.'";
                p.signatureColor = new Color(0.35f, 0.7f, 1f);
                Params(p, risk: 0.3f, loyalty: 0.5f, truth: 0.95f, lambda: 4f, theta: 0.20f);
                p.saboteurEligible = false;
                p.initialRelationships = new[] { Rel("npc_tomas", 20), Rel("npc_vivian", -10) };
                p.privateObjectivePool = new[] { o["obj_iris_evidence"], o["obj_iris_escape"] };
                p.roomPreferences = new[] { Room("Security", 3), Room("Lobby", 2), Room("Lounge", 1) };
                p.barks = new[] { "Claims are cheap. Evidence isn't.", "Something here doesn't add up.", "Show me." };
            });
            var vivian = Profile(overwrite, "npc_vivian", p =>
            {
                p.displayName = "Vivian Sloane";
                p.shortBio = "Socialite and regular guest. Knows the staff by name, and their secrets.";
                p.archetype = AgentArchetype.Charmer;
                p.personalityTraits = new[] { "charming", "perceptive", "calculating" };
                p.conversationStyle = "Warm and flattering, calls people 'darling'. Deflects hard questions with a smile.";
                p.signatureColor = new Color(0.9f, 0.2f, 0.35f);
                Params(p, risk: 0.6f, loyalty: 0.3f, truth: 0.4f, lambda: 2f, theta: 0.0f);
                p.saboteurEligible = true;
                p.initialRelationships = new[] { Rel(CharacterIdentity.PlayerId, 10) };
                p.privateObjectivePool = new[] { o["obj_vivian_escape"], o["obj_vivian_keycard"] };
                p.roomPreferences = new[] { Room("Lounge", 3), Room("Lobby", 3) };
                p.barks = new[] { "Don't look so worried, darling.", "I always land on my feet.", "We should stick together, you and I." };
            });
            var tomas = Profile(overwrite, "npc_tomas", p =>
            {
                p.displayName = "Tomas Brandt";
                p.shortBio = "Retired firefighter and Iris's oldest friend. Promised her family he'd get her home.";
                p.archetype = AgentArchetype.Protector;
                p.personalityTraits = new[] { "protective", "stubborn", "honest" };
                p.conversationStyle = "Few words, gruff but kind. Brings every conversation back to Iris's safety.";
                p.signatureColor = new Color(0.45f, 0.75f, 0.35f);
                Params(p, risk: 0.4f, loyalty: 0.95f, truth: 0.8f, lambda: 2f, theta: 0.15f);
                p.saboteurEligible = false;
                p.bondedCharacterId = "npc_iris";
                p.initialRelationships = new[] { Rel("npc_iris", 40) };
                p.privateObjectivePool = new[] { o["obj_tomas_iris"], o["obj_tomas_fuse"] };
                p.roomPreferences = new[] { Room("Lobby", 2), Room("Security", 1.5f), Room("Storage", 1) };
                p.barks = new[] { "Where's Iris?", "Stay calm. Panic gets people hurt.", "I keep my word. Do you?" };
            });
            var kade = Profile(overwrite, "npc_kade", p =>
            {
                p.displayName = "Kade Mercer";
                p.shortBio = "Courier who was 'just delivering a package' to the top floor.";
                p.archetype = AgentArchetype.Opportunist;
                p.personalityTraits = new[] { "restless", "adaptable", "self-serving" };
                p.conversationStyle = "Fast-talking and sarcastic. Switches sides openly: 'Nothing personal.'";
                p.signatureColor = new Color(0.7f, 0.5f, 0.95f);
                Params(p, risk: 0.8f, loyalty: 0.2f, truth: 0.6f, lambda: 1.2f, theta: 0.05f);
                p.saboteurEligible = true;
                p.initialRelationships = new[] { Rel("npc_marco", -25) };
                p.privateObjectivePool = new[] { o["obj_kade_escape"], o["obj_kade_rival"] };
                p.roomPreferences = new[] { Room("Lobby", 2), Room("Storage", 2), Room("Lounge", 1.5f), Room("Generator", 1) };
                p.barks = new[] { "Nothing personal.", "I go where the odds are.", "Three seats, six people. Do the math." };
            });

            cast = new[] { marco, iris, vivian, tomas, kade };

            // ---------------------------------------------------------------- round config
            config = AssetDatabase.LoadAssetAtPath<RoundConfig>(RoundConfigPath);
            bool isNew = config == null;
            if (isNew)
            {
                config = ScriptableObject.CreateInstance<RoundConfig>();
                AssetDatabase.CreateAsset(config, RoundConfigPath);
            }
            if (isNew || overwrite)
            {
                config.enableSaboteur = true;
                config.saboteurObjective = o["obj_saboteur_delay"];
                config.relationshipJitter = 10;
                config.writeLogsToDisk = true;
                EditorUtility.SetDirty(config);
            }
            AssetDatabase.SaveAssets();
        }

        // ---------------------------------------------------------------- helpers

        private static ObjectiveDefinition Objective(bool overwrite, string id, ObjectivePredicate predicate, string description,
                                                     string characterId = "", string itemId = "", string taskId = "",
                                                     bool requireSelf = false, float delay = 480f)
        {
            string path = $"{ObjectiveDir}/{id}.asset";
            var obj = AssetDatabase.LoadAssetAtPath<ObjectiveDefinition>(path);
            bool isNew = obj == null;
            if (isNew)
            {
                obj = ScriptableObject.CreateInstance<ObjectiveDefinition>();
                AssetDatabase.CreateAsset(obj, path);
            }
            if (!isNew && !overwrite) return obj;

            obj.objectiveId = id;
            obj.predicate = predicate;
            obj.description = description;
            obj.characterId = characterId;
            obj.itemId = itemId;
            obj.taskId = taskId;
            obj.requireSelf = requireSelf;
            obj.delaySeconds = delay;
            EditorUtility.SetDirty(obj);
            return obj;
        }

        private static AgentProfile Profile(bool overwrite, string id, System.Action<AgentProfile> fill)
        {
            string path = $"{AgentDir}/{id}.asset";
            var p = AssetDatabase.LoadAssetAtPath<AgentProfile>(path);
            bool isNew = p == null;
            if (isNew)
            {
                p = ScriptableObject.CreateInstance<AgentProfile>();
                AssetDatabase.CreateAsset(p, path);
            }
            if (!isNew && !overwrite) return p;

            p.agentId = id;
            p.dwellSeconds = new Vector2(4f, 10f);
            fill(p);
            EditorUtility.SetDirty(p);
            return p;
        }

        private static void Params(AgentProfile p, float risk, float loyalty, float truth, float lambda, float theta)
        {
            p.riskTolerance = risk; p.loyalty = loyalty; p.truthfulness = truth;
            p.rationalityLambda = lambda; p.voteThreshold = theta;
        }

        private static RelationshipBias Rel(string id, int bias) => new RelationshipBias { characterId = id, trustBias = bias };
        private static RoomPreference Room(string id, float w) => new RoomPreference { roomId = id, weight = w };

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}

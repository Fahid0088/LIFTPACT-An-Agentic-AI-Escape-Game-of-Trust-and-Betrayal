using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.World;

namespace LiftPact.Agents.Memory
{
    /// <summary>
    /// Memory tags are typed strings: "char:npc_marco", "item:elevator_fuse", "room:Lobby", "event:ItemGiven",
    /// "task:restore_power", "door:door_generator", "promise:p_1", "insight:helpful".
    /// Relevance is a weighted Jaccard similarity between a query's tags and a memory's tags.
    /// </summary>
    public static class MemoryTags
    {
        public static string Char(string id) => "char:" + id;
        public static string Item(string id) => "item:" + id;
        public static string Room(string id) => "room:" + id;
        public static string Event(WorldEventType t) => "event:" + t;
        public static string Task(string id) => "task:" + id;
        public static string Door(string id) => "door:" + id;
        public static string Promise(string id) => "promise:" + id;

        /// <summary>Concrete entities matter more than context (where / what kind of event).</summary>
        public static float Weight(string tag)
        {
            if (tag.StartsWith("char:") || tag.StartsWith("item:") || tag.StartsWith("task:") ||
                tag.StartsWith("promise:") || tag.StartsWith("door:")) return 1f;
            if (tag.StartsWith("insight:")) return 0.75f;
            return 0.5f; // room:, event:
        }

        /// <summary>Tags used for A-Mem linking (context tags like room/event are too common to link on).</summary>
        public static bool IsEntity(string tag) => Weight(tag) >= 1f;

        public static float WeightedJaccard(ICollection<string> a, ICollection<string> b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0) return 0f;
            float inter = 0f, union = 0f;
            foreach (var t in a.Union(b))
            {
                float w = Weight(t);
                union += w;
                if (a.Contains(t) && b.Contains(t)) inter += w;
            }
            return union <= 0f ? 0f : inter / union;
        }

        /// <summary>
        /// Turns loose debug input ("player, elevator_fuse, Lobby") into typed tags using what the world knows.
        /// Already-typed tags ("char:npc_iris") pass through unchanged.
        /// </summary>
        public static List<string> FromLooseTerms(string input, WorldState world)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(input)) return result;
            var characters = new HashSet<string>(world.AllCharacters);

            foreach (var raw in input.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string term = raw.Trim();
                if (term.Contains(":")) { result.Add(term); continue; }
                if (characters.Contains(term)) result.Add(Char(term));
                else if (world.GetItem(term) != null) result.Add(Item(term));
                else if (Enum.TryParse<WorldEventType>(term, out var t)) result.Add(Event(t));
                else if (RoomZone.All.Any(z => z.RoomId == term)) result.Add(Room(term));
                else if (term.StartsWith("door_")) result.Add(Door(term));
                else result.Add(Task(term)); // repair task ids (restore_power, install_fuse, ...)
            }
            return result.Distinct().ToList();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.World;

namespace LiftPact.Agents.Memory
{
    /// <summary>What an agent believes about where things are (from its own memories and what it sees), not the truth.</summary>
    [Serializable]
    public class ItemFact
    {
        public string itemId;
        public string holderId;   // who has it, as far as I know (null = lying somewhere / unknown)
        public string roomId;     // where it lies, as far as I know (null = unknown)
        public bool installed;
        public float time;
        public string source;     // "seen", "witnessed", "told"
    }

    /// <summary>
    /// The agent's working picture of the floor: item whereabouts, where it last saw each character, and when it
    /// last visited each room. Built only from its own perception (witness-gated), so it can be stale or wrong.
    /// The planner uses it to decide where to look and whom to ask.
    /// </summary>
    public class SituationKnowledge
    {
        private readonly Dictionary<string, ItemFact> items = new Dictionary<string, ItemFact>();
        private readonly Dictionary<string, (string room, float time)> lastSeen = new Dictionary<string, (string, float)>();
        private readonly Dictionary<string, float> visits = new Dictionary<string, float>();

        public IEnumerable<ItemFact> Items => items.Values;
        public ItemFact Item(string id) => id != null && items.TryGetValue(id, out var f) ? f : null;
        public string LastSeenRoom(string characterId) => characterId != null && lastSeen.TryGetValue(characterId, out var s) ? s.room : null;
        public float LastVisit(string roomId) => roomId != null && visits.TryGetValue(roomId, out var t) ? t : -1f;
        public IEnumerable<string> KnownPeopleIn(string roomId) => lastSeen.Where(kv => kv.Value.room == roomId).Select(kv => kv.Key);

        public void SetItem(string itemId, string holder, string room, bool installed, float time, string source)
        {
            if (string.IsNullOrEmpty(itemId)) return;
            items[itemId] = new ItemFact { itemId = itemId, holderId = holder, roomId = room, installed = installed, time = time, source = source };
        }

        public void Saw(string characterId, string roomId, float time)
        {
            if (!string.IsNullOrEmpty(characterId) && roomId != null) lastSeen[characterId] = (roomId, time);
        }

        /// <summary>I looked and they weren't there: I no longer know where they are.</summary>
        public void Forget(string characterId)
        {
            if (characterId != null) lastSeen.Remove(characterId);
        }

        public void Visited(string roomId, float time)
        {
            if (roomId != null) visits[roomId] = time;
        }

        /// <summary>Updates the picture from one of my own memories.</summary>
        public void FromMemory(AgentMemory m)
        {
            string item = Tag(m, "item:"), room = Tag(m, "room:");
            if (m.source == MemorySource.Witnessed && m.actorId != null && room != null && m.eventType != WorldEventType.ItemSeen)
                Saw(m.actorId, room, m.gameTime);
            switch (m.eventType)
            {
                case WorldEventType.ItemPickedUp: SetItem(item, m.actorId, null, false, m.gameTime, "witnessed"); break;
                case WorldEventType.ItemGiven: SetItem(item, m.targetId, null, false, m.gameTime, "witnessed"); break;
                case WorldEventType.ItemDropped: SetItem(item, null, room, false, m.gameTime, "witnessed"); break;
                case WorldEventType.ItemInstalled: SetItem(item, null, null, true, m.gameTime, "witnessed"); break;
                case WorldEventType.RoomEntered: Saw(m.actorId, room, m.gameTime); break;
            }
        }

        private static string Tag(AgentMemory m, string prefix) => m.tags.FirstOrDefault(t => t.StartsWith(prefix))?.Substring(prefix.Length);
    }
}

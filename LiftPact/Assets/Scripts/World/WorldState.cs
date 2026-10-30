using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LiftPact.World
{
    /// <summary>
    /// THE AUTHORITATIVE GAME TRUTH.
    /// Who holds which item, which doors are locked, which repairs are done, who is in which room.
    /// Every change goes through a Try* method that validates the request and publishes a WorldEvent.
    /// Players and (later) AI agents use exactly the same methods, so an LLM can never bypass the rules:
    /// it can only *request* an action, and these methods decide whether it happens.
    /// </summary>
    public class WorldState
    {
        public class ItemRecord
        {
            public string itemId;
            public string displayName;
            public bool isEvidence;
            public string holderId;     // character holding it, or null when lying in the world
            public string roomId;       // room it lies in (only meaningful when holderId == null)
            public string installedIn;  // repair station id once installed, otherwise null
            public bool discovered;     // has anyone picked it up yet (for EvidenceDiscovered)
        }

        public class DoorRecord
        {
            public string doorId;
            public string displayName;
            public bool locked;
            public string roomId;       // room the door leads into
        }

        private readonly WorldEventBus events;
        private readonly Dictionary<string, ItemRecord> items = new Dictionary<string, ItemRecord>();
        private readonly Dictionary<string, DoorRecord> doors = new Dictionary<string, DoorRecord>();
        private readonly Dictionary<string, string> characterRooms = new Dictionary<string, string>();
        private readonly Dictionary<string, string> characterNames = new Dictionary<string, string>();
        private readonly HashSet<string> flags = new HashSet<string>();

        public WorldState(WorldEventBus events)
        {
            this.events = events;
        }

        // ------------------------------------------------------------------ characters

        public void RegisterCharacter(string characterId, string displayName)
        {
            characterNames[characterId] = displayName;
            if (!characterRooms.ContainsKey(characterId)) characterRooms[characterId] = null;
        }

        public string GetDisplayName(string characterId)
        {
            return characterId != null && characterNames.TryGetValue(characterId, out var n) ? n : characterId;
        }

        public IEnumerable<string> AllCharacters => characterNames.Keys;

        public string GetCharacterRoom(string characterId)
        {
            return characterRooms.TryGetValue(characterId, out var room) ? room : null;
        }

        public void SetCharacterRoom(string characterId, string roomId)
        {
            if (GetCharacterRoom(characterId) == roomId) return;
            characterRooms[characterId] = roomId;
            if (roomId == null) return;

            Publish(new WorldEvent
            {
                type = WorldEventType.RoomEntered,
                actorId = characterId,
                roomId = roomId,
                description = $"{GetDisplayName(characterId)} entered {roomId}."
            });
        }

        public List<string> GetCharactersInRoom(string roomId)
        {
            return characterRooms.Where(kv => kv.Value == roomId).Select(kv => kv.Key).ToList();
        }

        // ------------------------------------------------------------------ items

        public void RegisterItem(string itemId, string displayName, bool isEvidence, string roomId)
        {
            items[itemId] = new ItemRecord
            {
                itemId = itemId, displayName = displayName, isEvidence = isEvidence, roomId = roomId
            };
        }

        public ItemRecord GetItem(string itemId)
        {
            return itemId != null && items.TryGetValue(itemId, out var r) ? r : null;
        }

        public IEnumerable<ItemRecord> AllItems => items.Values;

        public bool HasItem(string characterId, string itemId)
        {
            var item = GetItem(itemId);
            return item != null && item.holderId == characterId;
        }

        public List<ItemRecord> GetItemsHeldBy(string characterId)
        {
            return items.Values.Where(i => i.holderId == characterId).ToList();
        }

        /// <summary>
        /// Scenario setup only (before anyone acts): the character starts the round carrying the item. No event is
        /// published — nobody saw it happen; the holder simply has it (its own inventory reads this truth).
        /// </summary>
        public bool AssignStartingItem(string itemId, string characterId)
        {
            var item = GetItem(itemId);
            if (item == null || item.installedIn != null || !characterNames.ContainsKey(characterId)) return false;
            item.holderId = characterId;
            item.roomId = null;
            item.discovered = true;
            return true;
        }

        public bool TryPickUpItem(string characterId, string itemId, out string reason)
        {
            var item = GetItem(itemId);
            if (item == null) { reason = $"Item '{itemId}' does not exist."; return false; }
            if (item.installedIn != null) { reason = $"{item.displayName} is installed and cannot be taken."; return false; }
            if (item.holderId != null) { reason = $"{item.displayName} is held by {GetDisplayName(item.holderId)}."; return false; }
            if (item.roomId != null && GetCharacterRoom(characterId) != item.roomId)
            { reason = $"{GetDisplayName(characterId)} is not in {item.roomId}."; return false; }

            string room = item.roomId;
            item.holderId = characterId;
            item.roomId = null;

            Publish(new WorldEvent
            {
                type = WorldEventType.ItemPickedUp,
                actorId = characterId, itemId = itemId, roomId = room,
                description = $"{GetDisplayName(characterId)} picked up {item.displayName}."
            });

            if (item.isEvidence && !item.discovered)
            {
                Publish(new WorldEvent
                {
                    type = WorldEventType.EvidenceDiscovered,
                    actorId = characterId, itemId = itemId, roomId = room,
                    description = $"{GetDisplayName(characterId)} discovered evidence: {item.displayName}."
                });
            }
            item.discovered = true;
            reason = null;
            return true;
        }

        public bool TryGiveItem(string fromId, string toId, string itemId, out string reason)
        {
            var item = GetItem(itemId);
            if (item == null) { reason = $"Item '{itemId}' does not exist."; return false; }
            if (item.holderId != fromId) { reason = $"{GetDisplayName(fromId)} does not have {item.displayName}."; return false; }
            if (!characterNames.ContainsKey(toId)) { reason = $"Unknown character '{toId}'."; return false; }
            string room = GetCharacterRoom(fromId);
            if (room == null || room != GetCharacterRoom(toId))
            { reason = $"{GetDisplayName(toId)} is not in the same room."; return false; }

            item.holderId = toId;
            Publish(new WorldEvent
            {
                type = WorldEventType.ItemGiven,
                actorId = fromId, targetId = toId, itemId = itemId, roomId = room,
                description = $"{GetDisplayName(fromId)} gave {item.displayName} to {GetDisplayName(toId)}."
            });
            reason = null;
            return true;
        }

        /// <summary>Puts a held item down in the character's current room (used to hide things).</summary>
        public bool TryDropItem(string characterId, string itemId, out string reason)
        {
            var item = GetItem(itemId);
            if (item == null) { reason = $"Item '{itemId}' does not exist."; return false; }
            if (item.holderId != characterId) { reason = $"{GetDisplayName(characterId)} does not have {item.displayName}."; return false; }
            string room = GetCharacterRoom(characterId);
            if (room == null) { reason = "Not in a room."; return false; }

            item.holderId = null;
            item.roomId = room;
            Publish(new WorldEvent
            {
                type = WorldEventType.ItemDropped,
                actorId = characterId, itemId = itemId, roomId = room,
                description = $"{GetDisplayName(characterId)} put down {item.displayName}."
            });
            reason = null;
            return true;
        }

        /// <summary>Consumes a held item into a repair station (e.g. installing a fuse).</summary>
        public bool TryInstallItem(string characterId, string itemId, string stationId, string roomId, out string reason)
        {
            var item = GetItem(itemId);
            if (item == null) { reason = $"Item '{itemId}' does not exist."; return false; }
            if (item.holderId != characterId) { reason = $"{GetDisplayName(characterId)} does not have {item.displayName}."; return false; }

            item.holderId = null;
            item.installedIn = stationId;
            Publish(new WorldEvent
            {
                type = WorldEventType.ItemInstalled,
                actorId = characterId, targetId = stationId, itemId = itemId, roomId = roomId,
                description = $"{GetDisplayName(characterId)} installed {item.displayName} in {stationId}."
            });
            reason = null;
            return true;
        }

        // ------------------------------------------------------------------ doors

        public void RegisterDoor(string doorId, string displayName, bool locked, string roomId)
        {
            doors[doorId] = new DoorRecord { doorId = doorId, displayName = displayName, locked = locked, roomId = roomId };
        }

        public DoorRecord GetDoor(string doorId)
        {
            return doorId != null && doors.TryGetValue(doorId, out var d) ? d : null;
        }

        public bool IsDoorLocked(string doorId)
        {
            return doors.TryGetValue(doorId, out var d) && d.locked;
        }

        /// <param name="requiredItemId">Item the character must hold, or null if no item is needed.</param>
        public bool TryUnlockDoor(string characterId, string doorId, string requiredItemId, out string reason)
        {
            if (!doors.TryGetValue(doorId, out var door)) { reason = $"Door '{doorId}' does not exist."; return false; }
            if (!door.locked) { reason = null; return true; }

            if (requiredItemId != null && !HasItem(characterId, requiredItemId))
            {
                var needed = GetItem(requiredItemId);
                reason = $"{door.displayName} is locked. Requires {needed?.displayName ?? requiredItemId}.";
                Publish(new WorldEvent
                {
                    type = WorldEventType.DoorUnlockFailed,
                    actorId = characterId, targetId = doorId, itemId = requiredItemId,
                    roomId = GetCharacterRoom(characterId), description = reason
                });
                return false;
            }

            door.locked = false;
            Publish(new WorldEvent
            {
                type = WorldEventType.DoorUnlocked,
                actorId = characterId, targetId = doorId, itemId = requiredItemId,
                roomId = GetCharacterRoom(characterId),
                description = $"{GetDisplayName(characterId)} unlocked {door.displayName}."
            });
            reason = null;
            return true;
        }

        // ------------------------------------------------------------------ flags / repairs

        public bool HasFlag(string flag) => flags.Contains(flag);
        /// <summary>Engine-side phase flags (e.g. the finale opens the vote).</summary>
        public void SetFlag(string flag) => flags.Add(flag);

        public IEnumerable<string> Flags => flags;

        public void CompleteRepair(string characterId, string taskId, string taskName, string roomId)
        {
            if (!flags.Add(taskId)) return;
            Publish(new WorldEvent
            {
                type = WorldEventType.RepairCompleted,
                actorId = characterId, targetId = taskId, roomId = roomId, isPublic = true,
                description = $"{GetDisplayName(characterId)} completed repair: {taskName}."
            });
        }

        public void MarkElevatorOperational()
        {
            if (!flags.Add(WorldFlags.ElevatorOperational)) return;
            Publish(new WorldEvent
            {
                type = WorldEventType.ElevatorOperational, isPublic = true, roomId = "Lobby",
                description = "The elevator is operational. Only three can leave."
            });
        }

        /// <summary>Records a rejected action request. Agents will receive this as their tool result.</summary>
        public void RecordRejectedAction(string characterId, string action, string reason)
        {
            Publish(new WorldEvent
            {
                type = WorldEventType.ActionRejected,
                actorId = characterId, roomId = GetCharacterRoom(characterId),
                description = $"Rejected {action} by {GetDisplayName(characterId)}: {reason}"
            });
        }

        // ------------------------------------------------------------------ helpers

        private void Publish(WorldEvent e)
        {
            if (e.roomId != null) e.witnesses = GetCharactersInRoom(e.roomId);
            events.Publish(e);
        }

        public string BuildDebugReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("<b>CHARACTERS</b>");
            foreach (var kv in characterRooms)
                sb.AppendLine($"  {GetDisplayName(kv.Key)} @ {kv.Value ?? "?"}");

            sb.AppendLine("<b>ITEMS</b>");
            foreach (var i in items.Values)
            {
                string where = i.installedIn != null ? $"installed in {i.installedIn}"
                             : i.holderId != null ? $"held by {GetDisplayName(i.holderId)}"
                             : $"in {i.roomId}";
                sb.AppendLine($"  {i.displayName}{(i.isEvidence ? " [evidence]" : "")}: {where}");
            }

            sb.AppendLine("<b>DOORS</b>");
            foreach (var d in doors.Values)
                sb.AppendLine($"  {d.displayName}: {(d.locked ? "LOCKED" : "unlocked")}");

            sb.AppendLine("<b>FLAGS</b>");
            sb.AppendLine("  " + (flags.Count == 0 ? "(none)" : string.Join(", ", flags)));
            return sb.ToString();
        }
    }

    /// <summary>Well-known flag ids so systems don't scatter magic strings.</summary>
    public static class WorldFlags
    {
        public const string ElevatorOperational = "elevator_operational";
        /// <summary>Set by the finale (Phase 8): only then is the Vote tool legal.</summary>
        public const string VoteOpen = "vote_open";
    }
}

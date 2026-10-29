using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Interaction;

namespace LiftPact.World
{
    /// <summary>
    /// Where things are, by id: repair stations, doors, item visuals, characters and room anchors.
    /// Agent tools refer to ids ("install_fuse", "door_generator", "npc_marco"); this registry turns them into
    /// positions and operables. Pure lookup — the truth about state still lives in WorldState.
    /// </summary>
    public class WorldObjectRegistry
    {
        public const string Station = "station", Door = "door", Item = "item", Character = "character";

        public class Entry
        {
            public string id;
            public string kind;
            public Func<Vector3> position;
            /// <summary>Room an agent must be in to operate it (stations: their room; doors: the approach side).</summary>
            public string roomId;
            public IOperable operable;
            /// <summary>Doors: the room behind the door.</summary>
            public string leadsToRoomId;
        }

        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private readonly Dictionary<string, Vector3> roomAnchors = new Dictionary<string, Vector3>();

        public void Register(string id, string kind, Func<Vector3> position, string roomId = null, IOperable operable = null,
                             string leadsToRoomId = null)
        {
            if (string.IsNullOrEmpty(id)) return;
            entries[kind + ":" + id] = new Entry { id = id, kind = kind, position = position, roomId = roomId, operable = operable,
                                                   leadsToRoomId = leadsToRoomId };
        }

        /// <summary>A room is accessible unless a still-locked door leads into it.</summary>
        public bool IsRoomAccessible(string roomId) =>
            !OfKind(Door).Any(d => d.leadsToRoomId == roomId && d.operable != null && !d.operable.IsDone);

        public Entry LockedDoorInto(string roomId) =>
            OfKind(Door).FirstOrDefault(d => d.leadsToRoomId == roomId && d.operable != null && !d.operable.IsDone);

        public Entry Get(string kind, string id) => id != null && entries.TryGetValue(kind + ":" + id, out var e) ? e : null;
        public IEnumerable<Entry> OfKind(string kind) => entries.Values.Where(e => e.kind == kind).OrderBy(e => e.id, StringComparer.Ordinal);
        public IOperable Operable(string id) => (Get(Station, id) ?? Get(Door, id))?.operable;
        public Entry OperableEntry(string id) => Get(Station, id) ?? Get(Door, id);

        public void RegisterRoomAnchor(string roomId, Vector3 position) => roomAnchors[roomId] = position;

        /// <summary>A walkable spot inside a room: registered anchor, else the first point of interest, else the room centre.</summary>
        public Vector3? RoomAnchor(string roomId)
        {
            if (roomId == null) return null;
            if (roomAnchors.TryGetValue(roomId, out var p)) return p;
            var poi = PointOfInterest.All.Where(x => x.RoomId == roomId).OrderBy(x => x.PoiId, StringComparer.Ordinal).FirstOrDefault();
            if (poi != null) return poi.transform.position;
            var zone = RoomZone.All.FirstOrDefault(z => z.RoomId == roomId);
            return zone != null ? zone.transform.position - Vector3.up * 1.5f : (Vector3?)null;
        }

        public IEnumerable<string> Rooms =>
            roomAnchors.Keys.Concat(RoomZone.All.Select(z => z.RoomId)).Distinct().OrderBy(r => r, StringComparer.Ordinal);
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiftPact.World
{
    /// <summary>
    /// Central stream of WorldEvents. Assigns ids/timestamps, keeps the full history for logging,
    /// metrics and the ending explanation, and notifies subscribers (memory, promises, trust, UI...).
    /// Events published from INSIDE a handler (e.g. a promise verdict caused by an ItemGiven) are queued and
    /// dispatched after the current event has reached every subscriber, so everyone sees causes before effects.
    /// </summary>
    public class WorldEventBus
    {
        public event Action<WorldEvent> OnEvent;

        private readonly List<WorldEvent> history = new List<WorldEvent>();
        private readonly Queue<WorldEvent> pending = new Queue<WorldEvent>();
        private readonly Func<float> clock;
        private int nextId = 1;
        private bool dispatching;

        public IReadOnlyList<WorldEvent> History => history;

        /// <summary>Set false to hide noisy events (like RoomEntered) from the Unity console.</summary>
        public bool logRoomEntered = false;

        public WorldEventBus(Func<float> clock)
        {
            this.clock = clock;
        }

        /// <summary>Assigns id + time immediately; dispatch happens now, or right after the current dispatch.</summary>
        public WorldEvent Publish(WorldEvent e)
        {
            e.eventId = $"evt_{nextId++:0000}";
            e.gameTime = clock();
            pending.Enqueue(e);
            if (dispatching) return e;

            dispatching = true;
            try
            {
                while (pending.Count > 0) Dispatch(pending.Dequeue());
            }
            finally
            {
                dispatching = false;
            }
            return e;
        }

        private void Dispatch(WorldEvent e)
        {
            history.Add(e);

            if (e.type != WorldEventType.RoomEntered || logRoomEntered)
                Debug.Log($"[LIFTPACT][Event] {e}");

            // One faulty subscriber must not stop the others or corrupt the world.
            if (OnEvent == null) return;
            foreach (Action<WorldEvent> handler in OnEvent.GetInvocationList())
            {
                try { handler(e); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }
    }
}

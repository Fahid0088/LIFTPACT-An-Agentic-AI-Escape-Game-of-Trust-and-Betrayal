using System.Collections.Generic;
using LiftPact.World;

namespace LiftPact.Core
{
    /// <summary>
    /// Public-goods bookkeeping (engine truth, for the Inspector, metrics and the finale): who actually contributed
    /// to fixing the elevator. Repairs count 1, installing an item 0.5, handing an item to someone 0.25.
    /// Agents do NOT read this; they judge contributions from their own memories (trust evidence).
    /// </summary>
    public class ContributionTracker
    {
        private readonly Dictionary<string, float> scores = new Dictionary<string, float>();
        private readonly Dictionary<string, int> repairs = new Dictionary<string, int>();

        public ContributionTracker(WorldEventBus bus) => bus.OnEvent += OnEvent;

        public float Score(string id) => id != null && scores.TryGetValue(id, out var s) ? s : 0f;
        public int Repairs(string id) => id != null && repairs.TryGetValue(id, out var r) ? r : 0;

        private void OnEvent(WorldEvent e)
        {
            switch (e.type)
            {
                case WorldEventType.RepairCompleted:
                    Add(e.actorId, 1f);
                    repairs[e.actorId] = Repairs(e.actorId) + 1;
                    break;
                case WorldEventType.ItemInstalled: Add(e.actorId, 0.5f); break;
                case WorldEventType.ItemGiven: Add(e.actorId, 0.25f); break;
            }
        }

        private void Add(string id, float v)
        {
            if (!string.IsNullOrEmpty(id)) scores[id] = Score(id) + v;
        }
    }
}

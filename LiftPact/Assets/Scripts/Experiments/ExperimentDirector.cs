using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using LiftPact.Core;
using LiftPact.Experiments.Personas;
using LiftPact.Items;
using LiftPact.World;

namespace LiftPact.Experiments
{
    /// <summary>
    /// Runs ONE experimental round (added by RoundManager when Experiment.Current is set): time scale, scenario
    /// starting items, the scripted persona on the player body, the end condition (roundSeconds or elevator
    /// operational), then one CSV row + a "round_metrics" log line. Runs after every other script.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class ExperimentDirector : MonoBehaviour
    {
        public static event Action<RoundMetrics> RoundFinished;

        public bool Done { get; private set; }
        public RoundMetrics Result { get; private set; }
        public PersonaDriver Persona { get; private set; }

        private RoundManager round;
        private ExperimentSettings settings;
        private float realStart;
        private int deals, sales;
        private string itemRooms = "";

        private void Awake()
        {
            round = GetComponent<RoundManager>();
            settings = round.Experiment;
            round.Logger.Logged += OnLogged;
            Time.timeScale = settings.timeScale;
            Time.captureDeltaTime = settings.frameStep;
            realStart = Time.realtimeSinceStartup;
        }

        private void OnLogged(string category, string json)
        {
            if (category != "deal") return;
            deals++;
            if (json.Contains("\"option\":\"sale\"")) sales++;
        }

        private IEnumerator Start()
        {
            // Items register in PickupItem.Start; a component added at runtime is not guaranteed to start after
            // them, so the scenario is applied one frame later (before anyone could act on the item).
            yield return null;
            var world = round.World;
            itemRooms = string.Join(";", world.AllItems.OrderBy(i => i.itemId, StringComparer.Ordinal).Select(i => $"{i.itemId}@{i.roomId}"));

            foreach (var (itemId, holderId) in ScenarioSetup.StartingItems(round.Setup, settings))
            {
                if (!world.AssignStartingItem(itemId, holderId))
                {
                    Debug.LogError($"[LIFTPACT EXPERIMENT] Could not give the starting item {itemId} to {holderId}.");
                    continue;
                }
                foreach (var visual in FindObjectsByType<PickupItem>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(v => v.Item != null && v.Item.itemId == itemId))
                    visual.gameObject.SetActive(false);
                round.Scenario.startingItems.Add($"{itemId}>{holderId}");
            }
            round.Logger.Log("scenario_items", round.Scenario);

            if (settings.persona != PersonaKind.None)
            {
                var player = FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).FirstOrDefault(c => c.CharacterId == CharacterIdentity.PlayerId);
                if (player != null)
                {
                    Persona = player.gameObject.AddComponent<PersonaDriver>();
                    Persona.Begin(settings.persona, round);
                }
            }
        }

        private void Update()
        {
            if (Done) return;
            string reason = round.World.HasFlag(WorldFlags.ElevatorOperational) ? "elevator_operational"
                          : round.GameTime >= settings.roundSeconds ? "time" : null;
            if (reason != null) Finish(reason);
        }

        private void Finish(string reason)
        {
            Done = true;
            if (Persona != null) Persona.StopAllCoroutines();
            Result = RoundMetrics.Compute(round, settings, Persona, itemRooms, deals, sales, reason, Time.realtimeSinceStartup - realStart);
            round.Logger.Log("round_metrics", Result);
            if (!string.IsNullOrEmpty(settings.outputDir))
            {
                try { RoundMetrics.AppendCsv(Path.Combine(settings.outputDir, settings.runId + ".csv"), Result); }
                catch (Exception ex) { Debug.LogError("[LIFTPACT] Could not write the results CSV: " + ex.Message); }
            }
            Debug.Log($"[LIFTPACT EXPERIMENT] {settings.CellKey} done ({reason}, {round.GameTime:0}s game, {Result.realSeconds:0.0}s real): " +
                      $"ER={Result.ER:0.00} DL={Result.DL:0.0} RR={Result.RR:0.00} BVSproxy={Result.bvsProxyMean:0.00} trades={Result.npcTrades} sales={Result.npcSales}");
            RoundFinished?.Invoke(Result);
        }

        private void OnDestroy()
        {
            if (round != null && round.Logger != null) round.Logger.Logged -= OnLogged;
            Time.timeScale = 1f;
            Time.captureDeltaTime = 0f;
        }
    }
}

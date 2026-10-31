using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.Player;
using LiftPact.Tasks;
using LiftPact.UI;
using LiftPact.World;

namespace LiftPact.Finale
{
    public enum FinaleStage { Running, Assembly, Pitch, Accusation, Endorsement, Vote, Boarding, Results }

    /// <summary>
    /// Normal play's finale (experiments run the same FinaleEngine without staging, see ExperimentDirector):
    /// the floor seals at RoundSeconds with the elevator dial from 3:00. ElevatorOperational → PA line → NPCs walk to the
    /// Lobby → vote opens → Pitch (one message per NPC, each NPC makes one pre-vote decision) → Accusation → Endorsement →
    /// Vote (cards flip one by one) → FinalizeRound + seats → Boarding → results certificate.
    /// Every step can be skipped in Research mode (Space). The engine computes and records all outcomes.
    /// </summary>
    public class FinaleDirector : MonoBehaviour
    {
        public static FinaleDirector Instance { get; private set; }

        [SerializeField] private UITheme theme;
        [SerializeField] private float pitchSeconds = 60f;
        [SerializeField] private float assemblyTimeout = 25f;
        [SerializeField] private float cardSeconds = 1.6f;
        [SerializeField] private float boardingSeconds = 8f;

        public FinaleStage Stage { get; private set; } = FinaleStage.Running;
        public FinaleView View { get; private set; }
        public FinaleEngine Engine { get; private set; }
        public RoundResult Result { get; private set; }
        public bool Active => !Experiment.IsActive;

        private RoundManager round;
        private bool skip;

        public void Configure(UITheme uiTheme) => theme = uiTheme;

        /// <summary>Research mode, tests: end the current timed step now.</summary>
        public void SkipStep() => skip = true;

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            if (!Active) return;   // experiments: ExperimentDirector runs the engine directly
            round = RoundManager.Instance;
            View = FinaleView.Build(theme != null ? theme : UITheme.CreateRuntimeDefault());
            View.PlayAgain.onClick.AddListener(() => GameFlow.Restart(null));
            View.ReplaySeed.onClick.AddListener(() => GameFlow.Restart(round.Seed));
            View.CopySeed.onClick.AddListener(() =>
            {
                WebBridge.CopyText(round.Seed.ToString());
                View.SetShareStatus($"Seed {round.Seed} copied.");
            });
            View.ShareCard.onClick.AddListener(SaveShareCard);
            View.ToMenu.onClick.AddListener(GameFlow.ToMenu);
            StartCoroutine(Run());
        }

        /// <summary>Renders and saves the 1200×630 result card. Returns the file's path (or, on the web, its name).</summary>
        public string SaveShareCard(string directory)
        {
            var card = GameUi.Instance != null ? GameUi.Instance.ShareCard : null;
            if (card == null || Result == null) return null;
            var tex = card.Render(Result, ClaimName);
            byte[] png = tex.EncodeToPNG();
            Destroy(tex);
            return WebBridge.SaveFile($"liftpact_seed{Result.seed}.png", png, directory);
        }

        private void SaveShareCard()
        {
            string where = SaveShareCard(null);
            View.SetShareStatus(where != null ? "Saved: " + where : "Couldn't make the card.");
        }

        private void Update()
        {
            if (Active && ResearchMode.Enabled && InputReader.SkipPressed && !DialogueController.IsOpen) skip = true;
        }

        // ================================================================== the state machine

        private IEnumerator Run()
        {
            // The menu and the intro come first; nothing is on the clock until they're done.
            while (GameFlow.InFrontEnd) yield return null;

            // The round itself: count down to the seal, or to the working elevator.
            while (!round.World.HasFlag(WorldFlags.ElevatorOperational) && round.GameTime < round.RoundSeconds)
            {
                View.SetCountdown(round.RoundSeconds - round.GameTime, round.RoundSeconds);
                yield return null;
            }
            View.HideCountdown();
            var agents = AgentController.All.Where(a => a.Brain != null).OrderBy(a => a.AgentId, StringComparer.Ordinal).ToList();
            var tools = agents.Select(a => a.GetComponent<NpcBrainDriver>()?.Context).FirstOrDefault(c => c != null);
            if (tools == null) yield break;
            Engine = new FinaleEngine(tools, agents.Select(a => a.Mind), round.Seed, round.Setup.saboteurId, round.Contributions.Score);
            Engine.Result.condition = GameFlow.PlayCondition.ToString();

            if (!round.World.HasFlag(WorldFlags.ElevatorOperational))
            {
                if (DialogueController.IsOpen) DialogueController.Instance.Close("sealed");
                yield return Sealed();
                yield break;
            }

            yield return Assembly(agents);
            yield return Pitch(agents);
            yield return Accusation(agents);
            yield return Endorsement(agents);
            yield return Vote(agents);
            yield return Boarding(agents);
            ShowResults();
        }

        private IEnumerator Sealed()
        {
            foreach (var a in AgentController.All) a.GetComponent<NpcBrainDriver>()?.EnterFinale(FinaleEngine.Player);
            Engine.Open("sealed", false);
            var missing = FindObjectsByType<RepairStation>(FindObjectsSortMode.None).Where(s => !s.IsDone).OrderBy(s => s.Order).Select(s => s.DisplayName).ToList();
            Result = Engine.CompleteSealed(missing);
            round.Logger.WriteJsonFile(round.FilePrefix + "_result.json", Result);
            View.Banner("The doors lock. The floor is sealed.");
            yield return Wait(4f);
            ShowResults();
        }

        private IEnumerator Assembly(List<AgentController> agents)
        {
            Stage = FinaleStage.Assembly;
            if (DialogueController.IsOpen) DialogueController.Instance.Close("assembly");
            View.Banner("PA: \"The elevator is running. Three seats. Everyone to the Lobby. Now.\"");
            var anchor = round.Registry.RoomAnchor("Lobby") ?? Vector3.zero;
            for (int i = 0; i < agents.Count; i++)
            {
                var a = agents[i];
                a.GetComponent<NpcBrainDriver>().EnterFinale(FinaleEngine.Player);
                float angle = i * Mathf.PI * 2f / agents.Count;
                a.GetComponent<NpcBody>().MoveTo(anchor + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 2.5f);
            }
            Engine.Open("elevator_operational", true);
            yield return WaitUntil(() => agents.All(a => !a.GetComponent<NpcBody>().IsMoving), assemblyTimeout);
        }

        private IEnumerator Pitch(List<AgentController> agents)
        {
            Stage = FinaleStage.Pitch;
            var dialogue = DialogueController.Instance;
            if (dialogue != null)
            {
                dialogue.TurnLimit = 1;
                dialogue.PitchMode = true;
            }
            foreach (var a in agents) a.Brain.DecideInConversation("pre-vote: the vote is about to open");

            float end = round.GameTime + pitchSeconds;
            while (round.GameTime < end && !skip)
            {
                int s = Mathf.CeilToInt(end - round.GameTime);
                View.Banner($"Make your case: one message to each of them (E). The vote opens in {s} s.");
                yield return null;
            }
            skip = false;
            if (DialogueController.IsOpen) DialogueController.Instance.Close("pitch over");
            if (dialogue != null)
            {
                dialogue.PitchMode = false;
                dialogue.TurnLimit = DialogueController.MaxTurns;
            }
            // Wait for answers still in flight (each advisor answers or fails on its own timeout).
            yield return WaitUntil(() => agents.All(a => !a.Brain.AwaitingLlm), 40f);
        }

        private IEnumerator Accusation(List<AgentController> agents)
        {
            Stage = FinaleStage.Accusation;
            string pick = null;
            bool done = false;
            FreeCursor();
            var options = round.World.AllCharacters.Where(id => id != FinaleEngine.Player).OrderBy(id => id, StringComparer.Ordinal)
                               .Select(id => (id, round.World.GetDisplayName(id))).ToList();
            View.Banner("Someone may have sabotaged the repairs. Who do you name? (Done without a choice: nobody.)");
            View.ShowChoices("Name the saboteur", options, 1, picks => { pick = picks.FirstOrDefault(); done = true; });
            yield return WaitChoice(() => done);
            Engine.Accuse(pick);
            View.Banner(Result == null && !string.IsNullOrEmpty(Engine.Result.majoritySuspect)
                ? $"The room points at {round.World.GetDisplayName(Engine.Result.majoritySuspect)}."
                : "The room can't agree on anyone.");
            yield return Wait(3f);
        }

        private IEnumerator Endorsement(List<AgentController> agents)
        {
            Stage = FinaleStage.Endorsement;
            var picked = new List<string>();
            bool done = false;
            int cap = Engine != null ? agents[0].GetComponent<NpcBrainDriver>().Context.config.maxEndorsements : 2;
            var options = agents.Select(a => (a.AgentId, a.Profile.displayName)).ToList();
            View.Banner($"Who do you back for a seat? Up to {cap}. A vote you promised and don't give counts as broken.");
            View.ShowChoices("Your public endorsement", options, cap, picks => { picked = picks; done = true; });
            yield return WaitChoice(() => done);
            Engine.Endorse(picked);
        }

        private IEnumerator Vote(List<AgentController> agents)
        {
            Stage = FinaleStage.Vote;
            View.Banner("The vote.");
            Engine.Vote();
            View.PrepareCards(Engine.Result.votes.Count);
            foreach (var v in Engine.Result.votes)
            {
                var agent = agents.First(a => a.AgentId == v.voterId);
                string reason = v.reasons.FirstOrDefault();
                yield return View.RevealCard(v.voterName, agent.Profile.signatureColor, v.support, v.pivotal, reason, skip ? 0f : cardSeconds);
            }
            skip = false;
            Result = Engine.Complete();
            round.Logger.WriteJsonFile(round.FilePrefix + "_result.json", Result);
            View.Banner($"{Result.supportVotes} of {Result.voters}. You needed {Result.quota}.");
            yield return Wait(3f);
            View.HideCards();
        }

        private IEnumerator Boarding(List<AgentController> agents)
        {
            Stage = FinaleStage.Boarding;
            View.Banner(Result.playerEscaped ? "You step in. The doors start to close." : "They step in. You stay where you are.");
            var car = round.Registry.RoomAnchor("Elevator");
            if (car != null)
                foreach (var a in agents.Where(a => Result.seated.Contains(a.AgentId)))
                    a.GetComponent<NpcBody>().MoveTo(car.Value);
            yield return Wait(boardingSeconds);
            FindAnyObjectByType<ElevatorController>()?.CloseDoors();
            yield return Wait(2f);
        }

        private void ShowResults()
        {
            Stage = FinaleStage.Results;
            FreeCursor();
            View.ShowResults(Result, id => ClaimName(id));
        }

        private string ClaimName(string id) => id == FinaleEngine.Player ? "You" : round.World.GetDisplayName(id) ?? id;

        // ================================================================== helpers

        private static void FreeCursor()
        {
            FirstPersonController.InputBlocked = true;
            FirstPersonController.SetCursorLocked(false);
        }

        private IEnumerator Wait(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end && !skip) yield return null;
            skip = false;
        }

        private IEnumerator WaitUntil(Func<bool> condition, float timeout)
        {
            float end = Time.realtimeSinceStartup + timeout;
            while (!condition() && Time.realtimeSinceStartup < end && !skip) yield return null;
            skip = false;
        }

        private IEnumerator WaitChoice(Func<bool> done)
        {
            while (!done())
            {
                if (skip) { skip = false; View.ConfirmChoices(); }
                yield return null;
            }
        }
    }
}

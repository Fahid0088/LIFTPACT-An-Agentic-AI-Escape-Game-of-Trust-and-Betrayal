using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Finale;
using LiftPact.Interaction;
using LiftPact.Player;
using LiftPact.Tasks;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// Runs the player's interface: creates the HUD and the screens, feeds the HUD from WorldState (so it can never disagree with
    /// the game truth), and owns the keys L, J, B and Esc, the cursor and the pause. Everything it shows follows the
    /// observability rule. In experiments it switches off before creating anything.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class GameUi : MonoBehaviour
    {
        private const string Me = CharacterIdentity.PlayerId;

        public static GameUi Instance { get; private set; }

        [SerializeField] private UITheme theme;
        [SerializeField] private UiLibrary library;
        [SerializeField] private PlayerInteractor interactor;
        [SerializeField] private RoomLocator playerRoom;

        public HudView Hud { get; private set; }
        public LedgerView Ledger { get; private set; }
        public DossierView Dossier { get; private set; }
        public BoardView Board { get; private set; }
        public PauseView Pause { get; private set; }
        public SettingsView Settings { get; private set; }
        public HowToView HowTo { get; private set; }
        public CreditsView Credits { get; private set; }
        public MenuView Menu { get; private set; }
        public IntroView Intro { get; private set; }
        public ShareCardView ShareCard { get; private set; }
        public PlayerKnowledge Knowledge { get; private set; }
        public PortraitStudio Portraits { get; private set; }
        public HintDirector Hints { get; private set; }
        public EvidenceBoardProp BoardProp { get; private set; }
        public UITheme Theme => theme;

        public bool Paused { get; private set; }
        public ScreenView CurrentScreen => current;
        public ScreenView CurrentOverlay => overlay;

        private ScreenView current, overlay;
        private RepairStation[] stations = new RepairStation[0];
        private readonly HashSet<string> stamped = new HashSet<string>();
        private readonly List<(string name, bool done)> checklist = new List<(string, bool)>();
        private readonly List<(string name, bool evidence)> inventory = new List<(string, bool)>();
        private float nextLook, nextStamp, nextBoard, nextOverheard;
        private int boardVersion = -1;
        private bool subscribed;
        private Coroutine shake;

        private RoundManager Round => RoundManager.Instance;
        private static FinaleStage Stage => FinaleDirector.Instance != null ? FinaleDirector.Instance.Stage : FinaleStage.Running;
        /// <summary>From the accusation on, the finale's own choices hold the mouse.</summary>
        private static bool FinaleHoldsCursor => Stage >= FinaleStage.Accusation;

        public void Configure(UITheme uiTheme, UiLibrary uiLibrary, PlayerInteractor playerInteractor, RoomLocator locator)
        {
            theme = uiTheme;
            library = uiLibrary;
            interactor = playerInteractor;
            playerRoom = locator;
        }

        private void Awake()
        {
            if (Experiment.IsActive)
            {
                enabled = false;
                return;
            }
            Instance = this;
            if (theme == null) theme = UITheme.CreateRuntimeDefault();
            Hud = library != null && library.hud != null ? Instantiate(library.hud) : HudView.Build(theme);
            Ledger = library != null && library.ledger != null ? Instantiate(library.ledger) : LedgerView.Build(theme);
            Dossier = library != null && library.dossier != null ? Instantiate(library.dossier) : DossierView.Build(theme);
            Board = library != null && library.board != null ? Instantiate(library.board) : BoardView.Build(theme);
            Pause = library != null && library.pause != null ? Instantiate(library.pause) : PauseView.Build(theme);
            Settings = library != null && library.settings != null ? Instantiate(library.settings) : SettingsView.Build(theme);
            HowTo = library != null && library.howTo != null ? Instantiate(library.howTo) : HowToView.Build(theme);
            Credits = library != null && library.credits != null ? Instantiate(library.credits) : CreditsView.Build(theme);
            Menu = library != null && library.menu != null ? Instantiate(library.menu) : MenuView.Build(theme);
            Intro = library != null && library.intro != null ? Instantiate(library.intro) : IntroView.Build(theme);
            ShareCard = library != null && library.shareCard != null ? Instantiate(library.shareCard) : ShareCardView.Build(theme);
            ShareCard.gameObject.SetActive(false);
            Menu.root.gameObject.SetActive(false);
            Intro.root.gameObject.SetActive(false);

            Ledger.closeButton.onClick.AddListener(CloseScreen);
            Dossier.closeButton.onClick.AddListener(CloseScreen);
            Board.closeButton.onClick.AddListener(CloseScreen);
            Settings.back.onClick.AddListener(CloseOverlay);
            HowTo.back.onClick.AddListener(CloseOverlay);
            Credits.back.onClick.AddListener(CloseOverlay);
            Pause.resume.onClick.AddListener(() => SetPaused(false));
            Pause.settings.onClick.AddListener(() => OpenOverlay(Settings));
            Pause.howTo.onClick.AddListener(() => OpenOverlay(HowTo));
            Pause.restart.onClick.AddListener(() => GameFlow.Restart(Round.Seed));
            Pause.newRound.onClick.AddListener(() => GameFlow.Restart(null));
            Pause.copySeed.onClick.AddListener(() => { WebBridge.CopyText(Round.Seed.ToString()); UiKit.SetLabel(Pause.copySeed, "Copied"); });
            Pause.quit.onClick.AddListener(GameFlow.ToMenu);

            Portraits = new PortraitStudio(theme);
            Hints = new HintDirector(Hud, theme);
            GameSettings.Changed += ApplySettings;
            ApplySettings();
        }

        private void Start()
        {
            if (Round == null) { enabled = false; return; }
            stations = FindObjectsByType<RepairStation>(FindObjectsSortMode.None).OrderBy(s => s.Order).ToArray();
            Knowledge = new PlayerKnowledge(Round);
            Round.Events.OnEvent += HandleEvent;
            NpcSpeech.Said += HandleSpeech;
            subscribed = true;
            BoardProp = FindAnyObjectByType<EvidenceBoardProp>();
            BoardProp?.Init(theme);

            if (GameFlow.InFrontEnd) Hud.gameObject.SetActive(false);
            else BeginPlay();
        }

        /// <summary>The round is on: HUD up, mouse captured. FrontEnd calls it when the intro ends.</summary>
        public void BeginPlay()
        {
            Hud.gameObject.SetActive(true);
            FirstPersonController.InputBlocked = false;
            FirstPersonController.SetCursorLocked(true);
        }

        private void OnDestroy()
        {
            Time.timeScale = 1f;
            if (Instance != this) return;
            Instance = null;
            GameSettings.Changed -= ApplySettings;
            if (subscribed)
            {
                NpcSpeech.Said -= HandleSpeech;
                if (Round != null) Round.Events.OnEvent -= HandleEvent;
                Knowledge.Dispose();
            }
            Portraits?.Dispose();
        }

        private static void ApplySettings() => AudioListener.volume = GameSettings.MasterVolume;

        // ================================================================== events

        /// <summary>Subtitles: you hear what is said in your room.</summary>
        private void HandleSpeech(string speakerId, string text)
        {
            var world = Round.World;
            string room = world.GetCharacterRoom(Me);
            if (speakerId == Me || room == null || world.GetCharacterRoom(speakerId) != room) return;
            if (DialogueController.IsOpen && DialogueController.Instance.PartnerId == speakerId) return; // already in the dialogue log
            Hud.Subtitle(world.GetDisplayName(speakerId), text);
        }

        private void HandleEvent(WorldEvent e)
        {
            Hints.OnEvent(e);
            // The player only hears about public events and events they personally witnessed.
            bool relevant = e.isPublic || e.witnesses.Contains(Me);
            if (!relevant || e.type == WorldEventType.RoomEntered || e.type == WorldEventType.RoundStarted) return;
            if (e.type == WorldEventType.DoorUnlockFailed) return; // already shown as interaction feedback
            if (e.type == WorldEventType.ClaimShared && DialogueController.IsOpen) return; // the dialogue log shows it
            if (e.type == WorldEventType.ClaimShared && e.targetId != Me)
            {
                // Overheard gossip passes a claim on many times: the first is news, the next ones are noise.
                if (Time.unscaledTime < nextOverheard) return;
                nextOverheard = Time.unscaledTime + 8f;
            }
            Hud.Notify(Readable(e.description));
        }

        /// <summary>Event text as written for the logs, made fit for the player: no internal ids.</summary>
        public static string Readable(string description) =>
            InternalId.Replace(description ?? "", "").Replace("promised You", "promised you").Replace("told You", "told you");

        private static readonly System.Text.RegularExpressions.Regex InternalId = new System.Text.RegularExpressions.Regex(@"\s*\(p_\d+\)");

        // ================================================================== frame

        private void Update()
        {
            if (Round == null || GameFlow.InFrontEnd) return;
            PauseOnLostLock();
            AnnounceAiState();
            HandleKeys();
            FeedHud();
            if (Time.unscaledTime >= nextLook)
            {
                nextLook = Time.unscaledTime + 0.3f;
                Knowledge.Look();
                var dialogue = DialogueController.Instance;
                if (dialogue != null) Knowledge.Saw(dialogue.PendingInitiative);
            }
            StampVerdicts();
            RedrawBoard();
        }

        private bool hadLock;

        /// <summary>A browser releases the pointer lock on Esc without telling the game a key was pressed: treat that as "pause".</summary>
        private void PauseOnLostLock()
        {
            bool locked = Cursor.lockState == CursorLockMode.Locked;
            if (hadLock && !locked && FirstPersonController.WantsLock && !Paused && current == null && overlay == null && !DialogueController.IsOpen &&
                !FinaleHoldsCursor && Stage != FinaleStage.Results)
                SetPaused(true);
            hadLock = locked;
        }

        public const string QuietNotice = "The strangers are quieter tonight. (The AI service is resting: they think for themselves.)";
        public const string BackNotice = "The strangers have found their voices again.";
        private bool announcedQuiet;

        private void AnnounceAiState()
        {
            var llm = LiftPact.Networking.LlmService.Instance;
            if (llm == null || Experiment.IsActive) return;
            if (llm.Degraded && !announcedQuiet) { announcedQuiet = true; Hud.Notify(QuietNotice); }
            else if (!llm.Degraded && announcedQuiet && llm.Available) { announcedQuiet = false; Hud.Notify(BackNotice); }
        }

        private void HandleKeys()
        {
            if (InputReader.ResearchTogglePressed)
            {
                ResearchMode.Enabled = !ResearchMode.Enabled;
                Hud.Notify($"Research mode {(ResearchMode.Enabled ? "ON: F1 world, F2 inspector, F3 tell, P pacts" : "OFF")}");
            }
            // Esc in a dialogue leaves the dialogue; it doesn't also open the pause menu.
            if (InputReader.PausePressed && !DialogueController.IsOpen && DialogueController.LastClosedFrame != Time.frameCount)
            {
                if (overlay != null) CloseOverlay();
                else if (current != null) CloseScreen();
                else if (Paused) SetPaused(false);
                else if (Stage != FinaleStage.Results) SetPaused(true);
                return;
            }
            if (Paused || overlay != null || DialogueController.IsOpen || FinaleHoldsCursor) return;
            if (InputReader.LedgerPressed) ToggleScreen(Ledger);
            else if (InputReader.DossierPressed) ToggleScreen(Dossier);
            else if (InputReader.BoardPressed) ToggleScreen(Board);
        }

        private void FeedHud()
        {
            var world = Round.World;
            bool talking = DialogueController.IsOpen;
            Hud.SetPrompt(!talking && current == null && !Paused && !FirstPersonController.InputBlocked && interactor != null ? interactor.CurrentPrompt : null);
            Hud.SetFeedback(interactor != null && Time.unscaledTime - interactor.LastFeedbackTime < 3.5f ? interactor.LastFeedback : null);
            Hud.SetCursorHint(!Paused && current == null && !talking && !FinaleHoldsCursor && !FirstPersonController.InputBlocked && Cursor.lockState != CursorLockMode.Locked);

            Hud.SetRoom((playerRoom != null && playerRoom.CurrentRoomId != null ? RoomZone.DisplayNameOf(playerRoom.CurrentRoomId) : "...").ToUpperInvariant());
            checklist.Clear();
            foreach (var s in stations) checklist.Add((s.DisplayName, s.IsComplete));
            Hud.SetChecklist(checklist, world.HasFlag(WorldFlags.ElevatorOperational));
            inventory.Clear();
            foreach (var i in world.GetItemsHeldBy(Me)) inventory.Add((i.displayName, i.isEvidence));
            Hud.SetInventory(inventory);

            Hud.SetResearch(ResearchMode.Enabled
                ? $"RESEARCH  ·  seed {Round.Seed}  ·  condition {GameFlow.PlayCondition}  ·  {(GameFlow.CalmMode ? "Calm" : "Story")}  ·  t {(int)Round.GameTime / 60}:{(int)Round.GameTime % 60:00}"
                : null);

            if (interactor != null)
            {
                var dialogue = DialogueController.Instance;
                Hints.Tick(interactor.CurrentTarget, dialogue != null && dialogue.View != null && talking && dialogue.View.CardOpen);
            }
        }

        // ================================================================== verdict stamps

        /// <summary>A stamp the moment the player learns a verdict on one of their pacts, one at a time.</summary>
        private void StampVerdicts()
        {
            if (Time.unscaledTime < nextStamp || Stage > FinaleStage.Pitch) return;
            nextStamp = Time.unscaledTime + 0.25f;
            foreach (var p in Round.Promises.All)
            {
                if ((p.promisorId != Me && p.promiseeId != Me) || !p.IsResolved || !p.informedOfVerdict.Contains(Me) || !stamped.Add(p.promiseId)) continue;
                var (word, icon, _) = LedgerView.Verdict(theme, p.status, false);
                bool good = p.status == PromiseStatus.Fulfilled;
                Hud.Stamp("PACT " + word, icon, good ? theme.brass : theme.emergencyRed, good);
                if (p.status == PromiseStatus.Broken && p.promiseeId == Me) BetrayalShake();
                nextStamp = Time.unscaledTime + 2.6f;
                return;
            }
        }

        private void BetrayalShake()
        {
            if (GameSettings.ReduceMotion || Camera.main == null) return;
            if (shake != null) StopCoroutine(shake);
            shake = StartCoroutine(Shake(Camera.main.transform));
        }

        private static IEnumerator Shake(Transform cam)
        {
            var home = cam.localPosition;
            float t = 0f;
            while (t < 0.4f)
            {
                t += Time.unscaledDeltaTime;
                float size = 0.035f * (1f - t / 0.4f);
                cam.localPosition = home + new Vector3(Mathf.Sin(t * 83f) * size, Mathf.Sin(t * 67f + 1f) * size, 0f);
                yield return null;
            }
            cam.localPosition = home;
        }

        // ================================================================== the physical board

        private void RedrawBoard()
        {
            if (BoardProp == null || Knowledge.Version == boardVersion || Time.unscaledTime < nextBoard) return;
            boardVersion = Knowledge.Version;
            nextBoard = Time.unscaledTime + 1f;
            BoardProp.Redraw(Npcs(), Knowledge, Portraits, Round.World);
        }

        // ================================================================== screens

        public IList<AgentController> Npcs() =>
            AgentController.All.Where(a => a != null && a.Profile != null).OrderBy(a => a.transform.GetSiblingIndex()).ToList();

        public void OpenBoard()
        {
            if (current == null && !Paused && !DialogueController.IsOpen) ToggleScreen(Board);
        }

        public void ToggleScreen(ScreenView screen)
        {
            if (current == screen) { CloseScreen(); return; }
            if (current != null) current.Close();
            current = screen;
            if (screen == Ledger) Ledger.Refresh(Round.Promises, Round.World, Me);
            else if (screen == Dossier) Dossier.Refresh(Npcs(), Round, Knowledge, Portraits);
            else if (screen == Board) Board.Refresh(Npcs(), Knowledge, Portraits, Round.World);
            screen.Open();
            FreeMouse();
        }

        public void CloseScreen()
        {
            if (current == null) return;
            current.Close();
            current = null;
            RestoreMouse();
        }

        /// <summary>Settings, How to play and Credits sit over the menu or the pause screen.</summary>
        public void OpenOverlay(ScreenView screen)
        {
            if (overlay != null) overlay.Close();
            overlay = screen;
            screen.Open();
        }

        public void CloseOverlay()
        {
            if (overlay == null) return;
            overlay.Close();
            overlay = null;
        }

        public void SetPaused(bool value)
        {
            if (Paused == value) return;
            Paused = value;
            Time.timeScale = Paused ? 0f : 1f;
            if (Paused)
            {
                Pause.seedText.text = $"Round seed: {Round.Seed}";
                UiKit.SetLabel(Pause.copySeed, "Copy seed");
                Pause.Open();
                FreeMouse();
            }
            else
            {
                CloseOverlay();
                Pause.Close();
                RestoreMouse();
            }
        }

        private static void FreeMouse()
        {
            FirstPersonController.InputBlocked = true;
            FirstPersonController.SetCursorLocked(false);
        }

        private void RestoreMouse()
        {
            if (current != null || Paused || DialogueController.IsOpen || FinaleHoldsCursor) return;
            FirstPersonController.InputBlocked = false;
            FirstPersonController.SetCursorLocked(true);
        }
    }
}

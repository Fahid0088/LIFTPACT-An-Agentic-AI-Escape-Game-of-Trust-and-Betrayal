using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Networking;
using LiftPact.Player;
using LiftPact.Tasks;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// E on an NPC opens a conversation (Phase 7). Each player turn:
    ///   1. /promise/extract + /claim/extract (in parallel). A verifiable promise → "Seal the pact?" card → Confirm →
    ///      PromiseSystem.Propose → the NPC decides (AgentBrain.RespondToPromise, utility) → PACT SEALED / REFUSED.
    ///      An unverifiable promise is recorded as cheap talk (low weight). Claims → InformationExchange.TryShare.
    ///   2. /dialogue/respond with the NPC's knowledge-gated context → its reply (typed out); claims in the reply are
    ///      delivered and audited (truthful / mistaken / lie_told); a promise it proposes needs its own policy's OK.
    ///   3. The NPC decides (AgentBrain.DecideInConversation): LLM candidates + offline candidates → utility → QRE →
    ///      validator → executor. What it does shows in the log.
    /// Quick-action chips do the same through the engine directly (they also work with the backend offline).
    /// At most 6 player turns. Offline / timeout → in-character fallback barks; nothing throws.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class DialogueController : MonoBehaviour
    {
        public const int MaxTurns = 6;
        private const string Player = CharacterIdentity.PlayerId;
        private static readonly string[] Tones = { "friendly", "firm", "threatening" };
        private static readonly string[] PactTemplates =
        {
            "I will give you the …", "I won't give the … to anyone else", "I'll back you for a seat", "I'll do a repair",
            "I'll meet you in the …", "If you give me the …, I'll give you the …",
        };
        private static readonly string[] Deadlines = { "before the elevator is fixed", "within 2 minutes", "no deadline" };

        public static DialogueController Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.npc != null;
        public static int LastClosedFrame { get; private set; } = -1;

        [SerializeField] private UITheme theme;
        [SerializeField] private DialogueView viewPrefab;
        [SerializeField] private float initiativeSeconds = 8f;
        [SerializeField] private float initiativeCooldown = 45f;

        public DialogueView View { get; private set; }
        public string PartnerId => npc != null ? npc.AgentId : null;
        public AgentController Partner => npc;
        public int Turns { get; private set; }
        /// <summary>Player turns per conversation (the finale's pitch allows one message per NPC).</summary>
        public int TurnLimit { get; set; } = MaxTurns;
        /// <summary>Finale pitch: each NPC can be spoken to once.</summary>
        public bool PitchMode { get; set; }
        private readonly HashSet<string> pitched = new HashSet<string>();
        public bool Busy { get; private set; }
        /// <summary>The last pact this dialogue sealed or recorded (tests, Inspector).</summary>
        public PromiseRecord LastPact { get; private set; }
        public ConversationRequest PendingInitiative { get; private set; }

        private AgentController npc;
        private NpcBrainDriver driver;
        private NpcBody body;
        private FirstPersonController playerController;
        private Transform playerTransform;
        private CancellationTokenSource cts;
        private int conversation;
        private int tone;
        private float frameBlend;
        private float initiativeUntil;
        private readonly Dictionary<string, float> lastInitiative = new Dictionary<string, float>();
        private readonly List<DialogueLine> localTranscript = new List<DialogueLine>();
        private Camera portraitCamera;
        private RenderTexture portraitTexture;
        private System.Random rng = new System.Random(7);

        public void Configure(UITheme uiTheme, DialogueView prefab)
        {
            theme = uiTheme;
            viewPrefab = prefab;
        }

        private RoundManager Round => RoundManager.Instance;
        private WorldState World => Round.World;
        private LlmService Llm => LlmService.Instance != null && LlmService.Instance.Available ? LlmService.Instance : null;
        private List<DialogueLine> Transcript => npc != null && LlmService.Instance != null ? LlmService.Instance.Transcript(npc.AgentId) : localTranscript;

        // ================================================================== lifecycle

        private void Awake()
        {
            Instance = this;
            if (theme == null) theme = UITheme.CreateRuntimeDefault();
            View = viewPrefab != null ? Instantiate(viewPrefab) : DialogueView.Build(theme);
            View.theme = theme;
            View.name = "DialogueUI";
            View.Wire();
            View.Submitted += OnSubmitted;
            View.ChipPressed += OnChip;
            View.toneButton.onClick.AddListener(() => { tone = (tone + 1) % Tones.Length; View.SetTone(Tones[tone]); View.Click(); });
            View.SetTone(Tones[tone]);
            EnsureEventSystem();
        }

        private void Start()
        {
            playerController = FindAnyObjectByType<FirstPersonController>();
            if (playerController != null) playerTransform = playerController.transform;
            NpcSpeech.ConversationRequested += OnConversationRequest;
            if (Round != null) Round.Events.OnEvent += OnWorldEvent;
        }

        private void OnDestroy()
        {
            NpcSpeech.ConversationRequested -= OnConversationRequest;
            if (Round != null) Round.Events.OnEvent -= OnWorldEvent;
            cts?.Cancel();
            if (portraitTexture != null) portraitTexture.Release();
            if (Instance == this) Instance = null;
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
        }

        // ================================================================== open / close

        /// <summary>Starts a conversation with an NPC in the player's room (E, or accepting its initiative).</summary>
        public bool Open(AgentController target, ConversationRequest request = null)
        {
            if (IsOpen || target == null || target.Brain == null || Round == null) return false;
            if (PitchMode && !pitched.Add(target.AgentId)) return false;
            if (request == null && PendingInitiative != null && PendingInitiative.npcId == target.AgentId) request = PendingInitiative;
            ClearInitiative();

            npc = target;
            driver = target.GetComponent<NpcBrainDriver>();
            body = target.GetComponent<NpcBody>();
            conversation++;
            cts = new CancellationTokenSource();
            Turns = 0;
            Busy = false;
            frameBlend = 0f;
            driver?.SetConversation(Player);

            FirstPersonController.InputBlocked = true;
            FirstPersonController.SetCursorLocked(false);
            View.Show(target.Profile.displayName, target.Profile.signatureColor, Role(target.Profile), StartPortrait(target));
            View.SetTurns(TurnLimit, TurnLimit);
            View.SetMood(Mood());
            View.SetInputEnabled(true);
            Log("open", target.AgentId, request?.reason ?? "player");

            string opener = request?.opener ?? Greeting();
            NpcLine(opener);
            if (request?.offer != null) ShowOfferCard(request.offer);
            View.FocusInput();
            return true;
        }

        public void Close(string why = "goodbye")
        {
            if (npc == null) return;
            Log("close", npc.AgentId, why);
            cts?.Cancel();
            driver?.SetConversation(null);
            StopPortrait();
            View.Hide();
            npc = null;
            driver = null;
            body = null;
            Busy = false;
            LastClosedFrame = Time.frameCount;
            FirstPersonController.InputBlocked = false;
            FirstPersonController.SetCursorLocked(true);
        }

        private bool Alive(int id) => npc != null && conversation == id;

        // ================================================================== frame

        private void Update()
        {
            if (!IsOpen)
            {
                UpdateInitiative();
                return;
            }

            // Frame the NPC softly; the NPC turns to the player.
            frameBlend = Mathf.MoveTowards(frameBlend, 1f, Time.unscaledDeltaTime * 2f);
            if (playerController != null) playerController.LookTowards(Head(npc), Mathf.Lerp(0.02f, 0.12f, frameBlend));
            if (body != null && playerTransform != null) body.FaceTowards(playerTransform.position);
            UpdatePortrait();

            if (View.CardOpen)
            {
                int n = InputReader.NumberPressed;
                if (n == 1) View.cardConfirm.onClick.Invoke();
                else if (n == 2 || InputReader.PausePressed) View.cardCancel.onClick.Invoke();
                return;
            }
            if (View.ChoicesOpen)
            {
                int n = InputReader.NumberPressed;
                if (n > 0) View.Choose(n - 1);
                else if (InputReader.PausePressed) View.HideChoices();
                return;
            }
            if (InputReader.PausePressed) Close("left");
        }

        // ================================================================== player turns

        private void OnSubmitted(string text)
        {
            if (!IsOpen || Busy) return;
            _ = PlayerTurn(text, extract: true);
        }

        /// <summary>One player turn (typed text, or a chip's spoken summary when extract = false).</summary>
        public async Awaitable PlayerTurn(string text, bool extract)
        {
            if (!IsOpen || Busy || Turns >= TurnLimit || string.IsNullOrWhiteSpace(text)) return;
            int id = conversation;
            Busy = true;
            Turns++;
            View.SetTurns(TurnLimit - Turns, TurnLimit);
            View.SetInputEnabled(false);
            PlayerLine(text);
            try
            {
                if (Llm != null && extract)
                {
                    var promise = Call<ExtractPromiseResponse>("extract_promise", text,
                        ct => Llm.Client.ExtractPromise(ExtractionMapper.PromiseRequest(text, Player, npc.AgentId, World, Round.Registry, Llm.SessionFor(npc.AgentId)), ct),
                        r => r.meta);
                    var claims = Call<ExtractClaimResponse>("extract_claim", text,
                        ct => Llm.Client.ExtractClaim(ExtractionMapper.ClaimRequest(text, Player, npc.AgentId, World, Llm.SessionFor(npc.AgentId)), ct),
                        r => r.meta);
                    var p = await promise;
                    var c = await claims;
                    if (!Alive(id)) return;
                    if (c.ok) DeliverPlayerClaims(c.value.extraction);
                    if (p.ok && !p.value.meta.fallback) HandlePlayerPromise(p.value.extraction, text);
                    else if (p.ok && p.value.extraction.isPromise) HandlePlayerPromise(p.value.extraction, text); // rule fallback is still useful
                }

                await NpcReply(text, id);
                if (!Alive(id)) return;
                npc.Brain.DecideInConversation("conversation: " + Short(text));
            }
            catch (Exception ex) { Debug.LogWarning($"[LIFTPACT] Dialogue turn failed: {ex.Message}"); }
            finally
            {
                if (Alive(id))
                {
                    Busy = false;
                    View.SetInputEnabled(Turns < TurnLimit);
                    View.SetMood(Mood());
                    if (Turns >= TurnLimit) { NpcLine(Farewell()); _ = CloseSoon(id, 2.5f); }
                    else View.FocusInput();
                }
            }
        }

        private async Awaitable CloseSoon(int id, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) await Awaitable.NextFrameAsync();
            if (Alive(id)) Close("turn limit");
        }

        private async Awaitable NpcReply(string utterance, int id)
        {
            var llm = Llm;
            if (llm == null) { NpcLine(OfflineReply(utterance)); return; }

            var tools = driver.Context;
            var session = llm.SessionFor(npc.AgentId);
            var legal = npc.Brain.Executor.Validator.LegalActions().Where(a => a.tool != AgentTool.MoveTo && a.tool != AgentTool.Wait).ToList();
            var ctx = AgentContextBuilder.Build(npc.Mind, tools, legal, RetrieveFor(utterance), Transcript, session,
                                                "conversation: " + utterance, llm.Config.maxBeliefs, llm.Config.maxPromises, Tones[tone]);
            var trace = llm.AdvisorFor(npc)?.NewTrace("dialogue", "conversation: " + Short(utterance), session, ctx);
            View.SetThinking(npc.Profile.displayName.Split(' ')[0]);
            var r = await Call<DialogueResponse>("dialogue", utterance, ct => llm.Client.Respond(new DialogueRequest { context = ctx, playerUtterance = utterance }, ct),
                                                  x => x.meta, trace);
            if (!Alive(id)) return;
            View.SetThinking(null);
            if (!r.ok || r.value.turn == null || string.IsNullOrWhiteSpace(r.value.turn.reply) || r.value.meta.fallback)
            {
                // Timeout / offline / backend fallback: an in-character bark, and the offline brain still acts.
                NpcLine(FallbackBark());
                return;
            }
            var turn = r.value.turn;
            if (trace != null) { trace.spoken = turn.reply; trace.chosenLabel = "reply"; }
            NpcLine(turn.reply);
            DeliverNpcClaims(turn.claimsMade);
            var proposal = turn.promiseProposals.FirstOrDefault(x => string.IsNullOrEmpty(x.toCharacterId) || x.toCharacterId == Player);
            if (proposal != null && !string.IsNullOrWhiteSpace(proposal.text)) await NpcProposal(proposal.text, id);
        }

        /// <summary>Budgeted conversation call as an Awaitable (refused / offline → a failed result, never an exception).</summary>
        private Awaitable<LlmResult<T>> Call<T>(string endpoint, string trigger, Func<CancellationToken, Awaitable<LlmResult<T>>> call,
                                                Func<T, CallMeta> meta, LlmTrace trace = null) where T : class
        {
            var source = new AwaitableCompletionSource<LlmResult<T>>();
            var llm = Llm;
            bool queued = llm != null && llm.Enqueue(endpoint, npc.AgentId, LlmPriority.Conversation, true, "conversation: " + Short(trigger), call, meta,
                (res, rec) =>
                {
                    if (trace != null) LlmAdvisor.Fill(trace, res.raw, rec);
                    source.TrySetResult(res);
                }, cts.Token);
            if (!queued) source.TrySetResult(new LlmResult<T> { error = "LLM unavailable" });
            return source.Awaitable;
        }

        // ================================================================== claims

        private void DeliverPlayerClaims(ClaimExtraction extraction)
        {
            foreach (var t in extraction.claims.Take(2))
            {
                if (t.subject == npc.AgentId && t.predicate == "Holds") continue; // "you have the key" is a question in disguise
                var claim = ExtractionMapper.ToClaim(t, Player, World, 0.8f);
                if (claim == null || claim.subjectId == Player) continue;
                ShareFromPlayer(claim, said: null);
            }
        }

        /// <summary>The player tells the NPC something (optionally showing proof). The NPC integrates it with its own rules.</summary>
        private void ShareFromPlayer(Claim claim, string said)
        {
            float before = npc.Beliefs.Get(claim.Key)?.Expectation ?? -1f;
            var delivered = Round.Exchange.TryShare(Player, npc.AgentId, claim, out var why);
            if (delivered == null) { SystemLine($"({why})"); return; }
            float after = npc.Beliefs.Get(claim.Key)?.Expectation ?? 0f;
            SystemLine(claim.evidencePresented
                ? $"You show proof: {Round.Exchange.Describe(delivered)}."
                : $"You told {First()}: {Round.Exchange.Describe(delivered)}.");
            Log("claim", npc.AgentId, $"{delivered.claimId} {Round.Exchange.Describe(delivered)} E {before:0.00}->{after:0.00}");
            if (said != null && Llm == null) NpcLine(Reaction(claim, after));
        }

        /// <summary>What the NPC thinks of a claim now, from ITS belief (sceptical unless convinced).</summary>
        private string Reaction(Claim claim, float expectation)
        {
            var b = npc.Beliefs.Get(claim.Key);
            if (b != null && b.contradictingEvidence.Count > 0 && expectation < 0.4f) return "That's not what I saw.";
            if (expectation >= npc.TrustConfig.adoptionThreshold) return claim.evidencePresented ? "That's proof enough. I'll remember it." : "If you say so. I'll keep it in mind.";
            return "Hm. I'd want proof before I believe that.";
        }

        private void DeliverNpcClaims(List<ClaimTriple> claims)
        {
            foreach (var t in claims.Take(2))
            {
                var claim = ExtractionMapper.ToClaim(t, npc.AgentId, World);
                if (claim == null) continue;
                float belief = npc.Beliefs.Get(claim.Key)?.Expectation ?? 0f;
                var delivered = Round.Exchange.TryShare(npc.AgentId, Player, claim, out _);
                Round.Exchange.AuditSpeech(npc.AgentId, delivered ?? claim, belief, "dialogue");
            }
        }

        // ================================================================== pacts

        private void HandlePlayerPromise(PromiseExtraction x, string text)
        {
            if (x == null || !x.isPromise || (!string.IsNullOrEmpty(x.promisorId) && x.promisorId != Player)) return;
            float now = Round.GameTime;
            if (x.verifiable && x.consequent != null && x.consequent.IsSet)
            {
                var consequent = ExtractionMapper.ToTerm(x.consequent, World, now, out var err);
                var antecedent = x.antecedent != null && x.antecedent.IsSet ? ExtractionMapper.ToTerm(x.antecedent, World, now, out err) : null;
                if (consequent != null && (x.antecedent == null || !x.antecedent.IsSet || antecedent != null))
                {
                    ShowSealCard(consequent, antecedent, text, PromiseSource.LlmExtracted);
                    return;
                }
            }
            string words = string.IsNullOrWhiteSpace(x.unverifiableText) ? text : x.unverifiableText;
            View.ShowCard("A PROMISE IN WORDS", $"You said: \"{words}\"", null,
                "The hotel can't check this one. It's only your word, and it counts for little.",
                "Give my word", "Never mind", () => RecordWord(words), null);
        }

        private void RecordWord(string words)
        {
            if (!IsOpen) return;
            LastPact = Round.Promises.RecordUnverifiable(Player, npc.AgentId, words, PromiseSource.LlmExtracted);
            View.Stamp("NOTED", true);
            SystemLine($"Your word is noted ({LastPact.promiseId}); nobody can check it.");
        }

        private void ShowSealCard(CommitmentTerm consequent, CommitmentTerm antecedent, string text, PromiseSource source)
        {
            string body = $"You promise {npc.Profile.displayName}: {consequent.ToPlain(npc.AgentId, World)}" +
                          (antecedent != null ? $",\nif {First()} will {antecedent.ToPlain(Player, World)} first." : ".");
            string dsl = (antecedent != null ? $"IF {antecedent.ToDsl(Player)} THEN " : "") + consequent.ToDsl(npc.AgentId);
            View.ShowCard("SEAL THE PACT?", body, "DSL  " + dsl, "The hotel checks this pact. Keep it, or be found out.",
                          "Seal it", "Not now", () => SealPact(consequent, antecedent, text, source), () => SystemLine("You keep it to yourself."));
        }

        /// <summary>Player → NPC pact through the engine; the NPC decides with its own utility.</summary>
        public PromiseRecord SealPact(CommitmentTerm consequent, CommitmentTerm antecedent, string text, PromiseSource source)
        {
            if (!IsOpen) return null;
            var promises = Round.Promises;
            var p = promises.Propose(Player, npc.AgentId, consequent, antecedent, null, source, out var reason);
            if (p == null) { SystemLine($"No pact: {reason}"); return null; }
            if (npc.Brain.RespondToPromise(p, out var why) && promises.Accept(p.promiseId, npc.AgentId, out reason))
            {
                LastPact = p;
                View.Stamp("PACT SEALED", true);
                SystemLine($"Pact {p.promiseId} sealed: you will {consequent.ToPlain(npc.AgentId, World)}. The hotel will check it.");
                NpcLine(SealedLine());
                Log("pact", npc.AgentId, $"{p.promiseId} sealed {p.Dsl} ({why})");
            }
            else
            {
                promises.Reject(p.promiseId, npc.AgentId, why);
                View.Stamp($"{First().ToUpperInvariant()} REFUSES", false);
                NpcLine($"No. I'm not taking that deal.");
                SystemLine($"{npc.Profile.displayName} {why}.");
                Log("pact", npc.AgentId, $"{p.promiseId} refused ({why})");
            }
            View.SetMood(Mood());
            return p;
        }

        /// <summary>An NPC proposes a pact in words: compiled, checked by its own policy, then offered to the player.</summary>
        private async Awaitable NpcProposal(string text, int id)
        {
            var llm = Llm;
            if (llm == null) return;
            var r = await Call<ExtractPromiseResponse>("extract_promise", text,
                ct => llm.Client.ExtractPromise(ExtractionMapper.PromiseRequest(text, npc.AgentId, Player, World, Round.Registry, llm.SessionFor(npc.AgentId)), ct),
                x => x.meta);
            if (!Alive(id) || !r.ok || r.value.extraction == null) return;
            var x2 = r.value.extraction;
            if (!x2.isPromise || !x2.verifiable || x2.consequent == null || !x2.consequent.IsSet) return;
            float now = Round.GameTime;
            var consequent = ExtractionMapper.ToTerm(x2.consequent, World, now, out _);
            var antecedent = x2.antecedent != null && x2.antecedent.IsSet ? ExtractionMapper.ToTerm(x2.antecedent, World, now, out _) : null;
            if (consequent == null) return;
            // The LLM proposed it; the policy decides whether the NPC really offers it.
            if (!npc.Brain.WouldPropose(consequent, antecedent, Player, out float gain)) { Log("pact", npc.AgentId, $"LLM proposal vetoed by policy ({gain:+0.00;-0.00})"); return; }
            string body = $"{npc.Profile.displayName} promises you: {consequent.ToPlain(Player, World)}" +
                          (antecedent != null ? $",\nif you {antecedent.ToPlain(npc.AgentId, World)} first." : ".");
            string dsl = (antecedent != null ? $"IF {antecedent.ToDsl(npc.AgentId)} THEN " : "") + consequent.ToDsl(Player);
            View.ShowCard($"{First().ToUpperInvariant()} OFFERS A PACT", body, "DSL  " + dsl, "The hotel checks it, both ways.",
                          "Accept", "Decline", () => AcceptNpcPact(consequent, antecedent), () => NpcLine("Suit yourself."));
        }

        private void AcceptNpcPact(CommitmentTerm consequent, CommitmentTerm antecedent)
        {
            if (!IsOpen) return;
            var p = Round.Promises.Propose(npc.AgentId, Player, consequent, antecedent, null, PromiseSource.LlmExtracted, out var reason);
            if (p == null || !Round.Promises.Accept(p.promiseId, Player, out reason)) { SystemLine($"No pact: {reason}"); return; }
            LastPact = p;
            View.Stamp("PACT SEALED", true);
            SystemLine($"Pact {p.promiseId} sealed: {npc.Profile.displayName} will {consequent.ToPlain(Player, World)}.");
            Log("pact", npc.AgentId, $"{p.promiseId} npc-proposed {p.Dsl}");
        }

        // ================================================================== chips

        private void OnChip(DialogueChip chip)
        {
            if (!IsOpen || Busy) return;
            switch (chip)
            {
                case DialogueChip.AskAbout: ChipAskAbout(); break;
                case DialogueChip.OfferDeal: ChipOfferDeal(); break;
                case DialogueChip.MakePromise: ChipPromise(); break;
                case DialogueChip.ShowEvidence: ChipEvidence(); break;
                case DialogueChip.AskForItem: ChipAskForItem(); break;
                case DialogueChip.GiveItem: ChipGive(); break;
                case DialogueChip.Accuse: ChipAccuse(); break;
                case DialogueChip.Goodbye: NpcLine(Farewell()); Close("goodbye"); break;
            }
        }

        private void ChipAskAbout()
        {
            var options = new List<(string, Action)>();
            foreach (var id in World.AllCharacters.Where(c => c != Player && c != npc.AgentId).OrderBy(c => c, StringComparer.Ordinal))
            {
                string who = id;
                options.Add((World.GetDisplayName(id), () => Ask(who, World.GetDisplayName(who))));
            }
            foreach (var item in World.AllItems.OrderBy(i => i.itemId, StringComparer.Ordinal))
            {
                var it = item;
                options.Add(("the " + it.displayName, () => Ask(it.itemId, "the " + it.displayName)));
            }
            View.ShowChoices("Ask about…", options);
        }

        private void Ask(string id, string name)
        {
            string question = $"What do you know about {name}?";
            if (Llm != null) { _ = PlayerTurn(question, extract: false); return; }
            if (!CountTurn()) return;
            PlayerLine(question);
            NpcLine(BeliefAnswer(id));
        }

        private void ChipOfferDeal()
        {
            var theirs = World.GetItemsHeldBy(npc.AgentId);
            if (theirs.Count == 0) { NpcLine("I'm not carrying anything worth trading."); return; }
            View.ShowChoices("What do you want from them?", theirs.Select(i => (i.displayName, (Action)(() => ChoosePrice(i.itemId)))).ToList());
        }

        private void ChoosePrice(string want)
        {
            var options = new List<(string, Action)>();
            foreach (var mine in World.GetItemsHeldBy(Player))
            {
                var m = mine;
                options.Add(($"My {m.displayName}", () => OfferDeal(new DealOffer { wantItemId = want, giveItemId = m.itemId })));
            }
            options.Add(("My vote for them (a checked promise)", () => OfferDeal(new DealOffer { wantItemId = want, supportVotePromise = true })));
            options.Add(("I'll bring it back (a loan)", () => OfferDeal(new DealOffer { wantItemId = want, lend = true })));
            options.Add(("Nothing: ask as a favour", () => OfferDeal(new DealOffer { wantItemId = want })));
            View.ShowChoices("What do you offer?", options);
        }

        private void ChipAskForItem() => ChipOfferDealAsk();

        private void ChipOfferDealAsk()
        {
            var theirs = World.GetItemsHeldBy(npc.AgentId);
            if (theirs.Count == 0) { NpcLine("I don't have anything to give you."); return; }
            View.ShowChoices("Ask for…", theirs.Select(i => (i.displayName, (Action)(() => OfferDeal(new DealOffer { wantItemId = i.itemId })))).ToList());
        }

        /// <summary>Give / ask / trade go through the NPC's own Nash-bargaining evaluator and the engine executor.</summary>
        private void OfferDeal(DealOffer offer)
        {
            if (!CountTurn()) return;
            offer.proposerId = Player;
            offer.responderId = npc.AgentId;
            PlayerLine("I'd like " + offer.Describe(World) + ".");
            var response = npc.Brain.RespondToDeal(offer);
            if (!response.accepted) { NpcLine($"No. {Capital(response.reason)}."); Log("deal", npc.AgentId, "refused: " + response.reason); return; }
            bool same = response.terms.giveItemId == offer.giveItemId && response.terms.supportVotePromise == offer.supportVotePromise && response.terms.lend == offer.lend;
            if (same) { Execute(response); return; }
            string note = response.terms.lend ? "You must give it back within 2 minutes. The hotel will know if you don't." :
                          response.terms.supportVotePromise ? "You promise to back them in the final vote. It will be checked." : "";
            View.ShowCard("A COUNTER-OFFER", $"{npc.Profile.displayName} offers: {response.terms.Describe(World)}.", null, note,
                          "Accept", "Decline", () => Execute(response), () => NpcLine("Your loss."));
        }

        private void Execute(DealResponse response)
        {
            if (!IsOpen || driver?.Context == null) return;
            var result = AgentActionExecutor.ExecuteDeal(driver.Context, response);
            SystemLine(result.ok ? $"Deal done: {response.terms.Describe(World)}." : $"No deal: {result.reason}");
            if (result.ok && (response.terms.supportVotePromise || response.terms.lend || response.terms.IsSale)) View.Stamp("PACT SEALED", true);
            Log("deal", npc.AgentId, result.ok ? result.detail : result.reason);
            View.SetMood(Mood());
        }

        private void ShowOfferCard(DealOffer offer)
        {
            string item = World.GetItem(offer.IsSale ? offer.giveItemId : offer.wantItemId)?.displayName ?? "item";
            if (offer.IsSale)
            {
                View.ShowCard($"{First().ToUpperInvariant()} OFFERS A TRADE", $"The {item} for your promise to back {First()} for a seat.", null,
                              "Your vote promise will be checked in the finale.", "Accept", "Decline",
                              () => Execute(new DealResponse
                              {
                                  accepted = true, option = "sale",
                                  terms = new DealOffer { proposerId = npc.AgentId, responderId = Player, giveItemId = offer.giveItemId, buyerPromisesSupport = true },
                              }),
                              () => NpcLine("Think about it."));
                return;
            }
            if (!World.HasItem(Player, offer.wantItemId)) return;
            View.ShowCard($"{First().ToUpperInvariant()} ASKS", $"{npc.Profile.displayName} asks you for the {item}.", null, null, "Give it", "Refuse",
                          () => GiveTo(offer.wantItemId), () => NpcLine("I'll remember that."));
        }

        private void ChipGive()
        {
            var mine = World.GetItemsHeldBy(Player);
            if (mine.Count == 0) { SystemLine("You carry nothing."); return; }
            View.ShowChoices("Give…", mine.Select(i => (i.displayName, (Action)(() => { if (CountTurn()) GiveTo(i.itemId); }))).ToList());
        }

        private void GiveTo(string itemId)
        {
            if (!IsOpen) return;
            string name = World.GetItem(itemId)?.displayName ?? itemId;
            if (World.TryGiveItem(Player, npc.AgentId, itemId, out var why)) { NpcLine($"The {name}. Thank you, I won't forget it."); Log("give", npc.AgentId, itemId); }
            else SystemLine(why);
            View.SetMood(Mood());
        }

        private void ChipAccuse()
        {
            var options = World.AllCharacters.Where(c => c != Player).OrderBy(c => c, StringComparer.Ordinal)
                .Select(c => (c == npc.AgentId ? "You! (them)" : World.GetDisplayName(c), (Action)(() => Accuse(c)))).ToList();
            View.ShowChoices("Accuse whom of sabotage?", options);
        }

        private void Accuse(string target)
        {
            var claim = new Claim
            {
                subjectId = target, predicate = ClaimPredicate.IsSaboteur, speakerId = Player, statedConfidence = 0.8f,
                assertedOpinion = new Opinion(0.8f, 0f, 0.2f, 0.3f),
            };
            string text = $"{(target == npc.AgentId ? "You are" : World.GetDisplayName(target) + " is")} sabotaging the escape.";
            if (Llm != null) { ShareFromPlayer(claim, text); _ = PlayerTurn(text, extract: false); return; }
            if (!CountTurn()) return;
            PlayerLine(text);
            ShareFromPlayer(claim, text);
        }

        private void ChipEvidence()
        {
            var options = new List<(string, Action)>();
            var seen = new HashSet<string>();
            foreach (var e in Round.Events.History.Where(e => e.witnesses.Contains(Player)).Reverse())
            {
                var claim = ProofFor(e);
                if (claim == null || claim.subjectId == Player || !seen.Add(claim.Key)) continue;
                var c = claim;
                options.Add(($"{Round.Exchange.Describe(c)}  (you saw it at {e.gameTime / 60:0}:{e.gameTime % 60:00})", () => ShowProof(c)));
                if (options.Count >= 8) break;
            }
            View.ShowChoices("Show proof of something you saw", options);
        }

        /// <summary>A claim that a witnessed event proves (ClaimVerifier checks it again before delivery).</summary>
        private static Claim ProofFor(WorldEvent e)
        {
            Claim C(string s, ClaimPredicate p, string o) => new Claim
            {
                subjectId = s, predicate = p, objectId = o, speakerId = Player, statedConfidence = 0.95f, evidencePresented = true,
                originEvidenceEventId = e.eventId, assertedOpinion = new Opinion(0.95f, 0f, 0.05f, 0.3f),
            };
            switch (e.type)
            {
                case WorldEventType.ItemPickedUp: return e.actorId != null ? C(e.actorId, ClaimPredicate.Stole, e.itemId) : null;
                case WorldEventType.ItemGiven: return e.targetId != null ? C(e.targetId, ClaimPredicate.Holds, e.itemId) : null;
                case WorldEventType.RepairCompleted: return e.actorId != null ? C(e.actorId, ClaimPredicate.Did, e.targetId) : null;
                case WorldEventType.PromiseBroken: return e.actorId != null ? C(e.actorId, ClaimPredicate.Broke, e.promiseId) : null;
            }
            return null;
        }

        private void ShowProof(Claim claim)
        {
            string text = $"I saw it myself: {Round.Exchange.Describe(claim)}.";
            if (Llm != null) { ShareFromPlayer(claim, text); _ = PlayerTurn("[shows proof] " + text, extract: false); return; }
            if (!CountTurn()) return;
            PlayerLine(text);
            ShareFromPlayer(claim, text);
        }

        private void ChipPromise()
        {
            var options = new List<(string, Action)>();
            for (int i = 0; i < PactTemplates.Length; i++)
            {
                int t = i;
                options.Add((PactTemplates[i], () => PromiseParams(t)));
            }
            View.ShowChoices("Make a promise", options);
        }

        private void PromiseParams(int template)
        {
            var items = World.AllItems.OrderBy(i => i.itemId, StringComparer.Ordinal).ToList();
            switch (template)
            {
                case 0: case 1:
                    View.ShowChoices("Which item?", items.Select(i => (i.displayName, (Action)(() => PromiseDeadline(template, i.itemId, null)))).ToList());
                    break;
                case 2:
                    ShowSealCard(CommitmentTerm.SupportVote(npc.AgentId), null, PactTemplates[2], PromiseSource.PlayerUI);
                    break;
                case 3:
                    var stations = FindObjectsByType<RepairStation>(FindObjectsSortMode.None).OrderBy(s => s.Order).ToList();
                    View.ShowChoices("Which repair?", stations.Select(s => (s.DisplayName, (Action)(() => PromiseDeadline(3, s.TaskId, null)))).ToList());
                    break;
                case 4:
                    View.ShowChoices("Where?", RoomZone.All.OrderBy(z => z.RoomId, StringComparer.Ordinal)
                        .Select(z => (z.DisplayName, (Action)(() => PromiseDeadline(4, z.RoomId, null)))).ToList());
                    break;
                default:
                    View.ShowChoices("You give them…", items.Select(i => (i.displayName, (Action)(() =>
                        View.ShowChoices("…if they give you…", items.Where(j => j.itemId != i.itemId)
                            .Select(j => (j.displayName, (Action)(() => PromiseDeadline(5, i.itemId, j.itemId)))).ToList())))).ToList());
                    break;
            }
        }

        private void PromiseDeadline(int template, string arg, string arg2)
        {
            View.ShowChoices("By when?", Deadlines.Select((d, i) => (d, (Action)(() =>
            {
                float now = Round.GameTime;
                var dl = i == 0 ? Deadline.BeforeEvent(WorldEventType.ElevatorOperational) : i == 1 ? Deadline.AtTime(now + 120f) : Deadline.None();
                CommitmentTerm term = template switch
                {
                    0 => CommitmentTerm.Give(arg, dl),
                    1 => CommitmentTerm.NotGive(arg, null, dl),
                    3 => CommitmentTerm.DoTask(arg, dl),
                    4 => CommitmentTerm.Meet(arg, dl),
                    _ => CommitmentTerm.Give(arg, dl),
                };
                var antecedent = template == 5 ? CommitmentTerm.Give(arg2, dl) : null;
                ShowSealCard(term, antecedent, PactTemplates[template], PromiseSource.PlayerUI);
            }))).ToList());
        }

        private bool CountTurn()
        {
            if (Turns >= TurnLimit) { NpcLine(Farewell()); return false; }
            Turns++;
            View.SetTurns(TurnLimit - Turns, TurnLimit);
            if (Turns >= TurnLimit) { View.SetInputEnabled(false); _ = CloseSoon(conversation, 3f); }
            return true;
        }

        // ================================================================== NPC initiative

        private void OnConversationRequest(ConversationRequest r)
        {
            if (Experiment.IsActive || IsOpen || r == null || Round == null) return;
            string room = World.GetCharacterRoom(Player);
            if (room == null || World.GetCharacterRoom(r.npcId) != room) return;
            if (PendingInitiative != null && Time.unscaledTime < initiativeUntil) return;     // one at a time
            if (lastInitiative.TryGetValue(r.npcId, out var t) && Time.unscaledTime - t < initiativeCooldown) return;
            lastInitiative[r.npcId] = Time.unscaledTime;
            PendingInitiative = r;
            initiativeUntil = Time.unscaledTime + initiativeSeconds;
            View.ShowInitiative($"{World.GetDisplayName(r.npcId)} {r.reason}.    [E] talk  ·  [Q] ignore");
            Log("initiative", r.npcId, r.reason);
        }

        private void UpdateInitiative()
        {
            if (PendingInitiative == null) return;
            if (Time.unscaledTime > initiativeUntil || FirstPersonController.InputBlocked) { ClearInitiative(); return; }
            if (InputReader.DismissPressed) { Log("initiative_ignored", PendingInitiative.npcId, PendingInitiative.reason); ClearInitiative(); return; }
            if (InputReader.InteractPressed)
            {
                var target = AgentController.All.FirstOrDefault(a => a.AgentId == PendingInitiative.npcId);
                Open(target, PendingInitiative);
            }
        }

        private void ClearInitiative()
        {
            PendingInitiative = null;
            View.HideInitiative();
        }

        // ================================================================== visible outcomes

        private void OnWorldEvent(WorldEvent e)
        {
            if (!IsOpen || !e.witnesses.Contains(Player)) return;
            if (e.actorId != npc.AgentId && e.targetId != npc.AgentId) return;
            switch (e.type)
            {
                case WorldEventType.ItemGiven when e.actorId == npc.AgentId:
                case WorldEventType.ItemPickedUp when e.actorId == npc.AgentId:
                case WorldEventType.ItemDropped when e.actorId == npc.AgentId:
                case WorldEventType.DoorUnlocked when e.actorId == npc.AgentId:
                    SystemLine(AgentContextBuilder.Normalise(e.description).Replace("the player", "you"));
                    break;
                case WorldEventType.ClaimShared when e.actorId == npc.AgentId && e.targetId == Player:
                    var c = Round.Exchange.GetClaim(e.claimId);
                    if (c != null) SystemLine($"{First()} tells you: {Round.Exchange.Describe(c)}.");
                    break;
            }
        }

        // ================================================================== lines

        private void PlayerLine(string text)
        {
            View.AddLine("You", theme.emerald, text);
            Transcript.Add(new DialogueLine { speakerId = Player, speakerName = "the player", text = text });
            Log("line", Player, text);
        }

        private void NpcLine(string text)
        {
            if (npc == null || string.IsNullOrWhiteSpace(text)) return;
            View.AddLine(First(), theme.oxblood, text, typewriterEffect: true);
            Transcript.Add(new DialogueLine { speakerId = npc.AgentId, speakerName = npc.Profile.displayName, text = text });
            body?.Say(text);
            NpcSpeech.Raise(npc.AgentId, text);
            Log("line", npc.AgentId, text);
        }

        private void SystemLine(string text) => View.AddLine(null, theme.mutedInk, text, system: true);

        [Serializable]
        private class DialogueLog
        {
            public string kind, characterId, npcId, text;
            public int turn, conversation;
        }

        private void Log(string kind, string who, string text) =>
            Round?.Logger.Log("dialogue", new DialogueLog { kind = kind, characterId = who, npcId = npc?.AgentId, text = text, turn = Turns, conversation = conversation });

        // ================================================================== offline words

        /// <summary>First name without a title ("Dr. Iris Chen" → "Iris").</summary>
        private string First() => npc.Profile.displayName.Split(' ').FirstOrDefault(w => !w.EndsWith(".")) ?? npc.Profile.displayName;

        private string Greeting()
        {
            float e = npc.Relationships.Trust(Player).Expectation;
            if (e >= 0.6f) return "Good, it's you. What do you need?";
            if (e < 0.4f) return "What do you want?";
            var barks = npc.Profile.barks;
            return barks != null && barks.Length > 0 ? barks[rng.Next(barks.Length)] : "Yes?";
        }

        private string FallbackBark()
        {
            var barks = npc.Profile.barks;
            string[] generic = { "Give me a moment.", "Hold that thought.", "Not now. Let me think." };
            return barks != null && barks.Length > 0 && rng.NextDouble() < 0.5 ? barks[rng.Next(barks.Length)] : generic[rng.Next(generic.Length)];
        }

        private string Farewell() => npc.Relationships.Trust(Player).Expectation >= 0.55f ? "Talk later. Watch your back." : "We're done here.";
        private string SealedLine() => npc.Profile.loyalty >= 0.6f ? "Deal. I hold people to their word." : "Fine. We'll see if you mean it.";

        /// <summary>Offline answer: the NPC's own beliefs and situation knowledge, never the engine truth.</summary>
        private string OfflineReply(string utterance)
        {
            string lower = utterance.ToLowerInvariant();
            foreach (var id in World.AllCharacters.Where(c => c != Player && c != npc.AgentId))
                if (Mentions(lower, World.GetDisplayName(id))) return BeliefAnswer(id);
            foreach (var item in World.AllItems)
                if (Mentions(lower, item.displayName)) return BeliefAnswer(item.itemId);
            return FallbackBark();
        }

        private static bool Mentions(string lower, string name) =>
            !string.IsNullOrEmpty(name) && name.ToLowerInvariant().Split(' ').Where(w => w.Length > 3 && w != "room").Any(lower.Contains);

        private string BeliefAnswer(string id)
        {
            var b = npc.Beliefs.All.Where(x => (x.subjectId == id || x.objectId == id) && x.Expectation >= 0.5f)
                       .OrderByDescending(x => x.Expectation).FirstOrDefault();
            if (b != null) return $"{(b.Expectation >= 0.8f ? "I know" : "I think")} {npc.Beliefs.Text(b).Replace("You ", "you ")}.";
            var fact = npc.Mind.Situation.Item(id);
            if (fact != null)
            {
                if (fact.installed) return "It's already been installed.";
                if (fact.holderId != null) return $"Last I knew, {(fact.holderId == npc.AgentId ? "I had it" : ClaimText.Name(fact.holderId, World).Replace("You", "you") + " had it")}.";
                if (fact.roomId != null) return $"I saw it in the {RoomZone.DisplayNameOf(fact.roomId) ?? fact.roomId}.";
            }
            return "I don't know anything about that.";
        }

        /// <summary>The mood the player can perceive (never raw numbers): warm, neutral, wary, hostile, suspicious.</summary>
        public string Mood()
        {
            if (npc == null) return "";
            return (PendingInitiative != null ? "! " : "") + PerceivedMood.Of(npc.Mind, Player);
        }

        private static string Role(AgentProfile p) => string.IsNullOrEmpty(p.shortBio) ? p.archetype.ToString() : p.shortBio.Split('.')[0] + ".";

        private List<string> RetrieveFor(string utterance)
        {
            var q = new MemoryQuery { purpose = "dialogue" };
            q.tags.Add(MemoryTags.Char(Player));
            string lower = utterance.ToLowerInvariant();
            foreach (var id in World.AllCharacters.Where(c => c != Player && c != npc.AgentId))
                if (Mentions(lower, World.GetDisplayName(id))) q.tags.Add(MemoryTags.Char(id));
            foreach (var item in World.AllItems)
                if (Mentions(lower, item.displayName)) q.tags.Add(MemoryTags.Item(item.itemId));
            string room = World.GetCharacterRoom(npc.AgentId);
            if (room != null) q.tags.Add(MemoryTags.Room(room));
            return npc.Retriever.Retrieve(q).items.Select(r => r.memoryId).ToList();
        }

        private static string Short(string s) => string.IsNullOrEmpty(s) ? "" : s.Length <= 60 ? s : s.Substring(0, 57) + "...";
        private static string Capital(string s) => string.IsNullOrEmpty(s) ? "Not worth it" : char.ToUpperInvariant(s[0]) + s.Substring(1);

        // ================================================================== portrait

        /// <summary>Where to look to see a character's face.</summary>
        public static Vector3 HeadOf(AgentController a) => Head(a);

        private static Vector3 Head(AgentController a)
        {
            var model = a.GetComponent<NpcAnimator>();
            if (model != null && model.HeadBone != null) return model.HeadBone.position + Vector3.up * 0.08f;
            var col = a.GetComponentInChildren<Collider>();
            return col != null ? new Vector3(col.bounds.center.x, col.bounds.max.y - 0.25f, col.bounds.center.z) : a.transform.position + Vector3.up * 1.6f;
        }

        private Texture StartPortrait(AgentController a)
        {
            if (portraitCamera == null)
            {
                portraitTexture = new RenderTexture(384, 460, 16) { name = "NpcPortrait" };
                var go = new GameObject("PortraitCamera");
                go.transform.SetParent(transform, false);
                portraitCamera = go.AddComponent<Camera>();
                portraitCamera.targetTexture = portraitTexture;
                portraitCamera.fieldOfView = 28f;
                portraitCamera.nearClipPlane = 0.05f;
                portraitCamera.farClipPlane = 12f;
                portraitCamera.clearFlags = CameraClearFlags.SolidColor;
            }
            portraitCamera.backgroundColor = Color.Lerp(theme.midnight, a.Profile.signatureColor, 0.25f);
            portraitCamera.enabled = true;
            UpdatePortrait();
            return portraitTexture;
        }

        private void UpdatePortrait()
        {
            if (portraitCamera == null || npc == null) return;
            var head = Head(npc);
            portraitCamera.transform.position = head + npc.transform.forward * 1.15f + Vector3.up * 0.05f;
            portraitCamera.transform.LookAt(head - Vector3.up * 0.1f);
        }

        private void StopPortrait()
        {
            if (portraitCamera != null) portraitCamera.enabled = false;
        }
    }
}

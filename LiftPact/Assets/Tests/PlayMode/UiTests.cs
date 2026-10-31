using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Finale;
using LiftPact.UI;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Phase 10: the flow from menu to round, no IMGUI in normal play, what the screens may and may not show, the accessibility settings.</summary>
    public class UiTests
    {
        private const string Me = CharacterIdentity.PlayerId;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            GameSettings.ResetAll();
            GameFlow.SkipFrontEnd = true;
            GameFlow.ResetForTests();
            ResearchMode.Enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameSettings.ResetAll();
            GameFlow.SkipFrontEnd = true;
            GameFlow.ResetForTests();
            ResearchMode.Enabled = false;
            Experiment.Current = null;
            RoundManager.SeedOverride = null;
            Time.timeScale = 1f;
            yield return null;
        }

        private static IEnumerator Load()
        {
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return null;
        }

        private static List<MonoBehaviour> LiveImgui() =>
            Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)
                  .Where(m => m.isActiveAndEnabled && m.GetType().GetMethod("OnGUI", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null).ToList();

        // ================================================================== flow

        [UnityTest]
        public IEnumerator Menu_FreezesTheRound_LogsNothing_ThenPlayStartsWithTheChosenSeedAndMode()
        {
            GameFlow.SkipFrontEnd = false;
            GameFlow.ResetForTests();
            yield return Load();

            Assert.IsTrue(GameFlow.InMenu);
            Assert.AreEqual(0f, Time.timeScale, "The hotel is scenery while the menu is up.");
            var ui = GameUi.Instance;
            Assert.IsTrue(ui.Menu.IsOpen);
            Assert.IsFalse(ui.Hud.gameObject.activeSelf, "No HUD in the menu.");
            var round = RoundManager.Instance;
            Assert.IsFalse(File.Exists(round.Logger.LogFilePath), "The menu's scenery round must not write a log.");
            Assert.AreEqual(0f, round.GameTime, 0.001f);
            Assert.IsEmpty(LiveImgui().Select(m => m.GetType().Name));
            StringAssert.Contains("AI service", MenuView.PrivacyNote);

            // Nothing floats over the scenery.
            yield return new WaitForSecondsRealtime(0.3f);
            var labels = Object.FindObjectsByType<NpcNameLabel>(FindObjectsSortMode.None);
            Assert.AreEqual(5, labels.Length);
            foreach (var l in labels)
                Assert.IsFalse(l.GetComponent<Renderer>().enabled, $"{l.name} enabled={l.enabled} active={l.gameObject.activeInHierarchy} inFrontEnd={GameFlow.InFrontEnd} main={Camera.main}");
            Assert.IsNotNull(ui.Menu.root.GetComponentsInChildren<TextMeshProUGUI>(true).FirstOrDefault(t => t.text == MenuView.PrivacyNote), "The privacy note is on the menu.");

            // Calm mode + a typed seed.
            ui.Menu.mode.onClick.Invoke();
            Assert.IsTrue(GameFlow.CalmMode);
            ui.Menu.seedInput.text = "4242";
            ui.Menu.play.onClick.Invoke();
            yield return null;
            yield return null;

            Assert.AreEqual(FlowState.Intro, GameFlow.State);
            ui = GameUi.Instance;
            round = RoundManager.Instance;
            Assert.AreEqual(4242, round.Seed);
            Assert.IsEmpty(round.Setup.saboteurId, "Calm mode has no saboteur.");
            Assert.IsTrue(File.Exists(round.Logger.LogFilePath), "A real round logs.");
            Assert.AreEqual(0f, Time.timeScale, "The clock waits for the intro.");
            Assert.IsTrue(ui.Intro.IsOpen);
            Assert.LessOrEqual(FrontEnd.IntroSeconds, 30f, "The intro's limit.");

            // Skip: the clock starts at zero, the HUD comes up.
            Object.FindAnyObjectByType<FrontEnd>().Skip();
            yield return null;
            yield return null;
            Assert.AreEqual(FlowState.Playing, GameFlow.State);
            Assert.AreEqual(1f, Time.timeScale);
            Assert.IsTrue(ui.Hud.gameObject.activeSelf);
            Assert.Less(round.GameTime, 1f, "The intro must not eat the round's clock.");
            Assert.IsFalse(ui.Intro.IsOpen);

            // Restart same seed skips the intro and keeps the mode.
            GameFlow.Restart(round.Seed);
            yield return null;
            yield return null;
            Assert.AreEqual(4242, RoundManager.Instance.Seed);
            Assert.AreEqual(FlowState.Playing, GameFlow.State);
            Assert.AreEqual(1f, Time.timeScale);

            // And the second Play of a session skips the intro too.
            GameFlow.ToMenu();
            yield return null;
            yield return null;
            Assert.IsTrue(GameFlow.InMenu);
            Assert.IsTrue(GameUi.Instance.Menu.IsOpen);
            GameFlow.Play(null);
            yield return null;
            yield return null;
            Assert.AreEqual(FlowState.Playing, GameFlow.State);
            Assert.AreNotEqual(4242, RoundManager.Instance.Seed, "No seed typed: a new one.");
        }

        [Test]
        public void MenuSeed_OnlyPositiveNumbersCount()
        {
            Assert.AreEqual(77, FrontEnd.ParseSeed("77"));
            Assert.IsNull(FrontEnd.ParseSeed(""));
            Assert.IsNull(FrontEnd.ParseSeed("-4"));
            Assert.IsNull(FrontEnd.ParseSeed("abc"));
        }

        [UnityTest]
        public IEnumerator NormalPlay_RunsNoImgui_ResearchMode_BringsEveryToolBack()
        {
            yield return Load();
            Assert.IsEmpty(LiveImgui().Select(m => m.GetType().Name), "No IMGUI in normal play.");
            Assert.IsNull(GameUi.Instance.Hud.researchPlaque.gameObject.activeSelf ? "shown" : null, "The overlay is Research mode's.");

            ResearchMode.Enabled = true;
            yield return null;
            yield return null;
            var live = LiveImgui().Select(m => m.GetType().Name).ToList();
            foreach (var tool in new[] { "WorldDebugPanel", "AgentInspector", "TellDebugMenu", "PactMenu" })
                CollectionAssert.Contains(live, tool);
            Assert.IsTrue(GameUi.Instance.Hud.researchPlaque.gameObject.activeSelf, "The experiment overlay.");
            StringAssert.Contains("condition C", GameUi.Instance.Hud.researchText.text);

            ResearchMode.Enabled = false;
            yield return null;
            yield return null;
            Assert.IsEmpty(LiveImgui().Select(m => m.GetType().Name));
        }

        [UnityTest]
        public IEnumerator InExperiments_NoInterfaceExistsAtAll()
        {
            GameFlow.SkipFrontEnd = false; // experiments must skip the front end by themselves
            GameFlow.ResetForTests();
            Experiment.Current = new ExperimentSettings { seed = 9, timeScale = 1f, frameStep = 0f, roundSeconds = 30f, outputDir = Application.temporaryCachePath, runId = "uitest" };
            try
            {
                yield return Load();
                Assert.IsFalse(GameFlow.InFrontEnd);
                Assert.AreNotEqual(0f, Time.timeScale);
                Assert.IsNull(GameUi.Instance, "GameUi stays off.");
                Assert.IsNull(Object.FindAnyObjectByType<HudView>());
                Assert.IsNull(Object.FindAnyObjectByType<MenuView>());
                Assert.IsNull(Object.FindAnyObjectByType<LedgerView>());
                Assert.IsEmpty(LiveImgui().Select(m => m.GetType().Name));
            }
            finally
            {
                Experiment.Current = null;
                Time.captureDeltaTime = 0f;
            }
        }

        // ================================================================== what the screens may show

        [UnityTest]
        public IEnumerator Ledger_ShowsAVerdictOnlyOnceThePlayerHasLearnedIt()
        {
            yield return Load();
            var round = RoundManager.Instance;
            string npc = AgentController.All.First().AgentId;
            var p = round.Promises.Propose(npc, Me, CommitmentTerm.SupportVote(Me), null, null, PromiseSource.PlayerUI, out _);
            Assert.IsNotNull(p);
            Assert.IsTrue(round.Promises.Accept(p.promiseId, Me, out _));

            // Broken in truth, but nobody told the player: it still reads ACTIVE.
            p.status = PromiseStatus.Broken;
            var e = LedgerView.Entries(round.Promises, round.World, Me).Single(x => x.promiseId == p.promiseId);
            Assert.AreEqual(PromiseStatus.Active, e.shown);
            Assert.IsFalse(e.mine);

            p.informedOfVerdict.Add(Me);
            e = LedgerView.Entries(round.Promises, round.World, Me).Single(x => x.promiseId == p.promiseId);
            Assert.AreEqual(PromiseStatus.Broken, e.shown);

            var ui = GameUi.Instance;
            ui.ToggleScreen(ui.Ledger);
            yield return null;
            Assert.IsTrue(ui.Ledger.IsOpen);
            var words = ui.Ledger.root.GetComponentsInChildren<TextMeshProUGUI>().Select(t => t.text).ToList();
            CollectionAssert.Contains(words, "BROKEN");
            Assert.IsTrue(FirstPersonControllerBlocked(), "The notebook takes the mouse.");
            ui.CloseScreen();
            Assert.IsFalse(ui.Ledger.IsOpen);
            Assert.IsFalse(FirstPersonControllerBlocked());

            // It stamps once, the moment the player learns it.
            float until = Time.realtimeSinceStartup + 1.5f;
            while (ui.Hud.StampWord == null && Time.realtimeSinceStartup < until) yield return null;
            StringAssert.Contains("BROKEN", ui.Hud.StampWord ?? "");
        }

        private static bool FirstPersonControllerBlocked() => LiftPact.Player.FirstPersonController.InputBlocked;

        /// <summary>A pact to the player, broken and known: the shake, unless Reduce motion is on.</summary>
        private static IEnumerator LearnOfBetrayal(string npc, System.Action<float> moved)
        {
            var round = RoundManager.Instance;
            var p = round.Promises.Propose(npc, Me, CommitmentTerm.SupportVote(Me), null, null, PromiseSource.PlayerUI, out _);
            round.Promises.Accept(p.promiseId, Me, out _);
            p.status = PromiseStatus.Broken;
            p.informedOfVerdict.Add(Me);
            var cam = Camera.main.transform;
            var home = cam.localPosition;
            float most = 0f, until = Time.realtimeSinceStartup + 1.2f;
            while (Time.realtimeSinceStartup < until)
            {
                most = Mathf.Max(most, Vector3.Distance(cam.localPosition, home));
                yield return null;
            }
            moved(most);
            Assert.AreEqual(home, cam.localPosition, "The camera goes back where it was.");
        }

        [UnityTest]
        public IEnumerator BetrayalShake_RespectsReduceMotion()
        {
            yield return Load();
            var npcs = AgentController.All.ToList();
            float moved = 0f;
            yield return LearnOfBetrayal(npcs[0].AgentId, m => moved = m);
            Assert.Greater(moved, 0.001f, "A betrayal shakes the camera.");
            yield return new WaitForSecondsRealtime(2f); // the next stamp waits its turn

            GameSettings.ReduceMotion = true;
            yield return LearnOfBetrayal(npcs[1].AgentId, m => moved = m);
            Assert.AreEqual(0f, moved, 0.0001f, "Reduce motion: no shake.");
            StringAssert.Contains("BROKEN", GameUi.Instance.Hud.StampWord ?? "", "The stamp still says so.");
        }

        [UnityTest]
        public IEnumerator Dossier_ShowsWhatYouWereToldAndByWhom_AndNothingPrivate()
        {
            yield return Load();
            var round = RoundManager.Instance;
            var ui = GameUi.Instance;
            var npcs = AgentController.All.ToList();
            var speaker = npcs[0];
            var subject = npcs[1];

            // The same room, and a real claim through the engine.
            round.World.SetCharacterRoom(Me, "Lobby");
            round.World.SetCharacterRoom(speaker.AgentId, "Lobby");
            var claim = new Claim
            {
                subjectId = subject.AgentId, predicate = ClaimPredicate.IsSaboteur, speakerId = speaker.AgentId, statedConfidence = 0.7f,
                assertedOpinion = new Opinion(0.7f, 0f, 0.3f, 0.3f),
            };
            Assert.IsNotNull(round.Exchange.TryShare(speaker.AgentId, Me, claim, out var why), why);
            Assert.AreEqual(1, ui.Knowledge.TellMe.Count);

            ui.ToggleScreen(ui.Dossier);
            ui.Dossier.Show(subject, round, ui.Knowledge, ui.Portraits);
            yield return null;
            string page = ui.Dossier.PageText;
            StringAssert.Contains("sabotaging", page);
            StringAssert.Contains(speaker.Profile.displayName + " told you", page);
            Assert.IsNotNull(ui.Dossier.photo.texture, "A polaroid.");

            // None of the private facts, for any NPC.
            foreach (var a in npcs)
            {
                ui.Dossier.Show(a, round, ui.Knowledge, ui.Portraits);
                yield return null;
                page = ui.Dossier.PageText;
                var objective = a.State.PrivateObjective;
                if (objective != null)
                {
                    StringAssert.DoesNotContain(objective.objectiveId, page);
                    StringAssert.DoesNotContain(objective.description, page);
                }
                StringAssert.DoesNotContain("Expectation", page);
                StringAssert.DoesNotContain("trust", page.ToLowerInvariant());
            }
            ui.CloseScreen();
        }

        [UnityTest]
        public IEnumerator Board_PinsNotes_StringsThemToPeople_AndTheLobbyBoardMirrorsIt()
        {
            yield return Load();
            var round = RoundManager.Instance;
            var ui = GameUi.Instance;
            var npcs = ui.Npcs();

            ui.ToggleScreen(ui.Board);
            yield return null;
            Assert.AreEqual(0, ui.Board.Counts.notes);
            ui.CloseScreen();

            round.World.SetCharacterRoom(Me, "Lobby");
            round.World.SetCharacterRoom(npcs[0].AgentId, "Lobby");
            var claim = new Claim
            {
                subjectId = npcs[1].AgentId, predicate = ClaimPredicate.Lied, speakerId = npcs[0].AgentId, statedConfidence = 0.7f,
                assertedOpinion = new Opinion(0.7f, 0f, 0.3f, 0.3f),
            };
            Assert.IsNotNull(round.Exchange.TryShare(npcs[0].AgentId, Me, claim, out var why), why);

            ui.ToggleScreen(ui.Board);
            yield return null;
            Assert.AreEqual(1, ui.Board.Counts.notes);
            Assert.AreEqual(1, ui.Board.Counts.strings, "From the note to the person it's about.");
            Assert.AreEqual(1, ui.Board.area.GetComponentsInChildren<Transform>().Count(x => x.name == "String"));
            ui.CloseScreen();

            var prop = ui.BoardProp;
            Assert.IsNotNull(prop, "The physical board in the lobby.");
            Assert.IsNotNull(prop.GetComponent<Collider>(), "E needs something to hit.");
            Assert.IsNotNull(prop.Surface, "The board's face must survive the scene's static merging.");
            Assert.AreSame(prop.Texture, prop.Surface.material.GetTexture("_BaseMap"), "The face shows the drawn board.");
            StringAssert.Contains("evidence board", prop.GetPrompt(Me));
            float until = Time.realtimeSinceStartup + 2.5f;
            while (prop.Counts.notes != 1 && Time.realtimeSinceStartup < until) yield return null;
            Assert.AreEqual(1, prop.Counts.notes, "The lobby board shows the same note.");
            Assert.AreEqual(1, prop.Counts.strings);
        }

        // ================================================================== hints

        [UnityTest]
        public IEnumerator Hints_ShowOnceEver_OneAtATime()
        {
            yield return Load();
            var ui = GameUi.Instance;
            ui.Hints.Request("npc");
            ui.Hints.Request("item");
            yield return null;
            yield return null;
            Assert.IsTrue(ui.Hud.HintVisible);
            StringAssert.Contains("Talk", ui.Hud.HintText);
            Assert.IsTrue(GameSettings.HintSeen("npc"));
            Assert.IsFalse(GameSettings.HintSeen("item"), "One at a time: the next one waits.");

            // A new round: what was seen stays seen.
            yield return Load();
            ui = GameUi.Instance;
            ui.Hints.Request("npc");
            yield return null;
            yield return null;
            Assert.IsFalse(ui.Hud.HintVisible && ui.Hud.HintText.Contains("Talk"), "Never twice.");

            // Settings can bring them back.
            GameSettings.ResetHints();
            Assert.IsFalse(GameSettings.HintSeen("npc"));
        }

        [UnityTest]
        public IEnumerator Hint_OnFirstBetrayalWitnessed()
        {
            yield return Load();
            var round = RoundManager.Instance;
            var ui = GameUi.Instance;
            round.Events.Publish(new WorldEvent { type = WorldEventType.PromiseBroken, description = "x", actorId = AgentController.All.First().AgentId, witnesses = new List<string> { Me }, isPublic = false });
            yield return null;
            yield return null;
            StringAssert.Contains("Someone saw that", ui.Hud.HintText);
        }

        // ================================================================== settings

        [UnityTest]
        public IEnumerator Settings_PersistAndTakeEffect()
        {
            yield return Load();
            var ui = GameUi.Instance;
            var feedText = ui.Hud.roomText;
            float m = feedText.fontSize;

            GameSettings.TextSize = TextSizeOption.L;
            yield return null;
            Assert.AreEqual(m * 1.2f, feedText.fontSize, 0.01f, "Text size reaches labels straight away.");
            GameSettings.TextSize = TextSizeOption.S;
            yield return null;
            Assert.AreEqual(m * 0.9f, feedText.fontSize, 0.01f);
            GameSettings.TextSize = TextSizeOption.M;

            GameSettings.MasterVolume = 0.25f;
            Assert.AreEqual(0.25f, AudioListener.volume, 0.001f);

            GameSettings.Subtitles = false;
            ui.Hud.Subtitle("Iris", "hello");
            Assert.IsNull(ui.Hud.SubtitleText, "Subtitles off.");
            GameSettings.Subtitles = true;
            ui.Hud.Subtitle("Iris", "hello");
            StringAssert.Contains("hello", ui.Hud.SubtitleText);

            // The screen's controls write straight through.
            ui.SetPaused(true);
            ui.OpenOverlay(ui.Settings);
            yield return null;
            ui.Settings.invertY.onClick.Invoke();
            Assert.IsTrue(GameSettings.InvertY);
            ui.Settings.reduceMotion.onClick.Invoke();
            Assert.IsTrue(GameSettings.ReduceMotion);
            ui.Settings.flashlight.onClick.Invoke();
            Assert.IsTrue(GameSettings.FlashlightHold);
            ui.Settings.textSpeed.onClick.Invoke();
            Assert.AreEqual(TextSpeedOption.Fast, GameSettings.TextSpeed);
            ui.Settings.sensitivity.value = 2f;
            Assert.AreEqual(2f, GameSettings.Sensitivity, 0.001f);

            // Saved: read back from PlayerPrefs, not a cached value.
            Assert.AreEqual(2f, PlayerPrefs.GetFloat("sensitivity"), 0.001f);
            ui.CloseOverlay();
            ui.SetPaused(false);
        }

        [UnityTest]
        public IEnumerator Pause_StopsTime_AndRestartKeepsTheSeed()
        {
            yield return Load();
            var ui = GameUi.Instance;
            int seed = RoundManager.Instance.Seed;
            ui.SetPaused(true);
            Assert.AreEqual(0f, Time.timeScale);
            Assert.IsTrue(ui.Pause.IsOpen);
            StringAssert.Contains(seed.ToString(), ui.Pause.seedText.text);
            ui.Pause.resume.onClick.Invoke();
            Assert.AreEqual(1f, Time.timeScale);
            Assert.IsFalse(ui.Pause.IsOpen);

            ui.SetPaused(true);
            ui.Pause.restart.onClick.Invoke();
            yield return null;
            yield return null;
            Assert.AreEqual(seed, RoundManager.Instance.Seed);
            Assert.AreEqual(1f, Time.timeScale);
            Assert.IsFalse(GameUi.Instance.Paused);
        }

        // ================================================================== contrast

        /// <summary>WCAG contrast for every label on every screen, against the solid backing nearest above it: 4.5 : 1, or 3 : 1 for ≥ 32 px titles.</summary>
        [UnityTest]
        public IEnumerator EveryLabel_MeetsContrast_AndBodyTextIsLargeEnough()
        {
            yield return Load();
            var ui = GameUi.Instance;
            var round = RoundManager.Instance;
            ui.Ledger.Refresh(round.Promises, round.World, Me);
            ui.Dossier.Refresh(ui.Npcs(), round, ui.Knowledge, ui.Portraits);
            ui.Board.Refresh(ui.Npcs(), ui.Knowledge, ui.Portraits, round.World);
            ui.Credits.Open();
            ui.Credits.Close();
            yield return null;

            var problems = new List<string>();
            var roots = new Component[] { ui.Hud, ui.Ledger, ui.Dossier, ui.Board, ui.Pause, ui.Settings, ui.HowTo, ui.Credits, ui.Menu, ui.Intro, ui.ShareCard, DialogueController.Instance.View, FinaleDirector.Instance.View };
            int labels = 0;
            foreach (var root in roots)
                foreach (var t in root.GetComponentsInChildren<TextMeshProUGUI>(true))
                {
                    var backing = Backing(t);
                    if (backing == null) { problems.Add($"{Path(t)}: no solid backing"); continue; }
                    labels++;
                    float ratio = UITheme.Contrast(Opaque(t.color), Opaque(backing.Value));
                    float size = t.fontSize;
                    if (ratio < (size >= 32f ? 3f : 4.5f)) problems.Add($"{Path(t)}: {ratio:0.0} : 1 (size {size})");
                    if (size < 18f) problems.Add($"{Path(t)}: {size} px is under the 18 px minimum");
                }
            Assert.Greater(labels, 100);
            CollectionAssert.IsEmpty(problems, string.Join("\n", problems));

            // Runtime colours: each NPC's name on its card and in the dialogue header.
            var theme = ui.Theme;
            foreach (var a in ui.Npcs())
            {
                var c = a.Profile.signatureColor;
                Assert.GreaterOrEqual(UITheme.Contrast(Color.Lerp(c, Color.white, 0.5f), theme.midnight), 4.5f, a.Profile.displayName + " name card");
                Assert.GreaterOrEqual(UITheme.Contrast(Color.Lerp(c, Color.white, 0.35f), theme.oxblood), 3f, a.Profile.displayName + " dialogue title");
            }
            // The verdict words.
            foreach (var s in System.Enum.GetValues(typeof(PromiseStatus)).Cast<PromiseStatus>())
            {
                var (word, icon, color) = LedgerView.Verdict(theme, s, false);
                Assert.IsNotEmpty(word);
                Assert.IsNotNull(icon, "A verdict has an icon as well as a colour: " + s);
                Assert.GreaterOrEqual(UITheme.Contrast(color, theme.cream), 4.5f, word);
            }
            var icons = new[] { PromiseStatus.Fulfilled, PromiseStatus.Broken, PromiseStatus.Expired, PromiseStatus.Active }.Select(s => LedgerView.Verdict(theme, s, false).icon).ToList();
            Assert.AreEqual(icons.Count, icons.Distinct().Count(), "Kept, broken, expired and active must have different shapes.");
        }

        private static Color Opaque(Color c) => new Color(c.r, c.g, c.b, 1f);

        private static Color? Backing(TextMeshProUGUI t)
        {
            var plate = t.transform.parent != null ? t.transform.parent.Find("Backing") : null;
            if (plate != null && plate.TryGetComponent<Image>(out var solid)) return solid.color;
            for (var p = t.transform; p != null; p = p.parent)
            {
                if (!p.TryGetComponent<Image>(out var img) || img.color.a < 0.85f) continue;
                if (img.type == Image.Type.Sliced && !img.fillCenter) continue; // a frame or a stamp's ring has no middle
                return img.color;
            }
            return null;
        }

        private static string Path(Component c)
        {
            var names = new List<string>();
            for (var p = c.transform; p != null; p = p.parent) names.Insert(0, p.name);
            return string.Join("/", names) + $" \"{(c is TextMeshProUGUI t ? t.text : "")}\"";
        }

        // ================================================================== share card

        [UnityTest]
        public IEnumerator ShareCard_Is1200x630_AndSaysWhatHappened()
        {
            yield return Load();
            var ui = GameUi.Instance;
            var result = new RoundResult { seed = 31337, endReason = "voted", playerEscaped = true, supportVotes = 3, voters = 5, quota = 3 };
            result.seated.AddRange(new[] { Me, "npc_iris", "npc_marco" });
            result.votes.Add(new VoteRecord { voterId = "npc_iris", voterName = "Dr. Iris Chen", support = true, reasons = new List<string> { "You kept your promise about the fuse" } });
            result.pacts.Add(new PactRecord { promisorId = Me, promiseeId = "npc_iris", status = "Fulfilled", verifiable = true, terms = "give the fuse" });

            string Name(string id) => id == Me ? "You" : id;
            var tex = ui.ShareCard.Render(result, Name);
            Assert.AreEqual(ShareCardView.Width, tex.width);
            Assert.AreEqual(ShareCardView.Height, tex.height);
            Assert.AreEqual(1200, tex.width);
            Assert.AreEqual(630, tex.height);

            // Not blank: paper with ink on it, in a brass frame on midnight.
            var px = tex.GetPixels32();
            Assert.Greater(px.Select(c => (c.r / 16, c.g / 16, c.b / 16)).Distinct().Count(), 8, "The card rendered as a flat colour.");
            byte[] png = tex.EncodeToPNG();
            Object.Destroy(tex);

            Assert.AreEqual("ESCAPED", ui.ShareCard.title.text);
            StringAssert.Contains("31337", ui.ShareCard.seed.text);
            StringAssert.Contains("You, npc_iris, npc_marco", ui.ShareCard.seats.text);
            StringAssert.Contains("KEPT", ui.ShareCard.pacts.text);
            StringAssert.Contains("You kept your promise", ui.ShareCard.reasons.text);
            Assert.IsFalse(ui.ShareCard.gameObject.activeSelf, "Only on screen for the shot.");

            string dir = System.IO.Path.Combine(Application.temporaryCachePath, "share_test");
            string saved = WebBridge.SaveFile("card.png", png, dir);
            Assert.IsTrue(File.Exists(saved));
            var back = new Texture2D(2, 2);
            Assert.IsTrue(back.LoadImage(File.ReadAllBytes(saved)));
            Assert.AreEqual(1200, back.width);
            Assert.AreEqual(630, back.height);
            Object.Destroy(back);
            File.Delete(saved);
        }

        [Test]
        public void Torch_KeepsExposureEvenUpClose()
        {
            float At(float d) => LiftPact.Player.Flashlight.CloseFactor(d) / (d * d);
            Assert.AreEqual(1f, LiftPact.Player.Flashlight.CloseFactor(10f), 0.001f, "Full power across a room.");
            Assert.AreEqual(At(3.5f), At(1.4f), 0.001f, "The same light on a face at 1.4 m as on a wall at 3.5 m.");
            Assert.Greater(LiftPact.Player.Flashlight.CloseFactor(0f), 0f, "Never quite off.");
        }

        [UnityTest]
        public IEnumerator NameLabels_StepAside_InConversationAndUpClose()
        {
            yield return Load();
            var npc = AgentController.All.First();
            var label = npc.GetComponentInChildren<NpcNameLabel>();
            Assert.IsNotNull(label);
            var r = label.GetComponent<Renderer>();
            var cam = Camera.main.transform;
            cam.position = npc.transform.position + npc.transform.forward * 8f + Vector3.up * 1.6f;
            yield return null;
            yield return null;
            Assert.IsTrue(r.enabled, "Across a room it tells you who's who.");
            cam.position = npc.transform.position + npc.transform.forward * 1.2f + Vector3.up * 1.6f;
            yield return null;
            yield return null;
            Assert.IsFalse(r.enabled, "Up close it would fill the screen.");
        }

        [Test]
        public void EventText_ForThePlayer_HasNoInternalIds()
        {
            Assert.AreEqual("Iris told Kade: You made a promise", GameUi.Readable("Iris told Kade: You made a promise (p_001)"));
            Assert.AreEqual("Iris promised you: a seat", GameUi.Readable("Iris promised You: a seat"));
        }

        [Test]
        public void Credits_ListEveryAssetFromTheLicenceTable()
        {
            var rows = CreditsView.Parse("| Asset | Files | Author | Source | Licence | D | A |\n|---|---|---|---|---|---|---|\n| Limelight | `x` | Sorkin | Google Fonts | SIL OFL | 1 | 2 |\n| Limelight | `y` | Sorkin | Google Fonts | SIL OFL | 1 | 2 |\n| Kit | `z` | Kenney | kenney.nl | CC0 | 1 | 2 |\n");
            Assert.AreEqual(2, rows.Count, "One row per asset name.");
            Assert.AreEqual(("Kit", "Kenney", "kenney.nl", "CC0"), rows[1]);
        }
    }
}

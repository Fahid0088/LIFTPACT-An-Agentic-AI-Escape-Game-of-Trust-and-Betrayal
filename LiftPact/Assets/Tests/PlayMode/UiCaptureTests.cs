using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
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
    /// <summary>
    /// Pictures of every screen for docs/screenshots (ui_*.png), with LIFTPACT_SHOT_TAG set. Overlay canvases can't be read back,
    /// so for each shot the live canvases go through a camera on top of a render of the scene. The data shown on these shots is
    /// staged on purpose so the screens have something on them; these are pictures of the interface, not of a played round.
    /// </summary>
    public class UiCaptureTests
    {
        private const string Me = CharacterIdentity.PlayerId;
        private const int W = 1920, H = 1080;

        private static string Dir
        {
            get
            {
                string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "docs", "screenshots"));
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static void Shot(string name)
        {
            var main = Camera.main;
            var scene = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            if (main != null)
            {
                main.targetTexture = scene;
                main.Render();
                main.targetTexture = null;
            }

            var backGo = new GameObject("ShotBackground", typeof(RectTransform));
            var backCanvas = backGo.AddComponent<Canvas>();
            backCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            backCanvas.sortingOrder = -100;
            var raw = new GameObject("Raw", typeof(RectTransform));
            raw.transform.SetParent(backGo.transform, false);
            var rawRect = (RectTransform)raw.transform;
            rawRect.anchorMin = Vector2.zero;
            rawRect.anchorMax = Vector2.one;
            rawRect.offsetMin = rawRect.offsetMax = Vector2.zero;
            raw.AddComponent<RawImage>().texture = scene;

            var camGo = new GameObject("ShotCamera");
            camGo.transform.position = new Vector3(0f, -3000f, 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.orthographic = true;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 30f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowHDR = false;
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;

            var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
                .Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).OrderBy(c => c.sortingOrder).ToList();
            float plane = 25f;
            foreach (var c in canvases)
            {
                c.renderMode = RenderMode.ScreenSpaceCamera;
                c.worldCamera = cam;
                c.planeDistance = plane;
                plane = Mathf.Max(1f, plane - 2f);
            }
            Canvas.ForceUpdateCanvases();
            foreach (var c in canvases) LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)c.transform);
            Canvas.ForceUpdateCanvases();
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(Dir, $"ui_{name}.png"), tex.EncodeToPNG());

            foreach (var c in canvases)
            {
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.worldCamera = null;
            }
            UnityEngine.Object.Destroy(tex);
            cam.targetTexture = null;
            UnityEngine.Object.Destroy(camGo);
            UnityEngine.Object.Destroy(backGo);
            rt.Release();
            scene.Release();
        }

        private static IEnumerator Frames(int n = 3)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator CaptureEveryScreen()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LIFTPACT_SHOT_TAG"))) Assert.Ignore("Set LIFTPACT_SHOT_TAG to take the pictures.");
            GameSettings.ResetAll();

            // ---------------- menu + intro
            GameFlow.SkipFrontEnd = false;
            GameFlow.ResetForTests();
            SceneManager.LoadScene("Hotel_Greybox");
            yield return new WaitForSecondsRealtime(0.6f);
            yield return Frames(10); // the first load is one long frame: wait for real frames, not just for time
            Shot("menu");
            var ui = GameUi.Instance;
            ResearchMode.Enabled = true;
            ui.Menu.research.onClick.Invoke(); // off again through the button's own logic
            ui.Menu.research.onClick.Invoke(); // and on: labels and the condition selector show
            yield return Frames();
            Shot("menu_research");
            ui.Menu.research.onClick.Invoke();
            ResearchMode.Enabled = false;
            ui.OpenOverlay(ui.Settings);
            yield return Frames();
            Shot("settings");
            ui.CloseOverlay();
            ui.OpenOverlay(ui.HowTo);
            yield return Frames();
            Shot("howto");
            ui.CloseOverlay();
            ui.OpenOverlay(ui.Credits);
            yield return Frames();
            Shot("credits");
            ui.CloseOverlay();

            GameFlow.Play(1234);
            yield return Frames(4);
            ui = GameUi.Instance;
            Shot("intro_pa");
            float wait = Time.realtimeSinceStartup + FrontEnd.PaSeconds + 1.6f;
            while (Time.realtimeSinceStartup < wait) yield return null;
            Shot("intro_card");
            UnityEngine.Object.FindAnyObjectByType<FrontEnd>().Skip();
            yield return Frames(4);

            // ---------------- a round with staged contents
            var round = RoundManager.Instance;
            var npcs = ui.Npcs();
            AgentController Npc(string name) => npcs.First(n => n.Profile.displayName.Contains(name));
            var iris = Npc("Iris"); var marco = Npc("Marco"); var kade = Npc("Kade"); var vivian = Npc("Vivian");
            var player = UnityEngine.Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).Single(c => c.CharacterId == Me);

            PromiseRecord Pact(string from, string to, CommitmentTerm term, PromiseStatus shown)
            {
                var p = round.Promises.Propose(from, to, term, null, null, PromiseSource.PlayerUI, out _);
                if (p == null) return null;
                round.Promises.Accept(p.promiseId, to, out _);
                if (shown != PromiseStatus.Active)
                {
                    p.status = shown;
                    p.informedOfVerdict.Add(Me);
                }
                return p;
            }
            var items = round.World.AllItems.ToList();
            var dl = Deadline.BeforeEvent(WorldEventType.ElevatorOperational);
            Pact(Me, iris.AgentId, CommitmentTerm.SupportVote(iris.AgentId), PromiseStatus.Active);
            Pact(Me, marco.AgentId, CommitmentTerm.Give(items[0].itemId, dl), PromiseStatus.Fulfilled);
            Pact(Me, vivian.AgentId, CommitmentTerm.NotGive(items[1].itemId, null, dl), PromiseStatus.Expired);
            Pact(kade.AgentId, Me, CommitmentTerm.SupportVote(Me), PromiseStatus.Broken);
            Pact(iris.AgentId, Me, CommitmentTerm.Give(items[1].itemId, dl), PromiseStatus.Active);
            round.Promises.RecordUnverifiable(Me, kade.AgentId, "I won't tell anyone what you did", PromiseSource.PlayerUI);

            var k = ui.Knowledge;
            k.TellMe.Add(new PlayerKnowledge.Told { speakerId = iris.AgentId, subjectId = kade.AgentId, objectId = items[0].itemId, text = $"{kade.Profile.displayName} took the {items[0].displayName}", gameTime = 95f });
            k.TellMe.Add(new PlayerKnowledge.Told { speakerId = marco.AgentId, subjectId = vivian.AgentId, text = $"{vivian.Profile.displayName} is lying", heardVia = iris.Profile.displayName, gameTime = 160f });
            k.TellMe.Add(new PlayerKnowledge.Told { speakerId = vivian.AgentId, subjectId = kade.AgentId, text = $"{kade.Profile.displayName} is sabotaging the escape", shownProof = true, gameTime = 210f });
            k.Witnessed.Add(new PlayerKnowledge.Seen { actorId = kade.AgentId, itemId = items[0].itemId, type = WorldEventType.ItemPickedUp, text = $"{kade.Profile.displayName} picked up the {items[0].displayName}.", gameTime = 88f });
            k.Witnessed.Add(new PlayerKnowledge.Seen { actorId = marco.AgentId, targetId = iris.AgentId, itemId = items[1].itemId, type = WorldEventType.ItemGiven, text = $"{marco.Profile.displayName} gave {iris.Profile.displayName} the {items[1].displayName}.", gameTime = 140f });
            k.AddWant(kade.AgentId, $"wants the {items[0].displayName}");
            k.Sightings[kade.AgentId] = new PlayerKnowledge.LastSeen { room = "Lobby", mood = "wary", gameTime = 212f };

            // The HUD, looking at an NPC, with everything showing.
            round.World.TryPickUpItem(Me, items[0].itemId, out _);
            ui.Hud.Notify("Dr. Iris Chen restored power to the Generator Room.");
            ui.Hud.Notify("Kade Mercer broke a promise to you.");
            ui.Hud.Subtitle("Vivian Sloane", "\"Darling, you'll want to remember who your friends are when that door opens.\"");
            ui.Hud.ShowHint(ui.Theme.iconTalk, "Talk with E. Type anything you like, or use the plaques. They remember.", 30f);
            yield return Frames(4);
            Shot("hud");
            ui.Hud.Stamp("PACT BROKEN", ui.Theme.iconCross, ui.Theme.emergencyRed, false);
            yield return new WaitForSecondsRealtime(0.3f);
            Shot("hud_stamp");
            yield return new WaitForSecondsRealtime(2.5f);

            ui.ToggleScreen(ui.Ledger);
            yield return Frames();
            Shot("ledger");
            ui.CloseScreen();

            ui.ToggleScreen(ui.Dossier);
            ui.Dossier.Show(kade, round, k, ui.Portraits);
            yield return Frames();
            Shot("dossier");
            ui.CloseScreen();

            ui.ToggleScreen(ui.Board);
            yield return Frames();
            Shot("board");
            ui.CloseScreen();

            // The physical board in the lobby: stand in front of it.
            var cc = player.GetComponent<CharacterController>();
            cc.enabled = false;
            player.transform.SetPositionAndRotation(new Vector3(1.6f, 0.05f, -3.5f), Quaternion.Euler(0f, 180f, 0f));
            cc.enabled = true;
            ui.BoardProp.Redraw(npcs, k, ui.Portraits, round.World);
            yield return Frames();
            Shot("board_physical");

            ui.SetPaused(true);
            yield return Frames();
            Shot("pause");
            ui.SetPaused(false);

            // Text size L on the busiest screens.
            GameSettings.TextSize = TextSizeOption.L;
            ui.ToggleScreen(ui.Ledger);
            yield return Frames();
            Shot("ledger_textL");
            ui.CloseScreen();
            ui.ToggleScreen(ui.Dossier);
            ui.Dossier.Show(kade, round, k, ui.Portraits);
            yield return Frames();
            Shot("dossier_textL");
            ui.CloseScreen();
            yield return Frames();
            Shot("hud_textL");
            GameSettings.TextSize = TextSizeOption.M;

            // The dialogue panel.
            var dialogue = DialogueController.Instance;
            cc.enabled = false;
            player.transform.position = marco.transform.position + marco.transform.forward * 1.4f;
            cc.enabled = true;
            yield return Frames();
            dialogue.Open(marco);
            yield return new WaitForSecondsRealtime(1.2f);
            dialogue.View.SkipTypewriter();
            Shot("dialogue");
            dialogue.View.ShowCard("SEAL THE PACT?", "You promise Marco Reyes: back them in the final vote.", "DSL  SUPPORT_VOTE(npc_marco)", "The hotel checks this pact. Keep it, or be found out.", "Seal it", "Not now", null, null);
            yield return Frames();
            Shot("dialogue_card");
            dialogue.View.HideCard();
            dialogue.View.Stamp("PACT SEALED", true);
            yield return new WaitForSecondsRealtime(0.3f);
            Shot("dialogue_stamp");
            dialogue.Close("shot");

            // The finale's screens.
            var finale = FinaleDirector.Instance.View;
            finale.SetCountdown(44f, 720f);
            yield return Frames();
            Shot("hud_lastminute");
            finale.SetCountdown(500f, 720f);
            finale.Banner("Who do you back for a seat? Up to 2. A vote you promised and don't give counts as broken.");
            finale.ShowChoices("Your public endorsement", npcs.Select(a => (a.AgentId, a.Profile.displayName)).ToList(), 2, _ => { });
            yield return Frames();
            Shot("finale_choice");
            finale.HideChoices();
            finale.Banner("The vote.");
            finale.PrepareCards(5);
            string[] reasons =
            {
                "You kept your promise about the fuse.", "You backed them in front of everyone.", "They saw you take the keycard.",
                "Dr. Iris Chen told them you lied.", "Nothing you did stood out.",
            };
            for (int i = 0; i < 5; i++)
            {
                var a = npcs[i];
                yield return finale.RevealCard(a.Profile.displayName, a.Profile.signatureColor, i != 3, i == 1, reasons[i], 0f);
            }
            yield return Frames();
            Shot("vote_cards");
            finale.HideCards();
            finale.Banner(null);

            var result = new RoundResult
            {
                seed = 1234, endReason = "elevator_operational", playerEscaped = true, supportVotes = 4, voters = 5, quota = 3, saboteurId = kade.AgentId, saboteurBarred = true, gameSeconds = 611f, cefVow = 0.82f,
            };
            result.seated.AddRange(new[] { Me, iris.AgentId, marco.AgentId });
            for (int i = 0; i < 5; i++)
                result.votes.Add(new VoteRecord { voterId = npcs[i].AgentId, voterName = npcs[i].Profile.displayName, support = i != 3, pivotal = i == 1, reasons = new List<string> { reasons[i] } });
            result.pacts.Add(new PactRecord { promisorId = Me, promiseeId = marco.AgentId, status = "Fulfilled", verifiable = true, terms = "give the fuse" });
            result.pacts.Add(new PactRecord { promisorId = Me, promiseeId = vivian.AgentId, status = "Expired", verifiable = true, terms = "keep the keycard" });
            result.pacts.Add(new PactRecord { promisorId = Me, promiseeId = kade.AgentId, status = "Active", verifiable = false, terms = "keep quiet" });
            result.pacts.Add(new PactRecord { promisorId = kade.AgentId, promiseeId = Me, status = "Broken", verifiable = true, terms = "back you" });
            string Name(string id) => id == Me ? "You" : round.World.GetDisplayName(id) ?? id;
            finale.ShowResults(result, Name);
            finale.SetShareStatus("Saved: C:\\Users\\you\\Pictures\\LiftPact\\liftpact_seed1234.png");
            yield return Frames();
            Shot("results");
            finale.HideResults();

            var card = ui.ShareCard.Render(result, Name);
            File.WriteAllBytes(Path.Combine(Dir, "ui_share_card.png"), card.EncodeToPNG());
            UnityEngine.Object.Destroy(card);
            result.playerEscaped = false;
            result.seated.Remove(Me);
            card = ui.ShareCard.Render(result, Name);
            File.WriteAllBytes(Path.Combine(Dir, "ui_share_card_left.png"), card.EncodeToPNG());
            UnityEngine.Object.Destroy(card);

            GameSettings.ResetAll();
            GameFlow.SkipFrontEnd = true;
            GameFlow.ResetForTests();
            RoundManager.SeedOverride = null;
            Time.timeScale = 1f;
        }
    }
}

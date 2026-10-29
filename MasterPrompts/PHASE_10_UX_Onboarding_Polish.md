# PHASE 10 — UX & UI: art-deco theme, diegetic screens, onboarding, share card

> `Read MasterPrompts/PHASE_10_UX_Onboarding_Polish.md and execute it.`

## 0. Session start
Read **`MasterPrompts/04_ART_AND_UI_DIRECTION.md` §4–§6** (principles, screen list, WebGL guardrails),
`PROJECT_CONTEXT.md` §22, §24, §39. Inspect the current UI:
- IMGUI: `UI/HudOverlay.cs`, `UI/PactLedgerPanel.cs`, `Debug/*`
- uGUI from Phase 7: `UITheme`, the dialogue prefab
- the results screen from Phase 8

Before designing a screen, look at 3–5 references for that screen type in the **Game UI Database**
(gameuidatabase.com) and note what you take from each in `docs/ui_references.md`. Use them as inspiration only; don't
copy the art.

## 1. Goal
A first-time player understands the game in under 60 seconds, reads the social situation at a glance, and wants to
share their ending. Every screen uses the same art-deco theme. Debug tools stay in Research mode.

## 2. MUST HAVE
1. **UI kit from `UITheme`:**
   - Fonts (Limelight / Poiret One display, Marcellus SC labels, Josefin Sans body; OFL; recorded in LICENSES).
   - Palette, spacing scale, button / plaque / panel prefabs (brass frame, cream paper, oxblood strip).
   - Hover / click sounds; coroutine tweens.
   - An Editor script builds all prefabs. Canvas Scaler: Scale With Screen Size (1920×1080, match 0.5), 16 px safe
     margin.
2. **Replace all IMGUI in normal play** with uGUI + TMP:
   - HUD: interaction prompt plaque; room placard + repair checklist; elevator-dial countdown; inventory strip;
     notification feed; subtitles.
   - Debug panels (F1/F2/F3) remain for Research mode, restyled to the palette.
3. **Diegetic screens:**
   - **Pact Ledger (L):** a leather notebook opened in hand, handwritten-style entries, KEPT / BROKEN / EXPIRED stamps;
     only verdicts the player has learned.
   - **Dossier (J):** portraits, what *you* know they want, your pacts, what others told you, and "who told you".
   - **Evidence board (B):** a cork board with polaroids and red string between linked evidence and claims. Also a
     physical board in the lobby that mirrors it.
   - Repair status lives on in-world lights and screens; the HUD checklist is the accessible duplicate.
4. **Main menu:**
   - Live hotel scene behind it; title + tagline.
   - Play / Seed / Mode (Story = saboteur on, Calm = off) / Settings / How to play / Credits & licences.
   - **Research mode** toggle: Inspector, condition selector, experiment overlay.
   - Privacy note: "your typed messages are sent to an AI service".
5. **Intro (≤ 30 s, skippable):** blackout, PA text ("three passengers, twelve minutes"), then a pan across the 5
   strangers with name cards and one-line hooks.
6. **Onboarding:** contextual one-time hints (first item, first locked door, first NPC → "Talk", first promise →
   "Seal the pact", first betrayal witnessed → "Someone saw that…"), plus a one-screen "How to play" with icons.
7. **Juice (with restraint):** PACT SEALED / BROKEN stamps, vote-card flips, a betrayal-reveal shake (off with Reduce
   motion), elevator ding, dialogue camera framing.
8. **Settings + accessibility:**
   - sensitivity, invert Y, volumes, text size S/M/L, text speed
   - colour-blind-safe states (icon + word, never colour alone; test with a simulator)
   - reduce motion, subtitles on/off, flashlight hold vs toggle
9. **Shareable result card:** render a 1200×630 PNG (art-deco certificate: title, seats, your pacts, the top reason
   per NPC, the seed). Windows: save to a file. WebGL: browser download via `.jslib`. "Copy seed" button.
10. **Pause menu:** Resume, Settings, Restart same seed, New round, Quit to menu.
11. **Mini usability test:** 3 people who have never seen the game play one round. Log their confusions in
    `docs/playtest_notes.md`; they fill a **SUS** questionnaire; fix the top 3 issues.

## 3. NICE TO HAVE
- Local achievements (*Man of Your Word*, *Silver Tongue*, *Double Agent*, *Detective*).
- Gamepad support through `InputReader`.

## 4. Acceptance
- [ ] No IMGUI in normal play; Research mode still has every debug tool.
- [ ] Contrast ≥ 4.5 : 1 for body text (checked) and colour-blind simulator screenshots in `docs/`.
- [ ] SUS score reported (from real participants, not invented); the top 3 issues fixed.
- [ ] The result card PNG works in the Editor and WebGL (after Phase 12); all tests including the lighting gate pass.

## 5. Finish
Files, fonts/licences, the SUS result, the reference notes, update `DEVELOPMENT_STATUS.md`.

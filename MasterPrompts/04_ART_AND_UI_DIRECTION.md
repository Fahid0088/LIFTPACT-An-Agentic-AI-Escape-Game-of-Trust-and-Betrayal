# LIFTPACT — Art, Asset & UI Direction

The visual and interface bible for Phases 7, 9 and 10. It is research-backed (sources at the end).
Rule zero: **readability first, mood second.** A pretty game nobody can see or understand fails the demo.

---

## 1. Look: "Grand Hotel Noir, 1970s"
- **Stylized low-poly**, clean silhouettes, flat-ish PBR. No photorealism (cheap on WebGL, and it ages well).
- **Palette.** Brass `#C9A227`, cream `#EDE3CC`, oxblood `#6B1E24`, emerald `#1F5C4A`, midnight `#12141C`,
  emergency red `#FF4A3D`, safe green `#7CFF9A`. Each room keeps its accent:
  - Lobby: amber + crimson
  - Generator: teal-green
  - Storage: grey + hazard orange
  - Security: blue monitors
  - Lounge: purple velvet
- **Lighting is gameplay.** In a blackout you must still see. Use the measured luminance targets (mean pixel
  luminance from `LightingCaptureTests`; 0 = black, 1 = white):

  | State | Target | Measured on 2026-10-28 after the fix |
  |---|---|---|
  | Blackout (emergency red) | 0.10 – 0.20 | 0.10 – 0.16 |
  | Powered (warm) | 0.20 – 0.35 | 0.17 – 0.24 |

  Mood comes from colour, contrast, fog and the player's flashlight, **not from black screens**.
  `SceneLightingSetup` must stay: it sets the ambient probe at runtime, since unbaked scenes lose ambient light in
  Unity 6.

## 2. Free asset sources (license first!)
Record **every** asset in `LiftPact/Assets/ThirdParty/LICENSES.md`: name, author, URL, license, date downloaded.

| Need | Source | License | Notes |
|---|---|---|---|
| Characters (rigged, animated) | **Quaternius** — *Ultimate Modular Men* / *Ultimate Modular Women* / *Ultimate Animated Character Pack* (quaternius.com) | CC0 | Modular parts → distinct outfits per NPC; FBX/glTF; check each pack's page |
| Characters + 133 animations | **KayKit** — *Character Animations* + character series (kaylousberg.itch.io) | CC0 | Humanoid rigs; animations retarget to other humanoids; don't resell unmodified |
| Extra animations | **Mixamo** (Adobe account — **you** download) | Free incl. commercial games; **no redistribution of raw files** | Keep raw FBX out of public repos (add to `.gitignore`); ship only inside builds |
| Furniture / interior props | **Kenney** — *Furniture Kit*, *Building Kit* (kenney.nl / OpenGameArt) | CC0 | Chairs, sofas, tables, bookcases, doors |
| Textures / HDRIs | **Poly Haven**, **ambientCG** | CC0 | Carpet, wood, brass, wallpaper; keep 512–1024 px for WebGL |
| UI fonts | Google Fonts: **Limelight**, **Poiret One** (titles), **Marcellus SC** (labels), **Josefin Sans** (body) | SIL OFL | Hairline display fonts only at large sizes |
| Audio | **Kenney** audio packs (CC0), **Freesound** filtered to CC0 | CC0 | Record each sound's licence |

**Avoid** assets without a clear licence, "free" packs with CC-BY-NC (non-commercial clashes with a public
release), and anything ripped from commercial games.

**Download policy for Claude:** list each pack (name, URL, size, licence) and ask the user before downloading.
Packs behind a login or "name your price" page (Mixamo, some itch.io pages) are downloaded **by the user** into
`LiftPact/ThirdPartyDownloads/` (git-ignored). Claude then imports and configures them with Editor scripts.

## 3. Character design (the five NPCs must read at a glance)
| NPC | Silhouette | Signature colour | Idle "tell" |
|---|---|---|---|
| Marco Reyes (mechanic) | work jacket, tool belt, cap | orange | wipes hands, checks wrench |
| Dr. Iris Chen (analyst) | long coat, glasses, clipboard | sky blue | adjusts glasses, writes notes |
| Vivian Sloane (charmer) | red dress / stole, heels | crimson | fixes hair, smiles at you |
| Tomas Brandt (protector) | heavy coat, broad build | moss green | arms crossed, looks for Iris |
| Kade Mercer (opportunist) | hoodie, backpack | violet | fidgets, glances at exits |

- **Animation set (minimum):** idle, walk, talk-gesture, nervous idle, point, cheer, defeated, sit.
  Driven by NavMeshAgent speed and brain state.
- **Head look-at** toward the player in conversation (clamped bone rotation), so NPCs feel alive.
- **Readable social state:** a small emote icon above the head shows only what the player could perceive
  (warm, neutral, wary, hostile, suspicious, "!" when they want something). Never show raw trust numbers outside
  Research mode.
- **Portraits:** in-engine portrait camera → RenderTexture with the NPC's colour backdrop (no external art needed).

## 4. UI direction — principles (from game-UI research)
1. **Diegetic first, where it doesn't hurt clarity.** As in *Dead Space*, information lives in the world where
   possible:
   - the **pact ledger** is a physical notebook the player opens;
   - **evidence** pins to a cork board in the lobby;
   - **repair status** shows on in-world lights and screens.
   Horror and narrative games suit diegetic UI; keep a minimal HUD for clarity-critical items (interaction
   prompt, countdown).
2. **Minimal HUD.** Fewer always-on elements; show detail on demand (Tab / J / L). Avoid visual noise.
3. **Consistency.** One `UITheme` ScriptableObject holds fonts, colours, spacing and sounds, and every screen
   reads it.
4. **Readable type.** Display fonts (Limelight / Poiret One) only for titles ≥ 32 px. Body text in Josefin Sans
   ≥ 18 px on a solid backing panel. Contrast ≥ 4.5 : 1.
5. **Colour-blind safe.** Never red/green alone: pair colour with an icon or word (✔ KEPT / ✖ BROKEN).
   Test with a colour-blind simulator.
6. **Feedback ("juice") with restraint:**
   - stamp animations for PACT SEALED / BROKEN;
   - card flips for votes;
   - subtle screen shake only on betrayals (disable with Reduce motion).
7. **Dialogue panel.** A *Disco Elysium*-like right-side column: portrait, name in the signature colour, speech in
   the body font, choices as numbered lines; plus our quick-action chips (Ask / Deal / Promise / Show evidence /
   Accuse).
8. **Reference library.** Use the **Game UI Database** (gameuidatabase.com) for screen layouts, filtered by
   screen type and HUD element. Treat it as inspiration only; don't copy the art.

## 5. Screen list and art-deco styling
| Screen | Style notes |
|---|---|
| Main menu | Live hotel scene behind it, brass art-deco frame, title in Limelight, tagline in Poiret One, buttons as brass plaques with a hover glow |
| HUD | Bottom-centre interaction prompt in a small dark plaque. Top-left room name and repair checklist styled as a hotel placard. Countdown as an old elevator floor dial |
| Dialogue | Right column (above) with a cream paper texture and an oxblood header strip |
| Pact Ledger (L) | Leather notebook, handwritten-style entries, stamps KEPT / BROKEN / EXPIRED |
| Dossier (J) / Evidence board (B) | Cork board, polaroid portraits, red string between linked evidence |
| Finale vote | Five vote cards flip one by one under a spotlight; Banzhaf "pivotal" glow |
| Results / Share card | Art-deco certificate: "ESCAPED" / "LEFT BEHIND", reasons as typed slips |
| Research mode | Inspector and debug panels stay functional but adopt the palette and fonts |

## 6. Technical guardrails (WebGL)
- uGUI + TextMeshPro (robust on WebGL). Avoid heavy blur/UI shaders. Use one or two texture atlases for UI sprites.
- No tween library dependency is required (coroutine tweens are fine). If a library is used, record its licence.
- UI must scale from 1280×720 to 2560×1440 (Canvas Scaler: Scale With Screen Size, match 0.5) and keep a 16 px safe
  margin.

## Sources (checked 2026-10-28)
- Quaternius packs (CC0; per-pack licences vary — verify): https://quaternius.itch.io/ultimate-platformer-pack ·
  https://wnhub.io/news/art/item-1529
- KayKit Character Animations (CC0, 133 animations, FBX/glTF): https://kaylousberg.itch.io/kaykit-character-animations ·
  https://opengameart.org/content/kaykit-character-animations
- Kenney Furniture Kit (CC0): https://opengameart.org/content/furniture-kit
- Free CC0 textures / HDRIs (Poly Haven, ambientCG): https://app.cinevva.com/guides/free-textures-hdris-materials
- Mixamo licensing FAQ (community): https://community.adobe.com/questions-696/mixamo-faq-licensing-royalties-ownership-eula-and-tos-589400
- Diegetic UI and horror games: https://www.wayline.io/blog/diegetic-interfaces-game-design ·
  https://archive.vrroom.studio/?p=31438
- Game UI principles: https://www.strayspark.studio/blog/game-ui-ux-design-principles
- Game UI Database 2.0: https://creativebloq.com/3d/video-game-design/game-ui-database-20-is-the-ultimate-free-reference-tool-for-game-designers
- Art-deco fonts (Limelight, Poiret One, OFL): https://rightfontapp.com/family/limelight · https://rightfontapp.com/family/poiret+one
- Unity 6.3 Web optimisation (Brotli, data caching): https://docs.unity3d.com/Manual/web-optimization-player.html

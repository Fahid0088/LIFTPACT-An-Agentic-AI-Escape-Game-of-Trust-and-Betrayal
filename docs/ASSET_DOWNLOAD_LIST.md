# LIFTPACT — Asset Download List (Phase 9)

_Prepared 2026-10-28 from the official pages. Licence and contents were verified on each page. Sizes are given where the
page states them; "not listed" means the page does not say. The real size is recorded after download._

**Where files go:** `LiftPact/ThirdPartyDownloads/<PackName>/` (raw zips; git-ignored). Phase 9 imports only the
parts we use into `LiftPact/Assets/ThirdParty/` and records each one in `Assets/ThirdParty/LICENSES.md`.

## A. Characters & animation (the 5 NPCs)

| # | Pack | Source | Licence | Contents (from the page) | Size | Priority |
|---|---|---|---|---|---|---|
| A1 | **Ultimate Modular Men Pack** (Quaternius, Feb 2022) | https://quaternius.com/packs/ultimatemodularcharacters.html | **CC0** | 11 characters, each split into 4 swappable parts; 24 animations; FBX / OBJ / Blend (+ glTF per description) | not listed | **MUST** |
| A2 | **Ultimate Modular Women Pack** (Quaternius, Feb 2022) | https://quaternius.com/packs/ultimatemodularwomen.html | **CC0** | 10 characters, 4 swappable parts each, humanoid-rig version included; 24 animations; FBX / OBJ / Blend (+ glTF) | not listed | **MUST** |
| A3 | **Universal Animation Library — Standard** (Quaternius) | https://quaternius.itch.io/universal-animation-library | **CC0** | 45 retargetable humanoid animations (Standard tier), Unity-compatible rig; works with Mixamo-style rigs | **15 MB** (`Universal Animation Library[Standard].zip`) | **MUST** (talk, idle variations, gestures) |
| A4 | KayKit **Character Animations** — Free 1.1 | https://kaylousberg.itch.io/kaykit-character-animations | **CC0** | 150+ humanoid animations (general, movement, simulation, tool…), FBX + glTF | **14 MB** | optional (extra emotes / work animations) |
| A5 | **Mixamo** animations | https://www.mixamo.com | Free incl. commercial games; **raw files may not be redistributed** | any extra animation we can't find above | per clip | optional, **you download** (needs an Adobe login); never commit raw files |

Price notes: A3 and A4 are "name your own price". You can enter $0 and download the free tier. Their paid
Pro/Source tiers are not needed.

**Planned NPC mapping** (to confirm once the outfits are visible after download):

| NPC | Outfit look | Pack |
|---|---|---|
| Marco Reyes (mechanic) | worker outfit + cap | A1 |
| Dr. Iris Chen (analyst) | suit / formal + glasses | A2 |
| Vivian Sloane (charmer) | formal / dress | A2 |
| Tomas Brandt (protector) | heavy coat / suit, large build | A1 |
| Kade Mercer (opportunist) | hoodie / casual + backpack | A1 |

Signature colours come from material tints, so outfits can be recoloured to the 04 palette.

## B. Hotel interior

| # | Pack | Source | Licence | Contents | Size | Priority |
|---|---|---|---|---|---|---|
| B1 | **Ultimate House Interior Pack** (Quaternius) | https://quaternius.com/packs/ultimatehomeinterior.html | **CC0** | 123 models: doors, windows, kitchen + bathroom furniture; FBX / OBJ / Blend | not listed | **MUST** (doors, windows, bar / kitchen props) |
| B2 | **Furniture Kit** (Kenney) | https://kenney.nl/assets/furniture-kit | **CC0** | 140 files: furniture, interior, tables, chairs, beds (+ Unity-ready models) | **5.1 MB zip** (downloaded; 140 models in FBX / OBJ / GLB / DAE / STL) | **MUST** (sofas, desks, chairs, lamps, bookcases) |
| B3 | Ultimate Furniture Pack (Quaternius) | https://quaternius.com/packs/ultimatefurniture.html | **CC0** | 20 models (beds, chairs, tables), untextured | not listed | optional |

## C. Textures (Poly Haven, CC0 — download the **1K JPG** maps only, to keep the Web build small)

| # | Texture | Used for | Source |
|---|---|---|---|
| C1 | `decrepit_wallpaper` | lobby / lounge walls (eerie hotel) | https://polyhaven.com/a/decrepit_wallpaper |
| C2 | `fabric_pattern_07` | carpets, sofa fabric | https://polyhaven.com/a/fabric_pattern_07 |
| C3 | `oak_veneer_01` | reception desk, bar, doors | https://polyhaven.com/a/oak_veneer_01 |
| C4 | `metal_plate` | generator, lockers, elevator frame (tinted brass) | https://polyhaven.com/a/metal_plate |
| C5 | `tiled_floor_001` | security office floor | https://polyhaven.com/a/tiled_floor_001 |
| C6 | `gravel_concrete_03` | storage / generator floor | https://polyhaven.com/a/gravel_concrete_03 |

**Downloaded:** 25 JPGs, 14 MB in total (1.1–3.5 MB per set). See `LiftPact/ThirdPartyDownloads/DOWNLOADS_LOG.md`.

## D. UI fonts (Google Fonts, SIL Open Font License)

| # | Font | Role |
|---|---|---|
| D1 | **Limelight** | big titles (≥ 32 px) |
| D2 | **Poiret One** | tagline / elegant headings (large sizes only) |
| D3 | **Marcellus SC** | labels, buttons |
| D4 | **Josefin Sans** | body text, dialogue (≥ 18 px) |

Source: https://fonts.google.com (each font page → "Get font"). **Downloaded:** 4 TTF + OFL.txt, 0.5 MB in total.

## E. Audio (CC0)

| # | Pack | Source | Licence | Contents | Priority |
|---|---|---|---|---|---|
| E1 | **Interface Sounds** (Kenney) | https://kenney.nl/assets/interface-sounds | **CC0** | 100 UI sounds (OGG; **0.8 MB zip**, downloaded) | **MUST** (buttons, stamps, notifications) |
| E2 | **Impact Sounds** (Kenney) | https://kenney.nl/assets/impact-sounds | **CC0** | 130 impact / foley files (OGG; **0.8 MB zip**, downloaded) | **MUST** (doors, item handling, footsteps if suitable) |
| E3 | Freesound clips filtered to **CC0** | https://freesound.org (licence filter "Creative Commons 0") | **CC0** per clip | generator hum, fluorescent buzz, rain, elevator ding, hotel ambience, tense music bed — chosen one by one in Phase 9 | optional, listed clip by clip before downloading (needs a free Freesound login) |

## Totals and plan
- **MUST set:** A1, A2, A3, B1, B2, C1–C6, D1–D4, E1, E2.
- **Known sizes:** A3 15 MB (A4 adds 14 MB if wanted). Already downloaded on 2026-10-28: C1–C6, D1–D4, B2, E1, E2
  (about 21 MB; log: `LiftPact/ThirdPartyDownloads/DOWNLOADS_LOG.md`).
  Only the used parts are imported, keeping the Web build within the ≤ 40 MB budget.
- **Who downloads what:**
  - **Direct, no account** (Claude can fetch after your OK): C1–C6 (Poly Haven), D1–D4 (Google Fonts), and the Kenney
    packs B2 / E1 / E2 (choose "Continue without donating").
  - **Through a page button** (you click; the browser saves the zip): Quaternius A1 / A2 / B1 / B3 (website download
    button), itch.io A3 / A4 ("name your own price" → $0 → download).
  - **Needs your login:** A5 Mixamo, E3 Freesound.
- **Never:** CC-BY-NC packs, assets without a clear licence, or files ripped from commercial games.

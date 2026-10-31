# Third-party assets used in LIFTPACT

Every asset in `Assets/ThirdParty/` is listed here (name, author, source, licence, date). Raw downloads stay in the
git-ignored `ThirdPartyDownloads/` folder.

| Asset | Files | Author | Source | Licence | Downloaded | Added |
|---|---|---|---|---|---|---|
| Limelight | `Fonts/Limelight-Regular.ttf` (+ `OFL_Limelight.txt`) | Sorkin Type Co | Google Fonts (github.com/google/fonts) | SIL Open Font License 1.1 | 2026-10-28 | 2026-10-30 |
| Poiret One | `Fonts/PoiretOne-Regular.ttf` (+ `OFL_PoiretOne.txt`) | The Poiret One Project Authors | Google Fonts | SIL Open Font License 1.1 | 2026-10-28 | 2026-10-30 |
| Marcellus SC | `Fonts/MarcellusSC-Regular.ttf` (+ `OFL_MarcellusSC.txt`) | Brian J. Bonislawsky (Astigmatic) | Google Fonts | SIL Open Font License 1.1 | 2026-10-28 | 2026-10-30 |
| LiftPact Body (Josefin Sans, static Regular) | `Fonts/LiftPactBody-Regular.ttf` (+ `OFL_JosefinSans.txt`). The wght 400 instance of the variable font, made with fontTools. Renamed because the OFL's Reserved Font Name "Josefin Sans" can't be used on a modified version | The Josefin Sans Project Authors | Google Fonts | SIL Open Font License 1.1 | 2026-10-28 | 2026-10-31 |
| Interface Sounds 1.0 | `Audio/UI/click_002.ogg`, `maximize_006.ogg`, `close_001.ogg`, `confirmation_002.ogg`, `error_004.ogg`, `bong_001.ogg` | Kenney (www.kenney.nl) | kenney.nl/assets/interface-sounds | CC0 1.0 | 2026-10-28 | 2026-10-30 |
| Impact Sounds | `Audio/UI/impactPlate_heavy_000.ogg` (pact stamp) | Kenney (www.kenney.nl) | kenney.nl/assets/impact-sounds | CC0 1.0 | 2026-10-28 | 2026-10-30 |
| Impact Sounds | `Audio/Impact/` (footsteps on carpet, concrete, wood; soft, wood and metal impacts) | Kenney (www.kenney.nl) | kenney.nl/assets/impact-sounds | CC0 1.0 | 2026-10-28 | 2026-10-30 |
| Furniture Kit 2.0 | `KenneyFurniture/` (34 FBX + `License.txt`) | Kenney (www.kenney.nl) | kenney.nl/assets/furniture-kit | CC0 1.0 | 2026-10-28 | 2026-10-30 |
| Particle Pack | `KenneyParticles/` (16 PNG masks + `License.txt`) | Kenney (www.kenney.nl) | kenney.nl/assets/particle-pack | CC0 1.0 | 2026-10-30 | 2026-10-30 |
| Sci-fi Sounds | `Audio/SciFi/` (engine, computer, force-field and door loops, metal impact) | Kenney (www.kenney.nl) | kenney.nl/assets/sci-fi-sounds | CC0 1.0 | 2026-10-30 | 2026-10-30 |
| Music Jingles | `Audio/Jingles/` (STEEL, PIZZI, SAX, HIT subsets) | Kenney (www.kenney.nl) | kenney.nl/assets/music-jingles | CC0 1.0 | 2026-10-30 | 2026-10-30 |
| Ultimate Modular Men Pack (Feb 2022) | `Characters/Men/Men_Worker.fbx`, `Men_Suit.fbx`, `Men_Casual.fbx` (humanoid rig versions, + `Characters/License_Men.txt`) | Quaternius | quaternius.com/packs/ultimatemodularcharacters.html | CC0 1.0 | 2026-10-31 | 2026-10-31 |
| Ultimate Modular Women Pack (April 2022) | `Characters/Women/Women_Suit.fbx`, `Women_Formal.fbx` (humanoid rig versions, + `Characters/License_Women.txt`). The pack's licence file is headed "Modular Males" but states CC0 | Quaternius | quaternius.com/packs/ultimatemodularwomen.html | CC0 1.0 | 2026-10-31 | 2026-10-31 |
| Universal Animation Library (Standard) | `Animations/UAL1_Standard.fbx` (43 clips, + `Animations/License.txt`) | Quaternius | quaternius.itch.io/universal-animation-library | CC0 1.0 | 2026-10-31 | 2026-10-31 |
| Decrepit Wallpaper 1K | `PolyHaven/decrepit_wallpaper_*` | Poly Haven contributors | polyhaven.com/a/decrepit_wallpaper | CC0 1.0 | 2026-10-28 | 2026-10-30 |
| Fabric Pattern 07 1K | `PolyHaven/fabric_pattern_07_*` | Poly Haven contributors | polyhaven.com/a/fabric_pattern_07 | CC0 1.0 | 2026-10-28 | 2026-10-30 |
| Oak Veneer 01 1K | `PolyHaven/oak_veneer_01_*` | Poly Haven contributors | polyhaven.com/a/oak_veneer_01 | CC0 1.0 | 2026-10-28 | 2026-10-30 |
| Metal Plate 1K | `PolyHaven/metal_plate_*` | Poly Haven contributors | polyhaven.com/a/metal_plate | CC0 1.0 | 2026-10-28 | 2026-10-30 |
| Tiled Floor 001 1K | `PolyHaven/tiled_floor_001_*` | Poly Haven contributors | polyhaven.com/a/tiled_floor_001 | CC0 1.0 | 2026-10-28 | 2026-10-30 |
| Gravel Concrete 03 1K | `PolyHaven/gravel_concrete_03_*` | Poly Haven contributors | polyhaven.com/a/gravel_concrete_03 | CC0 1.0 | 2026-10-28 | 2026-10-30 |

Not used yet: Josefin Sans (only the variable font was downloaded; its default instance is Thin 100, too light for body
text). Body text uses TextMesh Pro's bundled Liberation Sans until a static Josefin Sans Regular is added.

UI sprites (`Assets/UI/Sprites`) are drawn in code by `UiArt.cs`, so they have no third-party licence. No music tracks are in the project yet. CC0 needs no credit; the game's credits should still thank Kenney, Quaternius and
Poly Haven. No Mixamo files are in the project.

# LIFTPACT Master Prompts — How to use this folder

These are **phase-by-phase mega prompts** that take LIFTPACT from the current foundation to a finished,
attractive, web-playable game plus a research paper. Run them **in order**, one phase per Claude Code session
(or more sessions if a phase is big).

## Files

| File | Purpose |
|---|---|
| `00_README_HOW_TO_USE.md` | this guide, the session preamble, the schedule |
| `01_RESEARCH_CONTRIBUTION_VOW.md` | **the research contribution** (VOW + headline RQ6 exploitation resistance): RQ1–RQ6, non-circularity rule, two-tier evaluation (T1 offline at scale, T2 LLM, T3 humans), metrics, venues |
| `02_LITERATURE_MAP_2024_2026.md` | papers → techniques → which phase uses them (with source links) |
| `03_GAME_THEORY_DESIGN.md` | utility model, voting, bargaining, Bayesian saboteur, QRE, Shapley |
| `04_ART_AND_UI_DIRECTION.md` | look, luminance targets, **free CC0 asset sources + licences**, character design, art-deco / diegetic UI principles, screen list |
| `PHASE_01` … `PHASE_13` (+ `PHASE_05B`) | the executable phase prompts |

## How to run a phase

In Claude Code (opened at `D:\Documents\Semester7\Agentic\Project`), type:

```
Read MasterPrompts/PHASE_0X_<name>.md and execute it.
```

Claude reads the phase prompt, which tells it to read `PROJECT_CONTEXT.md`, `DEVELOPMENT_STATUS.md` and the
design docs first.

**Rules for every phase:**
1. Close the Unity Editor before Claude runs batch-mode compiles, or tell Claude the Editor is open. Two Unity
   instances cannot open one project.
2. After each phase, **play the game yourself** for 5 minutes before starting the next phase.
3. Commit after each phase. Run `git init` once (if not done yet) with a Unity `.gitignore`.
   Add `ThirdPartyDownloads/` and raw Mixamo files to it.
4. If a phase runs long, say "stop at a compile-safe point and update DEVELOPMENT_STATUS.md". The next session
   continues from there.
5. If you are behind schedule, skip every item marked **NICE TO HAVE**. Never skip MUST HAVE.
6. **Research integrity:** results only come from logs; LLM experiments only run after you approve the projected
   cost; human-study data only comes from real participants; the paper text is yours.
7. **Never break the gates.** All EditMode/PlayMode tests stay green, including `LightingCaptureTests` (the game
   must never be too dark to play).

## Phase plan and suggested schedule (≈ 11–12 weeks)

| Phase | Name | Week | Output you can demo |
|---|---|---|---|
| 0 | Foundation (**done**) | – | greybox hotel, items, doors, 3 repairs, F1 world truth |
| 1 | NPC foundation & characters | 1 | 5 NPCs walking with routines, profiles, saboteur seed |
| 2 | Witness-gated memory + Inspector v1 | 2 | Inspector shows each NPC's own memories |
| 3 | Beliefs, Subjective-Logic trust, gossip | 3 | rumour spreads with provenance; trust triangles |
| 4 | Promise ledger (VOW M1) | 4 | promise compiled → monitor → Broken → trust drop |
| 5 | Game-theory brain (offline policy) (**done**) | 5 | NPCs repair, lie, hide, gossip, all without the LLM |
| **5B** | **Research levers + offline experiment runner (T1)** | 6 | ablation switches, scarcity, personas, batch runner, **RQ6 pilot + power analysis**, pre-registration draft |
| 6 | LLM backend (FastAPI), research-grade | 6–7 | structured outputs, conditions A–C/ablations, probes, leakage judge, injection suite, cost logs |
| 7 | LLM in the loop (T2) + themed dialogue UI | 7–8 | talk to NPCs; LLM proposes, policy selects; pacts from dialogue |
| 8 | Finale: vote, seats, Shapley (+ real BVS) | 8 | full round start → finish with "why" screen; tag `mvp` |
| 9 | Visual & audio overhaul (real CC0 characters + hotel) | 9 | animated distinct NPCs, furnished art-deco hotel, readable lighting |
| 10 | UX/UI: art-deco theme, diegetic ledger / board, onboarding, share card | 10 | menus, tutorial, polished HUD, SUS-tested |
| 11 | Evaluation: T1 at scale, T2 LLM, T3 humans | 10–11 | all results + figures from one command |
| 12 | Deployment + release artifact | 11 | public itch.io URL, hosted backend, Windows backup, Zenodo DOI |
| 13 | Paper + course report + demo | 12 | submission-ready paper, arXiv, demo script, video |

Phases 9–10 (visuals/UX) can run in parallel with 11 (T1 runs headless) once Phase 8 works.

## Where the research contribution lives
- Design: **5B** (ablations, personas, scarcity, pilot) → **6/7** (T2 conditions, probes, judge) → **8** (CEF, real BVS).
- Evidence and publication: **11** (pre-registered T1/T2/T3 results) → **12** (artifact with DOI) → **13** (paper).
- Headline claim: *engine-verified commitments make LLM social agents resistant to exploitation* (RQ6), with
  RQ1–RQ5 as supporting results.

## Universal session preamble

Each phase file already includes this, but if you start an ad-hoc session, paste it:

```
You are my senior Unity + agentic-AI engineer on LIFTPACT. Before doing anything:
1. Read PROJECT_CONTEXT.md, DEVELOPMENT_STATUS.md, and MasterPrompts/01_RESEARCH_CONTRIBUTION_VOW.md,
   02_LITERATURE_MAP_2024_2026.md, 03_GAME_THEORY_DESIGN.md, 04_ART_AND_UI_DIRECTION.md.
2. Inspect the existing code related to the task before writing anything. Do not duplicate systems.
3. Hard rules: the Unity engine owns the truth; the LLM only requests actions; no API keys in Unity;
   no hand-editing .unity/.prefab YAML (use Editor scripts); small compile-safe steps; data-driven configs.
4. Verify with a batch-mode compile (Unity 6000.3.23f1 at C:/Program Files/Unity/Hub/Editor/6000.3.23f1)
   and the phase's acceptance tests. Report exactly which files changed and what I must do in the Editor.
5. Update DEVELOPMENT_STATUS.md at the end (completed / in progress / known issues / next three tasks).
```

## Scope guard (read when tempted to add features)
MUST HAVE = the MVP success condition in PROJECT_CONTEXT.md §14, plus VOW (M1–M3), RQ6 and its evaluation, a
public deployable build, and readable / attractive visuals.
Everything else is NICE TO HAVE. A polished small game with a rigorous evaluation beats a big unfinished one.

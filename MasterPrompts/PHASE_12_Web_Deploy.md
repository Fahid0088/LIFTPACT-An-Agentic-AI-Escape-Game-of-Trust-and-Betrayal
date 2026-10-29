# PHASE 12 — Deployment: public Web build, hosted backend, release & artifact

> `Read MasterPrompts/PHASE_12_Web_Deploy.md and execute it.`

## 0. Session start
Read `PROJECT_CONTEXT.md` §3, §17–18, `DEVELOPMENT_STATUS.md`, and `04_ART_AND_UI_DIRECTION.md` §6. Check that
**Web Build Support** is installed for Unity 6000.3.x. If it isn't, stop and tell the user: Unity Hub → Installs →
6000.3.x → Add modules → Web Build Support. Reference: Unity 6.3 manual, *Web optimisation* (Brotli, data
caching, exceptions, LTO).

## 1. Goal
Anyone can play LIFTPACT in a desktop browser from a public URL, with a hosted backend that keeps the API key
secret, budget protection and an offline mode. A Windows build exists as a demo backup, and the release is archived
for the paper.

## 2. MUST HAVE
1. **`BuildTools.BuildWeb()`** (reproducible Editor script):
   - IL2CPP, managed stripping Medium (`link.xml` for JSON-reflected types)
   - **Brotli + Decompression Fallback**, data caching on, debug symbols off
   - exceptions "explicitly thrown only" (or None for the final build, after testing)
   - code optimisation "disk size with LTO" for release
   - a custom WebGL template: art-deco loading screen with title, tagline, progress bar and a "best in Chrome/Edge,
     desktop" note
   - also `BuildWindows()` as the demo backup
2. **Browser specifics:**
   - pointer lock after a click; the pause menu opens on lock loss (Esc)
   - audio starts after the first user gesture; no threads (`Awaitable` / coroutines)
   - file download via `.jslib`
   - quality preset "Web" (fewer realtime lights, lower shadow / AA)
   - the lighting gate is re-measured on the Web preset
3. **Backend hosting:**
   - Docker image from `backend/Dockerfile`, deployed to a simple PaaS with a free or student tier (Render /
     Railway / Fly.io / Hugging Face Spaces; pick one and write exact steps).
   - Secrets only in the host's env settings. CORS limited to the game origin.
   - Per-session rate limit, **daily budget cap + kill switch**. When degraded, the game switches to the offline
     brain with an in-world notice ("the strangers are quieter tonight").
4. **Anonymous sessions:** a random session id per round; no accounts, no personal data. A short privacy note in
   the menu and on the game page.
5. **Game hosting:**
   - **itch.io** (HTML5 project; zip upload; set the viewport; turn on fullscreen) as the main host.
   - **GitHub Pages** as the mirror.
   - The production `BackendConfig` points to the hosted backend.
6. **Performance pass in real browsers** (Chrome, Edge, Firefox; dev build + profiler):
   - ≥ 45 fps on a mid laptop; first load ≤ 40 MB transfer
   - no GC spikes > 10 ms in conversations (pool UI, no per-frame allocations)
   - memory stable across 3 rounds (unsubscribe events, dispose web requests, clear caches on restart)
   Record the results in `docs/perf.md`.
7. **Smoke checklist on the public URL:** load → full round → real-LLM conversation → offline fallback (block the
   backend URL in devtools) → result card download → replay the same seed → Research mode Inspector.
8. **Release + artifact (for the paper):**
   - Tag `v1.0`; GitHub release with Windows + Web builds.
   - Code, configs, scenario files, analysis scripts and anonymised logs from Phase 11, archived on **Zenodo** for
     a DOI.
   - `CITATION.cff`, root `README.md` (play link, how to run, how to reproduce results), and `LICENSE` for our code.
   - Third-party licences listed. **No raw Mixamo files in the repository.**
9. **itch.io page assets:** screenshots from Phase 9, a short GIF of the betrayal cascade, the tagline, controls,
   and the research blurb with a paper / preprint link.

## 3. NICE TO HAVE
- An experimental WebGPU build (only after WebGL is solid).
- An anonymous play counter (rounds started / finished) on the backend.

## 4. Acceptance
- [ ] The public game URL and backend URL are in `DEVELOPMENT_STATUS.md` and the README.
- [ ] Searching the build output for API-key prefixes returns nothing.
- [ ] The smoke checklist passes; the Zenodo DOI is recorded.

## 5. Finish
Files, hosting steps the user must click, URLs, perf numbers, update `DEVELOPMENT_STATUS.md`.

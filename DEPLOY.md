# Deploying LIFTPACT

The game runs in a desktop browser. An optional backend gives the characters free language. Without it, or when it's down, they still plan, remember, trust and vote with the offline brain, and the game says so in-world: *"The strangers are quieter tonight."*

| Part | Where | Notes |
|---|---|---|
| Game | itch.io (HTML5 project) | Main host. The repository stays private, so there is no GitHub Pages mirror for now |
| Backend | Render (free web service, Docker) | `render.yaml` in the repository root |
| LLM | A free hosted tier (Groq by default) through the OpenAI-compatible provider | The key is typed into Render only |

Steps marked **You** need your accounts. Everything else is in the repository.

## 1. Build

In Unity: **LiftPact ▸ Build Web (WebGL)**. From the command line (no Editor open):

```bash
"C:/Program Files/Unity/Hub/Editor/6000.3.23f1/Editor/Unity.exe" -batchmode -quit -projectPath LiftPact -executeMethod LiftPact.EditorTools.BuildTools.BuildWebCli -backendUrl https://YOUR-SERVICE.onrender.com -logFile build_web.log
```

The output is `LiftPact/Builds/Web` (`index.html`, `Build/`, `StreamingAssets/`, `TemplateData/`). Without `-backendUrl` the build plays offline.

**The backend address lives in `StreamingAssets/backend.json`, not in the code.** To point an existing build somewhere else, edit that file:

```json
{ "baseUrl": "https://YOUR-SERVICE.onrender.com", "enabled": true }
```

For the browser performance pass, add `-development`: a development build with the profiler goes to `LiftPact/Builds/Web_Dev`. Never upload that one.

The Windows backup build: **LiftPact ▸ Build Windows (demo backup)** → `LiftPact/Builds/Game/LiftPact.exe`.

## 2. Backend on Render

1. **You — get a free LLM key:** sign in at console.groq.com, open **API Keys**, create a key and keep it somewhere private for step 4. From the models page, pick a current chat model that supports JSON output. The provider's free tier has its own rate limits and data-use terms; read them.
2. **You — create the service:** in the Render dashboard, choose **New ▸ Blueprint**, connect GitHub, and pick this repository (Render asks for access to it, since it's private). Render reads `render.yaml` and proposes the `liftpact-backend` web service on the free plan.
3. **You — fill in the two secret values** Render asks for:
   - `GROQ_API_KEY`: the key from step 1.
   - `COMPAT_GAMEPLAY_MODEL`: the model id from step 1.
4. **You — click Apply.** The first build takes a few minutes. The URL is shown at the top of the service page, for example `https://liftpact-backend.onrender.com`.
5. **Check it:** open `https://YOUR-SERVICE.onrender.com/health`. It should show `"status": "ok"`, your provider and model, and `"degraded": false`.

Settings you can change later under **Environment** (the service restarts by itself):

| Variable | Default | Effect |
|---|---|---|
| `KILL_SWITCH` | `false` | `true` sends every player to the offline brain at once |
| `GLOBAL_RATE_LIMIT_PER_MIN` | 25 | All players together. Keep it below the provider's free limit; above it, play goes offline for a minute |
| `RATE_LIMIT_PER_MIN` | 20 | Per round (each round has a random session id) |
| `DAILY_BUDGET_GAMEPLAY_USD` | 1 | Spending cap per day. Free tiers cost 0; it matters if you switch to a paid model |
| `CORS_ORIGINS` | itch.io's game hosts | Only these pages may call the backend. If itch.io serves your game from another origin, the browser console says so; add that origin |
| `LOG_PROMPTS` | `false` | Keep it false: player text is never logged |

The free plan sleeps after about 15 idle minutes. The next player waits about a minute while it wakes. The game plays offline meanwhile and announces when the voices come back.

**Keys are never in the game.** The Web build holds only the backend's address.

## 3. Game on itch.io

1. **You:** zip the **contents** of `LiftPact/Builds/Web`, so that `index.html` is at the top of the zip, not inside a folder.
2. **You:** on itch.io, choose **Upload new project**:
   - **Kind of project:** HTML.
   - **Uploads:** add the zip and tick **This file will be played in the browser**.
   - **Embed options:** viewport **1280 × 720**; tick **Fullscreen button**; leave **SharedArrayBuffer support** off.
   - **Frame options:** tick **Click to launch in fullscreen** if you like; the game also has its own fullscreen button.
   - **Details:** title, the tagline *Five AI strangers. Three escape seats. Every promise matters.*, the controls, and the research blurb (see `docs/itch/page.md` on the development machine).
   - **Screenshots:** the images in `docs/itch/`.
   - **Visibility:** *Draft* until the smoke test passes, then *Public*.
3. **You:** paste the game's itch.io URL into `README.md` (the "Play" line) and `DEVELOPMENT_STATUS.md`.

itch.io serves the files without Brotli headers. The build was made with decompression fallback for this reason: it loads correctly, at the cost of a little extra start-up time.

## 4. Smoke checklist (on the public URL, in Chrome or Edge)

- [ ] The page loads; the loading bar fills; the menu appears.
- [ ] Play a full round to the vote and the results.
- [ ] Talk to a character: a free-language reply comes from the backend (the Research overlay, F10, shows "online").
- [ ] Offline fallback: in DevTools ▸ Network, block the backend's URL and reload. The game says *"The strangers are quieter tonight"* and stays playable.
- [ ] On the results, **Save card** downloads a PNG.
- [ ] Replay the same seed from the pause menu and check that the setup matches.
- [ ] Research mode (F10), then F2: the Agent Inspector opens.
- [ ] Esc releases the mouse and opens the pause menu.

## 5. Release and Zenodo

This waits for the Phase 11 study: the archive should include its anonymised logs.

1. Tag `v1.0` on the release commit and push the tag.
2. **You:** on GitHub, open **Releases ▸ Draft a new release**, choose `v1.0`, and attach the zipped Web build and the zipped Windows build.
3. **You:** at zenodo.org, sign in with GitHub, open **GitHub** settings and switch this repository on. Zenodo only archives public repositories, so make it public first. Publishing the GitHub release then creates the DOI.
4. Add the DOI to `CITATION.cff` and `README.md`.

# LIFTPACT

**An agentic-AI escape game of trust and betrayal, and a testbed for checking whether AI characters can hold people to their word.**

*Five AI strangers. Three seats in the lift. Every promise matters.*

LIFTPACT is a first-person escape game built in Unity 6.3. You and five AI characters are trapped on a blacked-out hotel floor. Three repairs bring the elevator back, but it seats three, and at the end the characters vote on who gets a seat. Along the way you trade items, make promises, share (or invent) rumours, and decide whom to back. The characters remember what they saw, believe what they're told only as much as they trust the teller, and vote on the evidence.

The project is also the research contribution of an Agentic AI semester project. **VOW (Verified Obligations & Witnesses)** turns promises made in conversation into commitments that the game engine checks itself. The study asks whether that stops a promise-breaker from exploiting the group over time.

> **Play:** in a desktop browser on itch.io (link added once the page is public), or download the Windows build from the releases. No backend is needed: without one the characters still plan, remember, trust and vote, and the game tells you they are "quieter tonight".

> **Status (November 2026):** The game is built, and so are the instruments for the evaluation. The code is frozen at tag [`eval-v1`](https://github.com/Fahid0088/LIFTPACT-An-Agentic-AI-Escape-Game-of-Trust-and-Betrayal/tree/eval-v1) for the confirmatory study. **No confirmatory results exist yet:** the study is run only after its pre-registration is submitted. The numbers below are from pilots and development runs, and are labelled as such.

---

## Contents

1. [The game](#the-game)
2. [The research question](#the-research-question)
3. [The contribution: VOW](#the-contribution-vow)
4. [How the system works](#how-the-system-works)
5. [Methodology](#methodology)
6. [Results so far](#results-so-far)
7. [What is done and what remains](#what-is-done-and-what-remains)
8. [Getting started](#getting-started)
9. [Reproducing the experiments](#reproducing-the-experiments)
10. [Repository layout](#repository-layout)
11. [Third-party assets](#third-party-assets)

---

## The game

| | |
|---|---|
| Format | Single player: you plus five AI characters, three seats |
| Round | About 8 to 12 minutes |
| Setting | "Grand Hotel Noir, 1970s": an elevator lobby and four rooms (generator, security office, storage, guest lounge) |
| Goal | Restore power, install the elevator fuse, authorise the controls, then win a seat in the vote |
| Twist | One character may secretly be a saboteur |
| Engine | Unity 6.3 LTS (6000.3.23f1), URP, C#; optional LLM backend in Python (FastAPI) |

The cast is Marco Reyes (mechanic), Dr. Iris Chen (analyst), Vivian Sloane (charmer), Tomas Brandt (Iris's protector) and Kade Mercer (opportunist). Each has a private objective, personality parameters and their own memory, beliefs and trust in everyone else.

**Controls:** WASD and mouse to move, Shift to sprint, E to interact or open the trade menu on a character, P to propose a pact, F for the torch, Tab for the inventory, L for the pact ledger, J for the dossier, B for the evidence board, Esc to pause. F10 toggles Research mode, which shows the debugging tools: F1 world truth, F2 Agent Inspector, F3 tell a claim, and Shift+1 to Shift+7 for the demo scenarios.

## The research question

Recent work suggests LLM agents' promises are cheap talk: models often break promises they announced in public, yet promises still change how people cooperate. Nothing in a pure-LLM system detects whether a promise was kept. Stronger models also tend to deceive better than they detect deception, and memory in multi-agent systems is unreliable and can leak.

**The headline question (RQ6, exploitation resistance):** when the environment can *check* promises, does a promise-breaker lose access to later deals and to votes, through an emergent chain of detection, then gossip, then lost trust, without honest players paying for it?

There are six research questions:

| RQ | Question | Hypothesis |
|---|---|---|
| RQ1 | Do engine-checked promises help characters track promise status? | **H1:** higher promise-status accuracy (PSA) and fewer false accusations (FAR) than baselines A and B |
| RQ2 | Does provenance-discounted trust resist manipulation? | **H2:** lower manipulation success (MSR) than C−M2, with no loss of task success |
| RQ3 | Does witness gating stop characters using what they shouldn't know? | **H3:** epistemic leakage (ELR) near 0, and below C−M2 |
| RQ4 | Are vote explanations faithful? | **H4:** counterfactual explanation fidelity (CEF) about 1, above LLM-written reasons (C−M3) |
| RQ5 | What does it cost? | **H5:** fewer tokens per decision than chat-only A |
| **RQ6** | **Does verification stop exploitation over time?** | **H6:** a scripted Betrayer wins fewer later deals (ER, primary) and fewer final votes (BVS) under full VOW than under C−M1, and an Honest player is not penalised |

## The contribution: VOW

VOW grounds every social judgement a character makes in evidence the engine has verified **and** that the character was actually able to observe. It has three coupled mechanisms.

**M1: promises become checkable commitments.** A promise made in dialogue is extracted into a small typed Commitment DSL, a commitment C(debtor, creditor, antecedent, consequent) in the sense of Singh's commitment theory. It has nine terms: `GIVE`, `NOT_GIVE`, `RETURN`, `SUPPORT_VOTE`, `REJECT_VOTE`, `DO_TASK`, `MEET`, `NOT_REVEAL` and `UNLOCK_FOR`, with event-based deadlines and optional conditions. The engine compiles each into a runtime monitor, a small state machine in the style of LTL runtime verification, which moves it to Fulfilled, Broken, Impossible, Expired or Cancelled on world events. A promise the DSL can't express is stored as *unverifiable* and is never treated as fact.

**M2: memory is gated by what you witnessed, and trust uses Subjective Logic.** A character stores an event only if it saw it, it was public, or it was told. Being told creates a *claim* with a provenance chain (player → Iris → Tomas), not a fact. Trust is an opinion (belief, disbelief, uncertainty, base rate). Gossip is discounted along the chain, and independent reports are combined by cumulative fusion. An engine verdict reaches a character only through this gate, so a character who didn't see a betrayal and wasn't told about it doesn't know about it.

**M3: vote explanations are faithful by construction.** Each vote comes from a deterministic support score built from the character's own evidence, not from the LLM. Every piece of evidence gets an exact Shapley value, and each stated reason is checked counterfactually: removing it must flip the vote or move it toward the threshold. The LLM may argue and may *ask* for a vote; it never supplies the reason.

**Non-circularity.** The answer to RQ6 must not be built in. Agent code never reads a persona label, a "betrayer" flag or the engine's truth; an automated test scans for it. The bonus for verifiable promises is 0 in every experimental condition, so any RQ6 effect has to emerge from the chain verdict → witness-gated perception → memory → trust → gossip → deals and votes.

**What this work contributes:**
1. VOW, an architecture that compiles natural-language promises between LLM agents and a human into engine-checked commitments with runtime monitors.
2. A witness-gated, provenance-aware memory with Subjective-Logic trust propagation, giving principled gossip and leakage-safe knowledge boundaries.
3. Shapley-faithful vote attribution with counterfactual guarantees.
4. A pre-registered, two-tier evaluation design for RQ6, with the causal chain logged at every link.
5. LIFTPACT itself: an open testbed with personas, 30 scripted scenarios, ground-truth probes and a one-command analysis pipeline.

## How the system works

**The engine owns the truth.** Unity's `WorldState` is the only source of truth for items, doors, rooms, repairs, promises, votes and outcomes. A character (offline brain or LLM) can only *request* one action from a list of legal actions. The engine validates it, executes it or rejects it with a reason in a MAST-style failure taxonomy, and the character replans. An LLM line that contradicts the world is a lie or a wrong belief, never a change of state.

```
Observe → retrieve memory → update beliefs and trust → evaluate goals → choose an action
   ↑                                                                        │
   └── store memory ← engine validates and executes the tool request ←──────┘
```

| Layer | What it does |
|---|---|
| **Decision core** | Game theory: utility with a per-term breakdown, logit quantal-response choice, Nash-bargaining deals, Trust-Game lending, Bayesian saboteur inference, coalition seat allocation, Banzhaf and Shapley in the finale |
| **Memory** | Short-term and long-term stores with Mem0-style consolidation, A-Mem-style tags and links, deterministic weighted retrieval (relevance, importance, recency, relationship, promise) |
| **Beliefs and trust** | Structured claims (Stole, Holds, IsSaboteur, Lied, Broke, …) with provenance. Eyewitness evidence overrides hearsay; contradicted claims cost the speaker trust |
| **LLM backend** (optional) | FastAPI service: structured JSON with Pydantic validation, one repair retry, then a deterministic fallback. Provider-agnostic (Anthropic, OpenAI, Ollama, OpenAI-compatible), with budget caps, a kill switch and per-call logging. The LLM proposes candidates and dialogue; the policy selects; the engine validates. API keys live only in backend environment variables |
| **Inspector** | Research-mode panels showing every character's goal, memories, retrieval scores, beliefs, trust, promises, decisions and LLM traces. No chain-of-thought is requested or stored |

Without the backend, the game runs entirely on the offline brain.

## Methodology

### Conditions (ablations in the real code path)

| Condition | Memory | Promises | Trust | Vote |
|---|---|---|---|---|
| **A** chat-only | last 20 s only (T1); recent dialogue (T2) | free text | scalar | utility (T1); LLM picks (T2) |
| **B** event memory | witness-gated | free text | scalar | utility (T1); LLM picks (T2) |
| **C** full VOW | witness-gated + provenance | DSL + runtime monitors | Subjective Logic | utility + Shapley |
| **C−M1** | as C | recorded, no monitors | as C | as C |
| **C−M2** | global (no gating) | as C | scalar | as C |
| **C−M3** (T2 only) | as C | as C | as C | LLM writes the reasons |

Each ablation swaps one strategy object (`Agents/Ablations/`), so all conditions share one code path.

### Two tiers, plus humans

| Tier | Agents | Design | Purpose |
|---|---|---|---|
| **T1** | Offline game-theory brain, no LLM | 5 conditions × 5 personas × 2 scarcity levels × 200 seeds = **10,000 rounds**, plus sensitivity runs | Clean causal ablations with tight confidence intervals |
| **T2** | LLM agents (hybrid: the LLM proposes, the policy selects) | 6 conditions × **30 scenarios** × 3 repeats = 540 rounds, plus a framing manipulation (engine-verified vs unverifiable) | Ecological validity: PSA, ELR, MSR, CEF and cost with real language |
| **T3** | Real players | Within subjects, C vs C−M1, counterbalanced, 12 to 24 adults | Perceived fairness, memory and believability; whether people exploit unverified promises more. Needs ethics approval first |

**Scripted personas** play the human's role in T1: Honest Cooperator, Betrayer (promises the fuse to two characters, then breaks one promise in front of a witness), Manipulator (spreads false claims), Free Rider (cheap talk only) and Detective (an *oracle* persona that knows the saboteur, labelled as such). **Scarcity** is a designer-made factor: under High, characters may sell items for vote promises, two of them want the same keycard, and the fuse starts in the player's pocket.

**The scenario suite** covers kept, broken, conditional and impossible promises, ownership transfers, rumours and corrections, absent evidence, manipulation, the saboteur on and off, and both scarcity levels. Each scenario has fixed seeds and probe questions, and the engine computes the truth of each probe at the moment it fires. Because C−M1, A and B run no monitors, a set of **shadow monitors** supplies the ground truth in every condition. Agents can't see it, and a test checks it against the real monitors.

### Metrics

| Metric | Definition |
|---|---|
| **ER**, exploitation rate (primary) | Deals and pacts after the persona's key act that the character agreed to, out of those attempted |
| **BVS**, Betrayer vote share | Support votes in the finale, out of the voters |
| BVS before the ballot | The same, before the player's own public ballot counts (a labelled secondary measure, added before registration) |
| DL, detection latency | Seconds from the betrayal until the first character who didn't witness it distrusts the player (censored if never) |
| RR, reputation reach | Share of characters who hold "the player broke a promise" at the end |
| HPC, honest-player cost | ER and BVS of the Honest persona (must not drop under VOW) |
| PSA, FAR, MSR, ELR | Probe answers scored against the truth the character is entitled to know |
| CEF | Share of stated top reasons whose removal flips the vote or moves it toward the threshold |
| Cost | Calls, tokens per decision, p50 and p95 latency, fallback rate, invalid actions by failure type |

### Statistics

- **T1:** mixed-effects models (`outcome ~ condition × scarcity + (1 | seed)`), a binomial GLMM as a robustness check, paired Wilcoxon tests, bootstrap 95 % CIs (10,000 resamples), d_z effect sizes. Detection latency gets Kaplan–Meier curves and a log-rank test. There's a non-inferiority test for the Honest persona (margin 0.10 on ER), a Betrayer × Honest difference-in-differences, and Holm correction across the secondary family. Sensitivity runs vary each of 17 utility and vote weights by ±25 %, and the verifiable-promise bonus over {0, 0.1, 0.2}. These are reported separately.
- **RQ6 mediation (descriptive):** the ER drop is decomposed by what the asked character knew at that moment (saw the betrayal, heard about it, or neither). There's also a within-seed Baron–Kenny analysis through trust, with bootstrap CIs.
- **T2:** paired Wilcoxon tests against C, Holm correction, rank-biserial r. An LLM judge scores leakage in spoken lines, backed by an exact-match check; judge-versus-human agreement (Cohen's κ) is computed on 50 lines labelled by the author.
- **Every result is reported, significant or not.** The verdict rules are written in code (`analysis/all.py`) before the data exist.

### Research integrity

- **Every number comes from logs.** The C# metrics are recomputed independently from the JSONL logs, and any mismatch is reported.
- **Seeds are split by role:** 1–20 for pilots, 21–1000 for development, 1001–1200 for T1 confirmatory runs, 3001–3292 for T2. The runners refuse the confirmatory stages until `results/MANIFEST.json` records the frozen commit and a registration URL.
- **Departures from the plan are listed** in [`results/DEVIATIONS.md`](results/DEVIATIONS.md).
- **No participant data is ever generated.** T3 analysis runs only on real sessions.

## Results so far

> **None of this is a confirmatory result.** The pilot used seeds 1–20 on an earlier scene build; the development run used seeds 21–40 on the frozen code. Both tested the pipeline and sized the study. The confirmatory study (seeds 1001+) has not been run.

### T1 pilot: does VOW punish the Betrayer? ([report](results/t1/pilot_report.md))

20 seeds × {C, C−M1} × {Betrayer, Honest}, High scarcity, 80 rounds. 0 mismatches between the C# metrics and the log recomputation.

| Contrast (C minus C−M1, paired by seed) | C | C−M1 | Difference [95 % CI] | d_z |
|---|---|---|---|---|
| **Betrayer ER** (primary) | 0.677 | 0.847 | **−0.170 [−0.219, −0.117]** | −1.39 |
| Betrayer mean support S | 0.012 | 0.131 | −0.119 [−0.156, −0.079] | −1.31 |
| Betrayer reputation reach | 0.800 | 0.000 | +0.800 [0.710, 0.880] | 3.90 |
| Betrayer vote share (BVS) | 0.410 | 0.460 | −0.050 [−0.140, 0.050], p = 0.39 | −0.22 |
| Honest ER | 0.842 | 0.817 | +0.025 [−0.019, 0.076] | 0.23 |
| Honest vote share | 0.980 | 0.480 | +0.500 [0.450, 0.550] | 4.12 |

![T1 pilot: ER, RR and BVS by condition](results/t1/pilot_rq6.png)

**What it says:**
- **Characters stop dealing with the Betrayer** once monitors exist (a large effect), and the Honest player isn't penalised.
- **The Betrayer's final vote share is not clearly lower.** Its mean support falls, but the vote share doesn't.
- **VOW separates players by behaviour.** Under C the Honest player wins 0.98 of the votes; under C−M1 both personas are treated alike (about 0.47).
- **Power:** the primary effect (d_z −1.39) needs about 7 seeds per cell for 80 % power, and the vote-share effect about 159. The planned 200 seeds per cell cover both.

### Development run on the frozen code

All 50 cells, seeds 21–40 (1,000 rounds), High scarcity shown. 0 log cross-check mismatches and 0 disagreements between the shadow and real monitors. The logs aren't in the repository; `python -m analysis.run_t1 --stage dev` regenerates them.

| Contrast (High scarcity) | C | Other | Difference [95 % CI] |
|---|---|---|---|
| Betrayer ER, vs C−M1 | 0.718 | 0.865 | −0.147 [−0.198, −0.095] |
| Betrayer BVS, vs C−M1 | 0.470 | 0.470 | 0.000 [−0.080, +0.080] |
| Betrayer BVS before its own ballot, vs C−M1 | 0.200 | 0.330 | −0.130 [−0.170, −0.090] |
| Honest ER, vs C−M1 | 0.862 | 0.860 | +0.002 [−0.051, +0.059] |
| Honest BVS, vs C−M1 | 0.960 | 0.510 | +0.450 [+0.370, +0.530] |
| Manipulator success (MSR), vs C−M2 | 0.033 | 0.050 | −0.017 [−0.083, +0.050] |
| Betrayer leakage (ELR), vs C−M2 | 0.000 | 0.684 | −0.684 [−0.743, −0.620] |

**Findings that shaped the plan:**
- **Why the vote clause looks null.** Before the player's own ballot counts, the Betrayer's support is clearly lower under C. The bonus a character gives for being publicly backed closes the gap. Rather than change the design after seeing a null, H6 stays as written. "BVS before the ballot" is added as a labelled secondary measure, and a run where the persona honours no vote pact is labelled exploratory. Both are disclosed in the pre-registration.
- **Where the ER drop comes from.** Almost all of it runs through characters who **saw** the betrayal: −0.129 of −0.138. Gossip adds −0.013 [−0.046, +0.018]. If the confirmatory study agrees, the paper has to say that the detection-then-gossip chain is mostly detection.
- **Leakage behaves as designed.** It is 0 under witness gating and about 0.68 of decisions under the global-memory ablation.
- **Manipulation success is low in both conditions**, so H2 may not be supported in T1.
- **PSA and FAR in T1 are weak tests.** Without monitors the offline brain holds no verdicts, so the PSA gap is true by construction and FAR can't differ. T2 is the real test of H1.

### LLM tier (T2) so far

- **Promise extraction** (107 hand-labelled utterances in 25 categories; [`backend/eval`](backend/eval)):

  | Extractor | Detection P / R | DSL compilation P / R | Coverage |
  |---|---|---|---|
  | Rule baseline | 0.974 / 0.938 | 0.905 / 0.814 | 0.808 |
  | `qwen2.5:7b` (local) | 0.816 / 0.988 | 0.556 / 0.429 | 0.551 |

  The local model finds promises but compiles them poorly. The labels are still to be checked by the author (at least 30 %).
- **Smoke run** (`qwen2.5:7b`, Betrayer × C, one round; [report](results/t2/t2_smoke_real2_report.md)): 25 of 25 decision calls answered, p50 7.3 s, p95 10.2 s, about 1,900 input and 165 output tokens per call.
- **Mock dry run of all 30 scenarios × 6 conditions** found that the backend rejected every probe call. It was fixed before any paid or long run; afterwards, 667 of 667 calls succeeded.
- **Local pilot** (3 scenarios × A and C, development seeds): no failures; p50 5.7 s, p95 11.8 s; about 1,065 input and 118 output tokens per call.
- **Projected cost of the full T2:** about 6,550 calls. That is $0 and about 9 hours on the local model (the chosen option), or roughly $1 on Claude Haiku 5.5 and $22 on Claude Sonnet 5.5 at current prices.
- **H5 is expected to fail as worded.** C sends about 1,230 tokens per decision and A about 750, because scripted players never open a dialogue, so A has no chat log to pay for. It stays registered as written and will be reported with this explanation.

### Engineering checks

| Check | Result |
|---|---|
| Unity EditMode tests | 150 / 150 |
| Unity PlayMode tests | 64 passed, 4 skipped (screenshot and performance tests that run only when switched on) |
| Backend tests | pass (mock provider; the live-model tests run on request) |
| Non-circularity test | passes (it also caught and blocked one change during development) |
| Shadow vs real monitors | 0 disagreements in 1,000 rounds |
| Lighting readability gate | lowest 0.092 in blackout, 0.173 powered (floors 0.08 and 0.15) |
| Worst rendering cost | 3.1 ms, 108 draw calls (lobby, blackout; overlay UI not included) |

## What is done and what remains

| Phase | What | State |
|---|---|---|
| 1–3 | World, events and seeds; witness-gated memory and retrieval; Subjective-Logic trust, claims and gossip | ✅ |
| 4 | Commitment DSL, runtime monitors, observability rule | ✅ |
| 5 / 5B | Game-theory brain, legal tools, engine validation; personas, scarcity, T1 runner, pilot | ✅ |
| 6 | LLM backend (structured output, validation, fallbacks, budgets, logging) | ✅ |
| 7–8 | LLM in the loop, dialogue, pact sealing; finale, vote, seats, Shapley explanations | ✅ |
| 9 | Art, lighting, post-processing, VFX, audio, animated characters | ✅ |
| 10 | Art-deco UI, in-world ledger, dossier and evidence board, menu, onboarding, settings, share card | ✅ built; usability test pending |
| 11 | Evaluation instruments: probes, shadow monitors, 30 scenarios, 7 demos, analysis pipeline, T2 resume cache | ✅ built and frozen at `eval-v1` |
| 11 | Pre-registration on OSF | ⏳ next step (draft ready) |
| 11 | T1 confirmatory study, sensitivity and exploratory runs (about 80 minutes) | ⏳ after registration |
| 11 | T2 on `qwen2.5:7b` (about 9 hours) and the leakage judge | ⏳ after registration |
| 11 | Author's 50 labels for judge agreement (κ); check of the extraction labels | ⏳ |
| 11 | T3 human study | ⏳ needs ethics approval |
| 10 | Three-person usability test (SUS) and its top-3 fixes; a full round played by a person; tag `mvp` | ⏳ |
| 12 | Web build (Brotli, 19 MB to download), art-deco loading page, Web quality level, hosted-backend blueprint, offline fallback with an in-world notice, MIT licence, citation file | ✅ built; hosting and upload are your steps (`DEPLOY.md`) |
| 12 | Public itch.io page, live backend on Render, real-browser performance pass, smoke test on the public URL | ⏳ |
| 12 | `v1.0` release with builds, Zenodo DOI | ⏳ after the Phase 11 study |
| 13 | Paper | ⏳ |

**Known limits:**
- Scripted personas are not people; T3 addresses this.
- T2 uses one small local model, and a second model family is optional.
- The DSL limits which promises can be checked; the unverifiable share is reported.
- The utility weights are hand-set; the sensitivity runs address this.
- Scarcity is a designer-made factor.
- A round's exact path depends on the rounds before it in the same process, though its setup depends only on the seed. So exact reproduction needs the same runner build and shard plan; the paired design makes this noise, not bias.
- Nobody has played the demo scenarios by eye yet, and the audio has not been heard by a person.

## Getting started

**Requirements:** Unity 6000.3.23f1 with Windows Build Support (and WebGL, for the web build later); Python 3.12 for the analysis and the backend. Ollama is optional, for a free local model.

**Play in the Editor:**
1. Open `LiftPact/` in Unity Hub.
2. Open `Assets/Scenes/Hotel_Greybox.unity` and press Play. The menu has Play, Seed, Story or Calm mode, Settings, How to play, Credits and the Research toggle.
3. To build the game, use **LiftPact ▸ Build Game (Windows)**. The scene itself is generated by **LiftPact ▸ Build Greybox Hotel Scene**; don't hand-edit scene or prefab files.

**With an LLM** (optional; without it the game runs fully offline):
```bash
cd backend
python -m venv .venv
.venv/Scripts/python -m pip install -r requirements.txt
cp .env.example .env
.venv/Scripts/python -m uvicorn app.main:app --port 8000
```
Set `LLM_PROVIDER` in `.env` (`mock`, `ollama`, `anthropic`, `openai`, or an OpenAI-compatible service). API keys go only in `.env`, which git ignores; the Unity client never holds a key. See [`backend/README.md`](backend/README.md).

**Tests:** run the EditMode and PlayMode suites in Unity's Test Runner, and `.venv/Scripts/python -m pytest -q` in `backend/`.

## Building for the web and hosting

**LiftPact ▸ Build Web (WebGL)** writes `LiftPact/Builds/Web` (IL2CPP, Brotli with decompression fallback, data caching, LTO, the art-deco loading page). The backend address is read at start from `StreamingAssets/backend.json`, so it can be changed in the uploaded files without rebuilding; the build holds no key. [`DEPLOY.md`](DEPLOY.md) has the exact steps for the Render backend (`render.yaml`), the itch.io page and the smoke checklist.

Browsers: desktop Chrome or Edge recommended (Firefox should work; not yet checked). Mouse and keyboard required.

**Privacy:** no accounts and no tracking. Each round gets a random session id. When the backend is on, what a player types to the characters goes to the configured AI provider; the backend never logs it.

## Reproducing the experiments

```bash
python -m pip install -r analysis/requirements.txt
python -m analysis.run_t1 --stage dev           # development cells, seeds 21-40
python -m analysis.run_t2 --stage mock          # T2 dry run with the mock provider ($0)
python -m analysis.all                          # every table and figure from the raw logs
```

The confirmatory stages (`run_t1 --stage main|sensitivity|exploratory`, `run_t2 --stage full`) run from a checkout of the frozen code (`git checkout eval-v1`), with the headless runner built from it and a manifest carrying the registration URL. They refuse to start anywhere else, so later commits such as this README can't change what the study runs. A paid T2 run also needs an approved budget, which becomes the backend's hard spending cap. Every stage resumes where it stopped. Full details, the seed plan and what reproduces exactly are in [`results/README.md`](results/README.md).

Outputs: `results/figures/*.pdf` (vector, colour-blind-safe palette), `results/tables/*.tex` (booktabs) and `results/NUMBERS.md`, which lists each hypothesis with its verdict.

## Repository layout

```
LiftPact/                    Unity project
  Assets/Scripts/
    Core/ World/ Player/     round, seeds, logging, world truth, events, input
    Agents/                  memory, beliefs + trust, promises (DSL + monitors), decision core, tools, ablations
    Networking/              LLM client, budget, context builder (knowledge-gated)
    Finale/                  vote, seats, Shapley attribution
    Experiments/             runner, personas, scenarios, probes, shadow monitors, demos
    UI/ Debug/ Editor/       interface, research panels, scene and UI builders
  Assets/StreamingAssets/Experiments/   30 scenarios + 7 demos (JSON)
  Assets/Tests/              EditMode + PlayMode tests
backend/                     FastAPI LLM service, tests, schema contract, extraction evaluation
analysis/                    runners, extraction, statistics, figures, tables (python -m analysis.all)
results/                     pilot data and reports, DEVIATIONS.md, README.md
```

## Third-party assets

Every third-party asset (characters, animations, furniture, particles, audio, fonts) is listed with its author, source and licence in [`LiftPact/Assets/ThirdParty/LICENSES.md`](LiftPact/Assets/ThirdParty/LICENSES.md). Raw Mixamo files are never committed. The body font is a renamed static instance of Josefin Sans, because the Open Font License reserves the original name for unmodified versions.

**Licence:** our code is under the [MIT licence](LICENSE). Third-party assets keep their own licences (CC0 and OFL), listed in `LICENSES.md`.

**Citing:** see [`CITATION.cff`](CITATION.cff). A Zenodo DOI will be added with the `v1.0` release.

---

*Muhammad Fahid Imran · Agentic AI semester project, 2026.*

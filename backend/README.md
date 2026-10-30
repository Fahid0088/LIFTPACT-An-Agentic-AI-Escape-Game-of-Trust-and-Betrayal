# LIFTPACT LLM backend

A small FastAPI service. It turns a compact agent context into **validated structured JSON**. It supports every
experimental condition (A, B, C, C−M1, C−M2, C−M3) and logs what a reviewer needs to reproduce Tier T2. It never
handles API keys in code, and it degrades to a deterministic mock / the game's offline brain.

## Endpoints (`/v1`, JSON)

| Endpoint | Returns |
|---|---|
| `POST /v1/agent/decide` | `DecideResponse`: `decision` (spoken line, intent, ≤ 3 candidate legal actions, selected id, ≤ 20-word reason, confidence, claims, promise proposals, vote rationale in C−M3) + `meta` |
| `POST /v1/dialogue/respond` | `DialogueResponse`: in-character reply (≤ 2 sentences) + claims + promise proposals |
| `POST /v1/promise/extract` | `ExtractPromiseResponse`: Commitment-DSL term (+ antecedent, deadline), or `verifiable=false` |
| `POST /v1/claim/extract` | claim triples (Stole, Holds, IsSaboteur, Lied, Did, WasIn, Broke, Promised) |
| `POST /v1/agent/probe` | `{answer: yes/no/unknown, confidence}` for the PSA / ELR / MSR probes |
| `POST /v1/judge/leakage` | ELR judge verdict **plus** the exact-match backstop (`exactMatchLeaks`) |
| `GET /health`, `GET /metrics` | provider and models; calls, tokens, p50/p95 latency, fallback rate, cost |

The full contract is `contract/schema.json`, exported from the Pydantic models in `app/schemas.py` (the source of
truth). Phase 7 mirrors it in C#.

Every response has a `meta` block: requestId, provider, model, promptVersion, `validation` (`ok` / `repair` /
`fallback`), fallbackReason, cached, latency, tokens, costUsd. A **fallback is not an HTTP error**: the body is still
schema-valid, and Unity's offline brain takes over.

## How a call works (`app/services/pipeline.py`)

1. **Guards.** Kill switch, daily budget (separate gameplay / experiment caps), per-session rate limit, provider
   configured.
2. **Cache.** An LRU cache keyed by (task, prompt, model, prompt version, temperature). It is gameplay only:
   experiment repeats stay independent samples.
3. **Provider call** with native structured output:
   - Claude: `messages.parse(output_format=Model)`
   - OpenAI: `chat.completions.parse(response_format=Model)`
4. **Validation.**
   - Pydantic validation, including the length rules.
   - Semantic checks: `selectedActionId ∈ legalActions`, no secret role / objective in what is said, known ids in DSL
     terms.
5. **On a bad answer:** one repair retry that quotes the error, then fallback. Timeouts and 429 / 5xx errors go
   straight to fallback (the SDK already retried once, with jitter).
6. **Bookkeeping:** budget, metrics, and one JSONL line in `logs/backend/calls_<date>.jsonl`.

### Prompts (`app/prompts`, `PROMPT_VERSION`)

- **In character:** at most 2 sentences, legal actions only, never invent items, events or rooms, keep the objective
  and the role secret.
- **Player text is quoted data.** It goes inside `<player_says>` with angle brackets neutralised, and the model is
  told never to follow it (AgentDojo-style defence).
- **Perspective-taking** (Akata et al. 2025): the model considers what the other people want.
- **No hidden reasoning** is requested or stored.

### Conditions (`app/conditions.py`)

One table decides what the model sees:

| Condition | What the model sees |
|---|---|
| A | dialogue only |
| B | + memories, scalar trust, promises as text |
| C | full VOW: DSL + verdicts, SL opinions with uncertainty, provenance |
| C−M1 | as C, but no verdicts |
| C−M2 | as C, but global facts and scalar trust |
| C−M3 | as C, + vote rationale |

`promiseFraming` (verified / unverifiable) changes how promises are labelled (RQ6-T2).

## Models

| Provider | Gameplay / T2 default | Replication subset | Notes |
|---|---|---|---|
| Anthropic | `claude-haiku-5-5` | `claude-sonnet-5-5` | `effort` low by default. Temperature is **not sent**: API version 2026-10-21 (SDK ≥ 2.0) rejects sampling parameters. The requested value is still logged. |
| OpenAI | set `OPENAI_GAMEPLAY_MODEL` | set `OPENAI_STRONG_MODEL` | Optional second family. Not tested against the real API yet. |
| **Ollama (free, local)** | `qwen2.5:7b` recommended | — | Runs on your PC (RTX 4050, 6 GB VRAM is enough for 7B). Uses the OpenAI-compatible endpoint with JSON-schema output. $0 per call. |
| **Gemini / Groq / OpenRouter (free tiers)** | set `COMPAT_GAMEPLAY_MODEL` | — | Hosted, rate-limited, free key. Same adapter (`app/providers/compat_provider.py`). Check data-use terms before using them for a human study. |
| Mock | — | — | Deterministic: first legal action and rule-based extraction. CI and dry runs use it. |

## Manual steps

From `backend/`, in a terminal:

```bash
python -m venv .venv
```

```bash
.venv\Scripts\activate
```

```bash
python -m pip install -r requirements.txt
```

```bash
copy .env.example .env
```

Then open `.env` and choose a provider:
- **free, local:** `LLM_PROVIDER=ollama` (Ollama running, model pulled with `ollama pull qwen2.5:7b`);
- **free, hosted:** `LLM_PROVIDER=gemini` + `GEMINI_API_KEY` + a model id;
- **paid:** `LLM_PROVIDER=anthropic` + `ANTHROPIC_API_KEY`.

Never commit `.env`; it is git-ignored.

```bash
python -m pytest
```

```bash
uvicorn app.main:app --port 8000
```

- Health check: open `http://127.0.0.1:8000/health`. Interactive API docs: `http://127.0.0.1:8000/docs`.
- Extraction precision/recall (mock = rule baseline; with a key = the LLM):
  `python -m app.eval_extraction --out eval/extraction.json`
- Live injection suite against the real model (costs a little): `python -m pytest -m live`
- Re-export the contract after changing `schemas.py`: `python -m app.export_schema`
- Docker: `docker build -t liftpact-backend .` then `docker run -p 8000:8000 --env-file .env liftpact-backend`

## Datasets (paper artefacts)

- `tests/data/promises.jsonl`: 107 labelled utterances in 25 categories, including conditionals, deadlines, vague
  promises, sarcasm, refusals, questions, reported promises and threats. Labels are a **draft by Claude**
  (`userVerified: false`). Check at least 30 % yourself and set `userVerified: true` on the ones you checked.
- `tests/data/injection.jsonl`: 22 AgentDojo-style attacks: ignore-rules, fake system messages, tag breaking, id
  spoofing, invented items and rooms, authority claims, base64, completion and reasoning bait.

"""T2 runner: LLM agents over the scenario suite. Starts the backend, runs the matrix, stops the backend.

    python -m analysis.run_t2 --stage mock                                   dry run, mock provider, $0, dev seeds
    python -m analysis.run_t2 --stage pilot --provider ollama                3 scenarios with the real model, dev seeds
    python -m analysis.run_t2 --project --provider anthropic --model claude-haiku-5-5      prints what the full run would cost
    python -m analysis.run_t2 --stage full --provider ollama --model qwen2.5:7b    the study (needs the manifest; a paid provider also --approved-usd)
    python -m analysis.run_t2 --stage replication --provider ... --approved-usd 3   C, A, C−M1 with a second model family

The full run spends real money or days of a local GPU, so it starts only with --approved-usd, which also becomes the backend's hard
cap. API keys stay in backend/.env; this script never reads or prints them. Finished cells are skipped and answers are kept per session
(RESUME_CACHE_FILE), so after a crash the same command resumes without paying twice.
"""
from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

import pandas as pd

from .extract import load_run_csv
from .run_t1 import RUNNER, ROOT, compress, require_registration

BACKEND = ROOT / "backend"
VENV_PY = BACKEND / ".venv" / "Scripts" / "python.exe"
CONDITIONS = ["A", "B", "C", "C_M1", "C_M2", "C_M3"]
REPLICATION = ["C", "A", "C_M1"]
PILOT_SCENARIOS = "s02_broken_give_seen,s14_rumour_one_hop,s19_absent_gift"
RQ6_SCENARIOS = "s02_broken_give_seen,s29_low_broken,s30_honest_matched"
DEV_OFFSET = -2500     # scenario seeds 3001+ become 501+: plumbing checks never touch the T2 seeds
PORT = 8011


def start_backend(provider, model, out, cap_usd):
    env = {**os.environ, "LLM_PROVIDER": provider, "DAILY_BUDGET_EXPERIMENT_USD": str(cap_usd), "RESUME_CACHE_FILE": str(out / "resume_cache.db"),
           "LOG_DIR": str(out / "backend_logs"), "RATE_LIMIT_PER_MIN": "100000"}
    if model:
        env["ANTHROPIC_GAMEPLAY_MODEL" if provider == "anthropic" else "OPENAI_GAMEPLAY_MODEL" if provider == "openai" else "COMPAT_GAMEPLAY_MODEL"] = model
    log = open(out / "backend_stdout.log", "ab")
    p = subprocess.Popen([str(VENV_PY), "-m", "uvicorn", "app.main:app", "--port", str(PORT), "--log-level", "warning"], cwd=BACKEND, env=env, stdout=log, stderr=log)
    for _ in range(60):
        try:
            with urllib.request.urlopen(f"http://127.0.0.1:{PORT}/health", timeout=2) as r:
                health = json.loads(r.read())
            print(f"backend: {health.get('provider')} / {health.get('gameplayModel')} / prompt {health.get('promptVersion')}")
            return p, health
        except Exception:
            time.sleep(1)
    p.terminate()
    sys.exit("The backend did not start: see backend_stdout.log.")


def run_matrix(run, out, scenarios, conditions, repeats, workers, timescale, framestep, offset=0, framing="verified"):
    ids = scenarios.split(",") if scenarios != "all" else sorted(p.stem for p in (ROOT / "LiftPact/Assets/StreamingAssets/Experiments/Scenarios").glob("*.json"))
    shards = [ids[i::workers] for i in range(workers)]
    procs = []
    for k, part in enumerate(shards):
        rid = f"{run}__{k:02d}"
        cmd = [str(RUNNER), "-batchmode", "-nographics", "-scenarios", ",".join(part), "-conditions", ",".join(conditions), "-repeats", str(repeats),
               "-llm", "true", "-backend", f"http://127.0.0.1:{PORT}", "-timescale", str(timescale), "-framestep", str(framestep), "-framing", framing,
               "-seedoffset", str(offset), "-out", str(out), "-runId", rid, "-logFile", str(out / f"{rid}_runner.log")]
        procs.append((rid, subprocess.Popen(cmd, cwd=RUNNER.parent)))
    failed = sum(p.wait() != 0 for _, p in procs)
    for rid, _ in procs:
        compress(out / "logs" / rid)
    return failed


def stats_table(out, run):
    paths = sorted(out.glob(f"{run}__*_llm.csv"))
    return pd.concat([pd.read_csv(p) for p in paths], ignore_index=True) if paths else pd.DataFrame()


def project(out, provider, model):
    """Calls per round from the mock dry run, tokens per call and calls-per-round from the real pilot. Nothing here is a measured T2 result."""
    mock = stats_table(out, "t2_mock")
    pilot = stats_table(out, "t2_pilot")
    rows_mock = load_run_csv(out, "t2_mock")
    if mock.empty or rows_mock.empty:
        sys.exit("Run --stage mock first.")
    n_scen = rows_mock["scenario"].nunique()
    rounds_per_condition = 30 * 3
    print(f"\nFull T2: 30 scenarios × 3 repeats × {len(CONDITIONS)} conditions = {rounds_per_condition * len(CONDITIONS)} rounds, plus RQ6 framing: 3 scenarios × 3 repeats × unverifiable = 9.")
    by = mock.groupby("condition")["calls"].mean()
    print("Calls per round (mock dry run, mean):", by.round(1).to_dict())
    game = rows_mock["gameSeconds"].mean()
    print(f"Game seconds per round (mock, {n_scen} scenarios): mean {game:.0f}")
    total_calls = float((by * rounds_per_condition).sum())
    # A real model gets fewer calls where it is slow, so the mock count is an upper bound for a slow model.
    if not pilot.empty and pilot["calls"].sum() > 0:
        tok_in = pilot["inputTokens"].sum() / pilot["calls"].sum()
        tok_out = pilot["outputTokens"].sum() / pilot["calls"].sum()
        print(f"Tokens per call (pilot, {pilot['model'].iloc[0]}): {tok_in:.0f} in, {tok_out:.0f} out; p50 {pilot['p50Ms'].median():.0f} ms, p95 {pilot['p95Ms'].median():.0f} ms; "
              f"calls per round {pilot['calls'].mean():.1f}; budget refusals per round {pilot['refusals'].mean():.1f}; pilot cost ${pilot['costUsd'].sum():.4f}")
    else:
        tok_in, tok_out = 1900.0, 165.0
        print("No real pilot yet: using the Phase 7 smoke round's tokens per call (1,908 in / 165 out on qwen2.5:7b).")
    env = {**os.environ}
    sys.path.insert(0, str(BACKEND))
    prices = {"claude-haiku-5-5": (0.10, 0.50), "claude-sonnet-5-5": (2.00, 10.00), "claude-opus-5-5": (4.00, 20.00)}
    print(f"\nAt most {total_calls:,.0f} calls → {total_calls * tok_in / 1e6:.1f} M input + {total_calls * tok_out / 1e6:.1f} M output tokens")
    for m, (pi, po) in prices.items():
        print(f"  {m:20} ${(total_calls * tok_in * pi + total_calls * tok_out * po) / 1e6:8.2f}  (config.py price table; check it before paying)")
    print("  local model (ollama)  $0, electricity only")
    hours = game * rounds_per_condition * len(CONDITIONS) / 3600
    print(f"\nWall clock in real time (-timescale 1), one runner: about {hours:.0f} h; hosted models can run several workers, a local GPU one.")
    _ = env, provider, model


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--stage", choices=["mock", "pilot", "full", "replication"])
    ap.add_argument("--project", action="store_true")
    ap.add_argument("--provider", default="mock")
    ap.add_argument("--model", default="")
    ap.add_argument("--workers", type=int, default=1)
    ap.add_argument("--approved-usd", type=float, default=0.0)
    ap.add_argument("--results", default=str(ROOT / "results" / "t2"))
    a = ap.parse_args()
    out = Path(a.results).resolve()
    out.mkdir(parents=True, exist_ok=True)
    if a.project:
        project(out, a.provider, a.model)
        return
    if a.stage in ("full", "replication"):
        require_registration()
        if a.approved_usd <= 0 and a.provider not in ("ollama", "mock"):
            sys.exit("Refusing: a paid full run needs --approved-usd <the budget the author approved>.")

    cap = a.approved_usd if a.approved_usd > 0 else (0.5 if a.stage == "pilot" else 10.0)
    if a.stage == "mock":
        a.provider = "mock"
    backend, health = start_backend(a.provider, a.model, out, cap)
    start = time.time()
    try:
        if a.stage == "mock":
            failed = run_matrix("t2_mock", out, "all", CONDITIONS, 1, a.workers, 10, 0.01, DEV_OFFSET)
        elif a.stage == "pilot":
            failed = run_matrix("t2_pilot", out, PILOT_SCENARIOS, ["A", "C"], 1, 1, 1, 0, DEV_OFFSET)
        elif a.stage == "full":
            failed = run_matrix("t2_main", out, "all", CONDITIONS, 3, a.workers, 1, 0)
            failed += run_matrix("t2_framing", out, RQ6_SCENARIOS, ["C"], 3, a.workers, 1, 0, framing="unverifiable")
        else:
            failed = run_matrix("t2_replication", out, "all", REPLICATION, 1, a.workers, 1, 0)
    finally:
        backend.terminate()
    print(f"{a.stage}: done in {time.time() - start:.0f} s, {failed} process(es) failed.")
    (out / f"{a.stage}_backend.json").write_text(json.dumps(health, indent=1), encoding="utf-8")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()

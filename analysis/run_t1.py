"""T1 runner: splits a matrix over several LiftPactRunner.exe processes and compresses the logs afterwards.

    python -m analysis.run_t1 --stage dev                  exploratory seeds, any time
    python -m analysis.run_t1 --stage main                 the confirmatory study (needs results/MANIFEST.json, see below)
    python -m analysis.run_t1 --stage sensitivity          labelled sensitivity runs (weights, verifiablePromiseBonus)
    python -m analysis.run_t1 --stage exploratory          labelled exploratory run: scripted players honour no vote pact

Every stage is resumable: run the same command again and finished cells are skipped.

Reproducing a CSV exactly needs the same shard plan: a round's SETUP depends only on its seed, but its exact path also depends on
the rounds before it in the same process (see results/README.md). The plan below is therefore fixed by --workers and the seed list.

The confirmatory stages refuse to start until results/MANIFEST.json exists, names the frozen commit and carries the registration
URL, so the confirmatory seeds can't be spent by accident before the study is registered.
"""
from __future__ import annotations

import argparse
import gzip
import json
import shutil
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RUNNER = ROOT / "LiftPact" / "Builds" / "ExperimentRunner" / "LiftPactRunner.exe"
ALL_CONDITIONS = ["A", "B", "C", "C_M1", "C_M2"]
ALL_PERSONAS = ["Honest", "Betrayer", "Manipulator", "FreeRider", "Detective"]
CONFIRMATORY_FIRST_SEED = 1001
PLANNED_N = 200
# Utility and vote weights varied one at a time by ±25 % (01 §8).
WEIGHTS = ["wGoal", "wEscape", "wRelationship", "wRisk", "wHonest", "wPromise", "wSabotage", "wCost",
           "voteAlpha", "voteBetaKept", "voteBetaBroken", "voteGamma", "voteDelta", "voteEpsilon", "voteZeta", "voteEta", "voteKappa"]
SENSITIVITY_N = 50


def seeds(first: int, n: int):
    return list(range(first, first + n))


def require_registration():
    manifest = ROOT / "results" / "MANIFEST.json"
    if not manifest.exists():
        sys.exit("Refusing: results/MANIFEST.json does not exist. Freeze the code first (python -m analysis.manifest).")
    m = json.loads(manifest.read_text(encoding="utf-8"))
    if not m.get("preregistration", {}).get("url"):
        sys.exit("Refusing: the pre-registration URL is empty in results/MANIFEST.json. Confirmatory seeds run only after registration.")
    head = subprocess.run(["git", "rev-parse", "HEAD"], cwd=ROOT, capture_output=True, text=True).stdout.strip()
    if head != m.get("commit"):
        sys.exit(f"Refusing: HEAD {head[:8]} is not the frozen commit {str(m.get('commit'))[:8]}.")


def compress(folder: Path):
    for f in folder.glob("*.jsonl"):
        with f.open("rb") as src, gzip.open(str(f) + ".gz", "wb", compresslevel=6) as dst:
            shutil.copyfileobj(src, dst)
        f.unlink()


def shard_run(run_id, out: Path, seed_list, conditions, personas, scarcities, workers, extra=()):
    """One process per shard; each writes its own CSV (<run_id>__NN.csv) and log folder."""
    out.mkdir(parents=True, exist_ok=True)
    workers = max(1, min(workers, len(seed_list)))
    shards = [seed_list[i::workers] for i in range(workers)]
    procs = []
    for k, shard in enumerate(shards):
        rid = f"{run_id}__{k:02d}"
        cmd = [str(RUNNER), "-batchmode", "-nographics", "-seeds", ",".join(map(str, shard)), "-conditions", ",".join(conditions),
               "-personas", ",".join(personas), "-scarcities", ",".join(scarcities), "-timescale", "10", "-lean", "true",
               "-out", str(out), "-runId", rid, "-logFile", str(out / f"{rid}_runner.log"), *extra]
        procs.append((rid, subprocess.Popen(cmd, cwd=RUNNER.parent)))
    failed = 0
    for rid, p in procs:
        if p.wait() != 0:
            failed += 1
            print(f"  {rid}: exit {p.returncode} (run the same command again to resume)")
    for rid, _ in procs:
        compress(out / "logs" / rid)
    return failed


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--stage", required=True, choices=["dev", "main", "sensitivity", "exploratory"])
    ap.add_argument("--workers", type=int, default=8)
    ap.add_argument("--results", default=str(ROOT / "results" / "t1"))
    ap.add_argument("--first-seed", type=int, default=21, help="dev only")
    ap.add_argument("--n", type=int, default=20, help="dev only")
    a = ap.parse_args()
    if not RUNNER.exists():
        sys.exit(f"No runner at {RUNNER}: build it first (LiftPact ▸ Experiments ▸ Build Headless Runner).")
    out = Path(a.results).resolve()
    start = time.time()

    if a.stage == "dev":
        if a.first_seed + a.n > CONFIRMATORY_FIRST_SEED:
            sys.exit("dev seeds must stay below the confirmatory range.")
        failed = shard_run("dev", out, seeds(a.first_seed, a.n), ALL_CONDITIONS, ALL_PERSONAS, ["Low", "High"], a.workers)
    elif a.stage == "main":
        require_registration()
        failed = shard_run("t1_main", out, seeds(CONFIRMATORY_FIRST_SEED, PLANNED_N), ALL_CONDITIONS, ALL_PERSONAS, ["Low", "High"], a.workers)
    elif a.stage == "exploratory":
        require_registration()
        failed = shard_run("t1_noendorse", out, seeds(CONFIRMATORY_FIRST_SEED, PLANNED_N), ["C", "C_M1"], ["Betrayer", "Honest"], ["High"],
                           a.workers, ("-noendorse", "true"))
    else:
        require_registration()
        s = seeds(CONFIRMATORY_FIRST_SEED, SENSITIVITY_N)
        failed = 0
        common = (["C", "C_M1"], ["Betrayer", "Honest"], ["High"], a.workers)
        failed += shard_run("sens_base", out, s, *common)
        for vpb in ("0.1", "0.2"):
            failed += shard_run(f"sens_vpb{vpb.replace('.', '')}", out, s, *common, ("-vpb", vpb))
        for w in WEIGHTS:
            for scale, tag in (("0.75", "m25"), ("1.25", "p25")):
                failed += shard_run(f"sens_{w}_{tag}", out, s, *common, ("-weights", f"{w}={scale}"))
    print(f"{a.stage}: done in {time.time() - start:.0f} s, {failed} shard(s) failed.")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()

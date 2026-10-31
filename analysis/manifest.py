"""Records what was frozen for the evaluation: commit, tag, Unity version, backend model ids + prompt version, config asset hashes.

    python -m analysis.manifest --tag eval-v1
    python -m analysis.manifest --tag eval-v1 --registration-url https://osf.io/xxxxx     after registering

run_t1 / run_t2 refuse their confirmatory stages until the URL is here and HEAD is the frozen commit.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import subprocess
from pathlib import Path

from .run_t1 import ROOT, CONFIRMATORY_FIRST_SEED, PLANNED_N, RUNNER

CONFIGS = ["LiftPact/Assets/Data", "LiftPact/Assets/StreamingAssets/Experiments", "LiftPact/ProjectSettings/ProjectVersion.txt", "LiftPact/Assets/Scenes/Hotel_Greybox.unity", "LiftPact/Assets/Scenes/Hotel_Greybox/NavMesh.asset"]


def sha(path: Path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def git(*args):
    return subprocess.run(["git", *args], cwd=ROOT, capture_output=True, text=True).stdout.strip()


def config_hashes():
    out = {}
    for c in CONFIGS:
        p = ROOT / c
        if p.is_file():
            out[c] = sha(p)
        elif p.is_dir():
            for f in sorted(p.rglob("*")):
                if f.is_file() and f.suffix in (".asset", ".json"):
                    out[f.relative_to(ROOT).as_posix()] = sha(f)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--tag", default="eval-v1")
    ap.add_argument("--registration-url", default="")
    ap.add_argument("--gameplay-model", default="", help="filled in when T2's model is approved")
    ap.add_argument("--replication-model", default="")
    a = ap.parse_args()
    path = ROOT / "results" / "MANIFEST.json"
    old = json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}
    unity = re.search(r"m_EditorVersion: (\S+)", (ROOT / "LiftPact/ProjectSettings/ProjectVersion.txt").read_text()).group(1)
    prompt = re.search(r'PROMPT_VERSION\s*=\s*"([^"]+)"', (ROOT / "backend/app/prompts/__init__.py").read_text(encoding="utf-8"))
    runner_data = RUNNER.parent / "LiftPactRunner_Data"
    m = {
        "tag": a.tag, "commit": git("rev-parse", "HEAD"), "tagged_commit": git("rev-list", "-n", "1", a.tag), "dirty_paths": len(git("status", "--porcelain").splitlines()),
        "unity_version": unity, "backend": {"prompt_version": prompt.group(1) if prompt else "", "gameplay_model": a.gameplay_model or old.get("backend", {}).get("gameplay_model", ""),
                                            "replication_model": a.replication_model or old.get("backend", {}).get("replication_model", "")},
        "runner": {"global_metadata": sha(runner_data / "il2cpp_data/Metadata/global-metadata.dat") if (runner_data / "il2cpp_data/Metadata/global-metadata.dat").exists() else "",
                   "assembly": sha(runner_data / "Managed/Assembly-CSharp.dll") if (runner_data / "Managed/Assembly-CSharp.dll").exists() else ""},
        "seeds": {"pilot_excluded": [1, 20], "dev_exploratory": [21, 1000], "t1_confirmatory": [CONFIRMATORY_FIRST_SEED, CONFIRMATORY_FIRST_SEED + PLANNED_N - 1], "t2_scenarios": [3001, 3292]},
        "preregistration": {"url": a.registration_url or old.get("preregistration", {}).get("url", "")},
        "config_sha256": config_hashes(),
    }
    path.parent.mkdir(exist_ok=True)
    path.write_text(json.dumps(m, indent=1) + "\n", encoding="utf-8")
    print(f"{path}: commit {m['commit'][:10]}, tag {a.tag} -> {m['tagged_commit'][:10] or 'NOT TAGGED'}, {m['dirty_paths']} dirty paths, {len(m['config_sha256'])} hashed configs, registration: {m['preregistration']['url'] or 'NOT REGISTERED'}")


if __name__ == "__main__":
    main()

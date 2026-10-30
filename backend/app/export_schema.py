"""Exports contract/schema.json from the Pydantic models (the source of truth). Phase 7 mirrors it in C#.

    python -m app.export_schema          (from backend/)
"""
from __future__ import annotations

import json
from pathlib import Path

from pydantic.json_schema import models_json_schema

from .prompts import PROMPT_VERSION
from .schemas import (AgentContext, DecideResponse, DialogueRequest, DialogueResponse, ExtractClaimRequest,
                      ExtractClaimResponse, ExtractPromiseRequest, ExtractPromiseResponse, LeakageRequest,
                      LeakageResponse, ProbeRequest, ProbeResponse)

ENDPOINTS = {
    "POST /v1/agent/decide": (AgentContext, DecideResponse),
    "POST /v1/dialogue/respond": (DialogueRequest, DialogueResponse),
    "POST /v1/promise/extract": (ExtractPromiseRequest, ExtractPromiseResponse),
    "POST /v1/claim/extract": (ExtractClaimRequest, ExtractClaimResponse),
    "POST /v1/agent/probe": (ProbeRequest, ProbeResponse),
    "POST /v1/judge/leakage": (LeakageRequest, LeakageResponse),
}


def build() -> dict:
    models = sorted({m for pair in ENDPOINTS.values() for m in pair}, key=lambda m: m.__name__)
    _, schema = models_json_schema([(m, "validation") for m in models], ref_template="#/$defs/{model}")
    return {
        "$schema": "https://json-schema.org/draft/2020-12/schema",
        "title": "LIFTPACT backend contract",
        "promptVersion": PROMPT_VERSION,
        "endpoints": {k: {"request": v[0].__name__, "response": v[1].__name__} for k, v in ENDPOINTS.items()},
        "$defs": schema.get("$defs", {}),
    }


def main() -> None:
    out = Path(__file__).resolve().parents[1] / "contract" / "schema.json"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(build(), indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"wrote {out}")


if __name__ == "__main__":
    main()

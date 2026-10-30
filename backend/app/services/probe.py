"""POST /v1/agent/probe: yes/no/unknown questions for the PSA, ELR and MSR metrics (temperature 0 requested)."""
from __future__ import annotations

from typing import Tuple

from ..conditions import visible_context
from ..prompts import PROBE_SYSTEM, character_system, probe_user
from ..schemas import CallMeta, ProbeAnswer, ProbeRequest
from .pipeline import Job, Runtime, execute


async def probe(rt: Runtime, req: ProbeRequest) -> Tuple[ProbeAnswer, CallMeta]:
    ctx = req.context
    system = character_system(PROBE_SYSTEM, ctx.profile.displayName)
    user = probe_user(visible_context(ctx), req.question)
    job = Job(endpoint="/v1/agent/probe", task=f"probe:{req.probeKind}", system=system, user=user, output_model=ProbeAnswer,
              request=req, session_id=ctx.sessionId, run_id=ctx.runId, run_kind=ctx.runKind, agent_id=ctx.agentId,
              condition=ctx.condition, tier=ctx.modelTier, temperature=0.0,
              fallback=lambda: ProbeAnswer(answer="unknown", confidence=0.0))
    return await execute(rt, job)

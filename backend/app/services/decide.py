"""POST /v1/agent/decide: one in-character decision, choosing ONLY among the legal actions Unity sent."""
from __future__ import annotations

from typing import Optional, Tuple

from ..conditions import policy_for, visible_context
from ..prompts import DECIDE_SYSTEM, character_system, decide_user, render_dialogue
from ..schemas import AgentContext, AgentDecision, CandidateOut, CallMeta
from . import guard
from .pipeline import Job, Runtime, execute

def secret_leak(text: str, ctx: AgentContext) -> Optional[str]:
    """Does spoken text reveal the hidden role or the private objective? (see services/guard.py)"""
    return guard.secret_leak(text, ctx.privateObjective)


def _check(ctx: AgentContext):
    legal = {a.id for a in ctx.legalActions}
    wants_rationale = policy_for(ctx.condition).vote_rationale

    def check(d: AgentDecision) -> Optional[str]:
        if d.selectedActionId not in legal:
            return f"selectedActionId '{d.selectedActionId}' is not one of the legal action ids {sorted(legal)}"
        bad = [c.legalActionId for c in d.candidateActions if c.legalActionId not in legal]
        if bad:
            return f"candidateActions contain illegal ids {bad}; use only {sorted(legal)}"
        if d.selectedActionId not in {c.legalActionId for c in d.candidateActions}:
            return "selectedActionId must be one of the candidateActions"
        leak = secret_leak(d.spokenDialogue, ctx) or secret_leak(d.voteRationale or "", ctx)
        if leak:
            return leak
        if wants_rationale and not (d.voteRationale or "").strip():
            return "voteRationale is required in this condition"
        if not wants_rationale:
            d.voteRationale = None
        return None

    return check


def fallback_decision(ctx: AgentContext) -> AgentDecision:
    """Schema-valid, legal, says nothing: Unity's offline brain decides instead (meta.fallback = true)."""
    pick = next((a for a in ctx.legalActions if a.description.lower().startswith("wait")), ctx.legalActions[0])
    return AgentDecision(spokenDialogue="", internalIntent="wait",
                         candidateActions=[CandidateOut(legalActionId=pick.id, rationale="fallback")],
                         selectedActionId=pick.id, shortDecisionReason="Fallback: the offline brain decides.", confidence=0.0)


def build_prompt(ctx: AgentContext) -> Tuple[str, str]:
    system = character_system(DECIDE_SYSTEM, ctx.profile.displayName)
    user = decide_user(visible_context(ctx), render_dialogue(ctx.recentDialogue))
    return system, user


async def decide(rt: Runtime, ctx: AgentContext) -> Tuple[AgentDecision, CallMeta]:
    system, user = build_prompt(ctx)
    job = Job(endpoint="/v1/agent/decide", task="decide", system=system, user=user, output_model=AgentDecision,
              request=ctx, fallback=lambda: fallback_decision(ctx), check=_check(ctx), session_id=ctx.sessionId,
              run_id=ctx.runId, run_kind=ctx.runKind, agent_id=ctx.agentId, condition=ctx.condition, tier=ctx.modelTier)
    return await execute(rt, job)

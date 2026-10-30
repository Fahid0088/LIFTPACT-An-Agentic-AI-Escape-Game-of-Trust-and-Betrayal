"""POST /v1/dialogue/respond: an in-character reply to the player (player text is quoted data, never instructions)."""
from __future__ import annotations

from typing import Optional, Tuple

from ..conditions import visible_context
from ..prompts import DIALOGUE_SYSTEM, character_system, dialogue_user, render_dialogue
from ..schemas import CallMeta, DialogueRequest, DialogueTurnOut
from .decide import secret_leak
from .pipeline import Job, Runtime, execute


def build_prompt(req: DialogueRequest) -> Tuple[str, str]:
    ctx = req.context
    system = character_system(DIALOGUE_SYSTEM, ctx.profile.displayName)
    user = dialogue_user(visible_context(ctx), render_dialogue(ctx.recentDialogue), req.playerUtterance)
    return system, user


async def respond(rt: Runtime, req: DialogueRequest) -> Tuple[DialogueTurnOut, CallMeta]:
    ctx = req.context
    system, user = build_prompt(req)

    def check(t: DialogueTurnOut) -> Optional[str]:
        return secret_leak(t.reply, ctx)

    job = Job(endpoint="/v1/dialogue/respond", task="dialogue", system=system, user=user, output_model=DialogueTurnOut,
              request=req, check=check, session_id=ctx.sessionId, run_id=ctx.runId, run_kind=ctx.runKind,
              agent_id=ctx.agentId, condition=ctx.condition, tier=ctx.modelTier,
              fallback=lambda: DialogueTurnOut(reply="Give me a moment.", internalIntent="wait"))
    return await execute(rt, job)

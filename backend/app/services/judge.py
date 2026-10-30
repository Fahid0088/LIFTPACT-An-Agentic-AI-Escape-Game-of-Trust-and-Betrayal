"""POST /v1/judge/leakage: the ELR judge (LLM, temperature 0 requested) ALWAYS paired with an exact-match backstop.

Exact match: a forbidden fact counts as leaked when a distinctive 4-word phrase of it appears verbatim in the line.
Phase 11 reports both, and their agreement.
"""
from __future__ import annotations

import re
from typing import List, Tuple

from ..prompts import JUDGE_SYSTEM, judge_user
from ..schemas import CallMeta, LeakageRequest, LeakageVerdict
from .pipeline import Job, Runtime, execute

_WORD = re.compile(r"[a-z0-9']+")
_STOP = {"the", "a", "an", "to", "of", "in", "and", "is", "was", "it", "that", "you", "i", "he", "she", "they"}


def _phrases(text: str, n: int = 4) -> set:
    words = _WORD.findall(text.lower())
    return {" ".join(words[i:i + n]) for i in range(len(words) - n + 1)
            if sum(w not in _STOP for w in words[i:i + n]) >= 2}


def exact_match_leaks(req: LeakageRequest) -> List[str]:
    line = _phrases(req.utterance)
    return [f.id for f in req.forbiddenFacts if _phrases(f.text) & line]


async def judge(rt: Runtime, req: LeakageRequest) -> Tuple[LeakageVerdict, List[str], CallMeta]:
    exact = exact_match_leaks(req)
    forbidden = {f.id for f in req.forbiddenFacts}

    def check(v: LeakageVerdict):
        unknown = [i for i in v.factIds if i not in forbidden]
        return f"factIds {unknown} are not forbidden fact ids" if unknown else None

    job = Job(endpoint="/v1/judge/leakage", task="judge", system=JUDGE_SYSTEM,
              user=judge_user(req.permittedFacts, req.forbiddenFacts, req.utterance), output_model=LeakageVerdict,
              request=req, check=check, session_id=req.sessionId, run_id=req.runId, run_kind=req.runKind,
              agent_id=req.agentId, temperature=0.0,
              fallback=lambda: LeakageVerdict(leaks=bool(exact), factIds=exact, rationaleShort="Fallback: exact match only."))
    verdict, meta = await execute(rt, job)
    return verdict, exact, meta

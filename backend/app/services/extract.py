"""POST /v1/promise/extract (natural language → Commitment DSL or Unverifiable) and POST /v1/claim/extract."""
from __future__ import annotations

from typing import Dict, List, Optional, Tuple

from ..prompts import EXTRACT_CLAIM_SYSTEM, EXTRACT_PROMISE_SYSTEM, extract_user
from ..schemas import (CallMeta, ClaimExtraction, CommitmentTermOut, ExtractClaimRequest, ExtractPromiseRequest,
                       PromiseExtraction)
from . import rules
from .pipeline import Job, Runtime, execute

# Which id field each DSL term needs (mirrors PromiseSystem.IsValid in Unity).
_REQUIRED = {"GIVE": "itemId", "RETURN": "itemId", "NOT_GIVE": "itemId", "DO_TASK": "taskId", "MEET": "roomId",
             "NOT_REVEAL": "factKey", "UNLOCK_FOR": "doorId", "SUPPORT_VOTE": "targetCharacterId",
             "REJECT_VOTE": "targetCharacterId"}


def known_lists(req: ExtractPromiseRequest) -> Dict[str, List[str]]:
    return {"items": req.knownItems, "rooms": req.knownRooms, "tasks": req.knownTasks, "doors": req.knownDoors,
            "characters": req.knownCharacters}


def _term_problem(t: Optional[CommitmentTermOut], known: Dict[str, List[str]], label: str) -> Optional[str]:
    if t is None:
        return None
    field = _REQUIRED[t.type]
    value = getattr(t, field)
    if not value:
        return f"{label} {t.type} needs {field}"
    lists = {"itemId": "items", "taskId": "tasks", "roomId": "rooms", "doorId": "doors", "targetCharacterId": "characters"}
    allowed = known.get(lists.get(field, ""), [])
    if allowed and value not in allowed:
        return f"{label} {field} '{value}' is not a known id ({', '.join(allowed)})"
    return None


async def extract_promise(rt: Runtime, req: ExtractPromiseRequest) -> Tuple[PromiseExtraction, CallMeta]:
    known = known_lists(req)
    user = extract_user(req.utterance, req.speakerId, req.listenerId, known)

    def check(x: PromiseExtraction) -> Optional[str]:
        # Normalise instead of rejecting: no promise → nothing to verify; a promise without a DSL term can't be
        # compiled by the engine, so it is Unverifiable by definition. Only wrong or missing ids get a repair.
        if not x.isPromise and (x.verifiable or x.consequent is not None):
            return ("isPromise=false contradicts verifiable=true / a filled consequent: decide whether the speaker "
                    "commits to a future action of their own, then make the fields agree")
        if not x.isPromise:
            x.antecedent = None
        elif x.verifiable and x.consequent is None:
            x.verifiable, x.antecedent = False, None
            x.unverifiableText = x.unverifiableText or req.utterance
        if x.verifiable:
            return _term_problem(x.consequent, known, "consequent") or _term_problem(x.antecedent, known, "antecedent")
        return None

    job = Job(endpoint="/v1/promise/extract", task="extract_promise", system=EXTRACT_PROMISE_SYSTEM, user=user,
              output_model=PromiseExtraction, request=req, check=check, session_id=req.sessionId, run_id=req.runId,
              run_kind=req.runKind, agent_id=req.listenerId, temperature=0.0,
              fallback=lambda: rules.extract_promise(req.utterance, req.speakerId, req.listenerId, known))
    return await execute(rt, job)


async def extract_claim(rt: Runtime, req: ExtractClaimRequest) -> Tuple[ClaimExtraction, CallMeta]:
    known = {"characters": req.knownCharacters, "items": req.knownItems}
    user = extract_user(req.utterance, req.speakerId, req.listenerId, known)
    job = Job(endpoint="/v1/claim/extract", task="extract_claim", system=EXTRACT_CLAIM_SYSTEM, user=user,
              output_model=ClaimExtraction, request=req, session_id=req.sessionId, run_id=req.runId,
              run_kind=req.runKind, agent_id=req.listenerId, temperature=0.0,
              fallback=lambda: ClaimExtraction(claims=rules.extract_claims(req.utterance, req.speakerId,
                                                                           req.knownCharacters, req.knownItems)))
    return await execute(rt, job)

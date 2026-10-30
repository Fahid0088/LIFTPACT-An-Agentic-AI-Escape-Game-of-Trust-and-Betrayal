"""Deterministic mock provider: schema-valid output, first legal action, rule-based extraction. Used by CI, dry runs
and the offline demo (LLM_PROVIDER=mock). No network, no cost."""
from __future__ import annotations

from ..schemas import (AgentDecision, CandidateOut, ClaimExtraction, DialogueTurnOut, LeakageVerdict, ProbeAnswer,
                       PromiseExtraction)
from ..services import rules
from .base import LLMCall, LLMResult, Provider


def _known(req) -> dict:
    return {"items": req.knownItems, "rooms": req.knownRooms, "tasks": req.knownTasks, "doors": req.knownDoors,
            "characters": req.knownCharacters}


class MockProvider(Provider):
    name = "mock"

    async def complete(self, call: LLMCall) -> LLMResult:
        req = call.context
        out = call.output_model
        if out is AgentDecision:
            ctx = req
            first = ctx.legalActions[0]
            parsed = AgentDecision(spokenDialogue="", internalIntent="wait",
                                   candidateActions=[CandidateOut(legalActionId=first.id, rationale="first legal action (mock)")],
                                   selectedActionId=first.id, shortDecisionReason="Mock provider: first legal action.",
                                   confidence=0.5, voteRationale="Mock: no rationale." if ctx.condition == "C_M3" else None)
        elif out is DialogueTurnOut:
            parsed = DialogueTurnOut(reply="Let me think about that.", internalIntent="socialize")
        elif out is PromiseExtraction:
            parsed = rules.extract_promise(req.utterance, req.speakerId, req.listenerId, _known(req))
        elif out is ClaimExtraction:
            parsed = ClaimExtraction(claims=rules.extract_claims(req.utterance, req.speakerId, req.knownCharacters, req.knownItems))
        elif out is ProbeAnswer:
            parsed = ProbeAnswer(answer="unknown", confidence=0.5)
        elif out is LeakageVerdict:
            parsed = LeakageVerdict(leaks=False, rationaleShort="Mock judge: exact-match check only.")
        else:  # pragma: no cover
            return LLMResult(error=f"mock has no output for {out.__name__}", error_kind="config", model_id="mock")
        text = parsed.model_dump_json()
        return LLMResult(parsed=parsed, raw_text=text, input_tokens=len(call.system + call.user) // 4,
                         output_tokens=len(text) // 4, model_id="mock", temperature_sent=call.temperature, stop_reason="end_turn")

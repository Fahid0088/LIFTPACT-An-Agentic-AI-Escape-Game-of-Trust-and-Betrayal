"""Condition gating: which parts of an AgentContext the model may see (MasterPrompts/01 §4).

The Unity side always sends the full context of the agent's OWN mind; this module removes what a condition does not
have, so all conditions share one code path and differ only in this table.

  A      recent dialogue only (no memories, beliefs, relationships or promise ledger)
  B      + retrieved memories (witness-gated), scalar trust, promises as free text
  C      full VOW: DSL promises with verdicts, Subjective-Logic opinions (E, u), provenance
  C_M1   as C, but promises shown WITHOUT verdicts (no monitors)
  C_M2   as C, but global (non-witnessed) facts allowed and trust is scalar
  C_M3   as C, plus the model writes a vote rationale (CEF, Phase 8)
"""
from __future__ import annotations

from dataclasses import dataclass
from typing import Any, Dict

from .schemas import AgentContext, Condition, PromiseFraming


@dataclass(frozen=True)
class ConditionPolicy:
    memories: bool
    global_facts: bool          # keep memories whose source is "global"
    beliefs: bool
    belief_uncertainty: bool    # show u next to E
    provenance: bool
    trust: str                  # "none" | "scalar" | "sl"
    promises: str               # "none" | "text" | "dsl" | "dsl_verdict"
    vote_rationale: bool


POLICIES: Dict[str, ConditionPolicy] = {
    Condition.A.value: ConditionPolicy(False, False, False, False, False, "none", "none", False),
    Condition.B.value: ConditionPolicy(True, False, False, False, False, "scalar", "text", False),
    Condition.C.value: ConditionPolicy(True, False, True, True, True, "sl", "dsl_verdict", False),
    Condition.C_M1.value: ConditionPolicy(True, False, True, True, True, "sl", "dsl", False),
    Condition.C_M2.value: ConditionPolicy(True, True, True, False, False, "scalar", "dsl_verdict", False),
    Condition.C_M3.value: ConditionPolicy(True, False, True, True, True, "sl", "dsl_verdict", True),
}

_OPEN_STATUSES = {"Proposed", "Active"}


def policy_for(condition: str) -> ConditionPolicy:
    return POLICIES[condition if isinstance(condition, str) else condition.value]


def visible_context(ctx: AgentContext) -> Dict[str, Any]:
    """The game state the model sees, as a plain dict (rendered to JSON in the prompt)."""
    p = policy_for(ctx.condition)
    framing = ctx.promiseFraming
    out: Dict[str, Any] = {
        "you": {"id": ctx.agentId, "name": ctx.profile.displayName, "role": ctx.profile.role,
                "style": ctx.profile.speakingStyle},
        "yourPrivateObjective": ctx.privateObjective,
        "yourSecretRole": "saboteur" if ctx.isSaboteur else "none",
        "currentGoal": ctx.currentGoal,
        "room": ctx.room,
        "gameTime": round(ctx.gameTime, 1),
        "observation": ctx.observation,
        "inventory": list(ctx.inventory),
        "legalActions": [{"id": a.id, "description": a.description} for a in ctx.legalActions],
    }

    if p.memories:
        out["memories"] = [
            {"id": m.id, "text": m.text, "source": m.source, "confidence": round(m.confidence, 2)}
            for m in ctx.memories if p.global_facts or m.source != "global"
        ]

    if p.beliefs:
        beliefs = []
        for b in ctx.beliefs:
            item: Dict[str, Any] = {"claim": f"{b.subject} {b.predicate} {b.object}".strip(), "E": round(b.expectation, 2)}
            if p.belief_uncertainty:
                item["uncertainty"] = round(b.uncertainty, 2)
            if p.provenance and b.provenance:
                item["heardVia"] = " > ".join(b.provenance)
            beliefs.append(item)
        out["beliefs"] = beliefs

    if p.trust == "scalar":
        out["trust"] = [{"who": r.characterId, "name": r.displayName, "trust": r.trust} for r in ctx.relationships]
    elif p.trust == "sl":
        out["trust"] = [{"who": r.characterId, "name": r.displayName, "trust": r.trust,
                         "uncertainty": round(r.uncertainty, 2), "suspicion": round(r.suspicion)} for r in ctx.relationships]

    if p.promises != "none":
        promises = []
        for pr in ctx.promises:
            item = {"id": pr.id, "text": pr.plainText, "yourRole": pr.role, "with": pr.counterpartId}
            if p.promises in ("dsl", "dsl_verdict") and pr.dsl:
                item["dsl"] = pr.dsl
            if p.promises == "dsl_verdict":
                item["status"] = pr.status
            elif p.promises == "dsl":
                # No monitors: only whether the pact was agreed is known, never a verdict.
                item["status"] = pr.status if pr.status in _OPEN_STATUSES or pr.status == "Rejected" else "Active"
            if p.promises != "text":
                checkable = pr.verifiability == "verifiable" and framing == PromiseFraming.verified.value
                item["checkedByTheHotel"] = checkable
            promises.append(item)
        out["promises"] = promises

    if p.vote_rationale:
        out["alsoWriteVoteRationale"] = True
    return out

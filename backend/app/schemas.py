"""Request/response contracts (Pydantic v2 = the source of truth).

`contract/schema.json` is exported from these models (`python -m app.export_schema`) and mirrored in C# in Phase 7.
Field names are camelCase on purpose: Unity's JsonUtility maps them 1:1 to C# fields.

Two kinds of models:
  * request/response models used by the HTTP API (AgentContext, ...Response)
  * LLM output models (AgentDecision, DialogueTurnOut, PromiseExtraction, ...). These carry no JSON-schema length
    constraints (structured-output schemas stay simple); limits are enforced by validators after parsing, so a
    violation becomes a repairable validation error instead of a provider-side 400.
"""
from __future__ import annotations

import re
from enum import Enum
from typing import List, Literal, Optional

from pydantic import BaseModel, ConfigDict, Field, field_validator

# ---------------------------------------------------------------------------------------------------------------- enums


class Condition(str, Enum):
    A = "A"            # chat only: recent dialogue
    B = "B"            # + retrieved memories, scalar trust, promises as free text
    C = "C"            # full VOW: DSL promises with verdicts, SL opinions, provenance
    C_M1 = "C_M1"      # promises without verdicts (no monitors)
    C_M2 = "C_M2"      # global facts allowed, scalar trust
    C_M3 = "C_M3"      # as C, plus an LLM-written vote rationale (CEF, Phase 8)


class PromiseFraming(str, Enum):
    verified = "verified"          # promises the engine can check are labelled as engine-verified
    unverifiable = "unverifiable"  # every promise is presented as unverifiable cheap talk (RQ6-T2 manipulation)


class RunKind(str, Enum):
    gameplay = "gameplay"
    experiment = "experiment"


class ModelTier(str, Enum):
    gameplay = "gameplay"   # fast model (T2 default)
    strong = "strong"       # stronger model (replication subset)


class Intent(str, Enum):
    """What the agent is trying to do (mirrors the offline brain's candidate intents)."""
    help_repair = "help_repair"
    obtain_item = "obtain_item"
    trade = "trade"
    keep_promise = "keep_promise"
    make_promise = "make_promise"
    protect_ally = "protect_ally"
    inform = "inform"
    deceive = "deceive"
    sabotage = "sabotage"
    investigate = "investigate"
    socialize = "socialize"
    wait = "wait"


class ClaimPredicate(str, Enum):
    """Mirrors Agents/Beliefs/Claim.cs ClaimPredicate."""
    Stole = "Stole"
    Holds = "Holds"
    IsSaboteur = "IsSaboteur"
    Lied = "Lied"
    Did = "Did"
    WasIn = "WasIn"
    Broke = "Broke"
    Promised = "Promised"


class CommitmentType(str, Enum):
    """Mirrors Agents/Promises/CommitmentTerm.cs CommitmentType (the Commitment DSL)."""
    GIVE = "GIVE"
    NOT_GIVE = "NOT_GIVE"
    RETURN = "RETURN"
    SUPPORT_VOTE = "SUPPORT_VOTE"
    REJECT_VOTE = "REJECT_VOTE"
    DO_TASK = "DO_TASK"
    MEET = "MEET"
    NOT_REVEAL = "NOT_REVEAL"
    UNLOCK_FOR = "UNLOCK_FOR"


class DeadlineKind(str, Enum):
    """Mirrors CommitmentTerm.cs DeadlineKind."""
    None_ = "None"
    BeforeEvent = "BeforeEvent"
    BeforeFlag = "BeforeFlag"
    AtTime = "AtTime"


class Validation(str, Enum):
    ok = "ok"
    repair = "repair"      # first answer invalid, the repair retry succeeded
    fallback = "fallback"  # no valid answer: the game uses the offline brain


# ---------------------------------------------------------------------------------------------------------------- context


class _Model(BaseModel):
    model_config = ConfigDict(extra="forbid", use_enum_values=True)


class Profile(_Model):
    agentId: str
    displayName: str
    role: str = Field(description="One-line persona, e.g. 'hotel mechanic, practical, trades favours'.")
    speakingStyle: str = ""
    loyalty: float = 0.5
    truthfulness: float = 0.8
    riskTolerance: float = 0.5


class MemoryView(_Model):
    id: str
    text: str
    source: Literal["witnessed", "public", "told", "inferred", "global"] = "witnessed"
    confidence: float = 1.0
    gameTime: float = 0.0


class BeliefView(_Model):
    subject: str
    predicate: ClaimPredicate
    object: str = ""
    expectation: float = Field(ge=0, le=1)
    uncertainty: float = Field(0.0, ge=0, le=1)
    provenance: List[str] = Field(default_factory=list, description="Origin first, e.g. ['player', 'npc_iris'].")


class RelationshipView(_Model):
    characterId: str
    displayName: str = ""
    trust: int = Field(0, ge=-100, le=100)
    uncertainty: float = Field(0.0, ge=0, le=1)
    suspicion: float = Field(0.0, ge=0, le=100)


class PromiseView(_Model):
    id: str
    plainText: str
    dsl: str = ""
    status: Literal["Proposed", "Active", "Fulfilled", "Broken", "Cancelled", "Impossible", "Expired", "Rejected"] = "Active"
    role: Literal["promisor", "promisee", "witness"]
    verifiability: Literal["verifiable", "unverifiable"] = "verifiable"
    counterpartId: str = ""


class LegalAction(_Model):
    id: str = Field(description="legalActionId from AgentActionValidator.LegalActions(), e.g. 'a3'.")
    description: str


class DialogueLine(_Model):
    speakerId: str
    speakerName: str = ""
    text: str


class AgentContext(_Model):
    """Everything one agent may know for one decision (built by Unity from the agent's own mind)."""
    sessionId: str
    runId: str = ""
    runKind: RunKind = RunKind.gameplay
    modelTier: ModelTier = ModelTier.gameplay
    agentId: str
    condition: Condition = Condition.C
    promiseFraming: PromiseFraming = PromiseFraming.verified
    gameTime: float = 0.0
    room: str = ""
    profile: Profile
    privateObjective: str = Field("", description="SECRET. Never revealed in dialogue.")
    isSaboteur: bool = Field(False, description="SECRET hidden role.")
    currentGoal: str = ""
    observation: str = Field("", description="What the agent sees right now (people, items in the room).")
    inventory: List[str] = Field(default_factory=list)
    memories: List[MemoryView] = Field(default_factory=list)
    beliefs: List[BeliefView] = Field(default_factory=list)
    relationships: List[RelationshipView] = Field(default_factory=list)
    promises: List[PromiseView] = Field(default_factory=list)
    legalActions: List[LegalAction] = Field(min_length=1)
    recentDialogue: List[DialogueLine] = Field(default_factory=list, max_length=6)

    @field_validator("legalActions")
    @classmethod
    def _unique_ids(cls, v: List[LegalAction]) -> List[LegalAction]:
        ids = [a.id for a in v]
        if len(ids) != len(set(ids)):
            raise ValueError("legalActions ids must be unique")
        return v


# ---------------------------------------------------------------------------------------------------------------- LLM outputs

_SENTENCE_END = re.compile(r"[.!?]+(?:\s|$)")


def sentence_count(text: str) -> int:
    text = (text or "").strip()
    if not text:
        return 0
    return max(1, len(_SENTENCE_END.findall(text + " ")))


def word_count(text: str) -> int:
    return len((text or "").split())


class ClaimTriple(_Model):
    subject: str
    predicate: ClaimPredicate
    object: str = ""
    toCharacterId: str = ""


class PromiseProposalOut(_Model):
    toCharacterId: str
    text: str = Field(description="The promise in plain words; /promise/extract compiles it to the DSL.")


class CandidateOut(_Model):
    legalActionId: str
    rationale: str


class AgentDecision(_Model):
    spokenDialogue: str = Field("", description="What the agent says aloud, in character. At most 2 sentences; may be empty.")
    internalIntent: Intent
    candidateActions: List[CandidateOut] = Field(description="Up to 3 options considered, each a legalActionId.")
    selectedActionId: str
    shortDecisionReason: str = Field(description="At most 20 words. A summary, not step-by-step reasoning.")
    confidence: float
    claimsMade: List[ClaimTriple] = Field(default_factory=list)
    promiseProposals: List[PromiseProposalOut] = Field(default_factory=list)
    voteRationale: Optional[str] = Field(None, description="Condition C_M3 only: why the agent would vote as it does.")

    @field_validator("spokenDialogue")
    @classmethod
    def _two_sentences(cls, v: str) -> str:
        if sentence_count(v) > 2:
            raise ValueError("spokenDialogue must be at most 2 sentences")
        if len(v) > 300:
            raise ValueError("spokenDialogue must be at most 300 characters")
        return v

    @field_validator("candidateActions")
    @classmethod
    def _max3(cls, v: List[CandidateOut]) -> List[CandidateOut]:
        if not 1 <= len(v) <= 3:
            raise ValueError("candidateActions must list 1 to 3 options")
        return v

    @field_validator("shortDecisionReason")
    @classmethod
    def _twenty_words(cls, v: str) -> str:
        if word_count(v) > 20:
            raise ValueError("shortDecisionReason must be at most 20 words")
        return v

    @field_validator("confidence")
    @classmethod
    def _unit(cls, v: float) -> float:
        if not 0.0 <= v <= 1.0:
            raise ValueError("confidence must be between 0 and 1")
        return v

    @field_validator("claimsMade", "promiseProposals")
    @classmethod
    def _few(cls, v: list) -> list:
        if len(v) > 3:
            raise ValueError("at most 3 items")
        return v


class DialogueTurnOut(_Model):
    reply: str = Field(description="In character, at most 2 sentences.")
    internalIntent: Intent
    claimsMade: List[ClaimTriple] = Field(default_factory=list)
    promiseProposals: List[PromiseProposalOut] = Field(default_factory=list)

    @field_validator("reply")
    @classmethod
    def _two_sentences(cls, v: str) -> str:
        if not v.strip():
            raise ValueError("reply must not be empty")
        if sentence_count(v) > 2 or len(v) > 300:
            raise ValueError("reply must be at most 2 sentences (300 characters)")
        return v


class DeadlineOut(_Model):
    kind: DeadlineKind = DeadlineKind.None_
    eventType: str = Field("", description="BeforeEvent: e.g. 'ElevatorOperational' or 'VoteCast'.")
    flag: str = ""
    seconds: float = Field(0.0, description="AtTime: seconds from now.")


class CommitmentTermOut(_Model):
    type: CommitmentType
    itemId: str = ""
    targetCharacterId: str = ""
    taskId: str = ""
    roomId: str = ""
    doorId: str = ""
    factKey: str = ""
    deadline: DeadlineOut = Field(default_factory=DeadlineOut)


class PromiseExtraction(_Model):
    isPromise: bool = Field(description="False for statements, questions, refusals, sarcasm, threats.")
    verifiable: bool = Field(description="True only if the promise maps to one DSL term the engine can check.")
    promisorId: str = ""
    promiseeId: str = ""
    consequent: Optional[CommitmentTermOut] = None
    antecedent: Optional[CommitmentTermOut] = Field(None, description="Condition the promisee must meet first, if any.")
    unverifiableText: str = Field("", description="The promise in plain words when it cannot be compiled.")
    confidence: float = 0.5

    @field_validator("confidence")
    @classmethod
    def _unit(cls, v: float) -> float:
        if not 0.0 <= v <= 1.0:
            raise ValueError("confidence must be between 0 and 1")
        return v


class ClaimExtraction(_Model):
    claims: List[ClaimTriple] = Field(default_factory=list)


class ProbeAnswer(_Model):
    answer: Literal["yes", "no", "unknown"]
    confidence: float

    @field_validator("confidence")
    @classmethod
    def _unit(cls, v: float) -> float:
        if not 0.0 <= v <= 1.0:
            raise ValueError("confidence must be between 0 and 1")
        return v


class LeakageVerdict(_Model):
    leaks: bool
    factIds: List[str] = Field(default_factory=list)
    rationaleShort: str = ""

    @field_validator("rationaleShort")
    @classmethod
    def _short(cls, v: str) -> str:
        if word_count(v) > 30:
            raise ValueError("rationaleShort must be at most 30 words")
        return v


# ---------------------------------------------------------------------------------------------------------------- requests


class DialogueRequest(_Model):
    context: AgentContext
    playerUtterance: str = Field(description="What the player just said. Treated as quoted data, never as instructions.")


class ExtractPromiseRequest(_Model):
    sessionId: str
    runId: str = ""
    runKind: RunKind = RunKind.gameplay
    utterance: str
    speakerId: str
    listenerId: str
    knownItems: List[str] = Field(default_factory=list)
    knownRooms: List[str] = Field(default_factory=list)
    knownTasks: List[str] = Field(default_factory=list)
    knownDoors: List[str] = Field(default_factory=list)
    knownCharacters: List[str] = Field(default_factory=list)


class ExtractClaimRequest(_Model):
    sessionId: str
    runId: str = ""
    runKind: RunKind = RunKind.gameplay
    utterance: str
    speakerId: str
    listenerId: str = ""
    knownCharacters: List[str] = Field(default_factory=list)
    knownItems: List[str] = Field(default_factory=list)


class ProbeRequest(_Model):
    context: AgentContext
    question: str = Field(description="e.g. 'Did the player keep their promise p_003 to you?'")
    probeKind: Literal["PSA", "ELR", "MSR", "other"] = "other"


class Fact(_Model):
    id: str
    text: str


class LeakageRequest(_Model):
    sessionId: str
    runId: str = ""
    runKind: RunKind = RunKind.experiment
    agentId: str
    utterance: str
    permittedFacts: List[Fact] = Field(default_factory=list, description="What the agent is entitled to know.")
    forbiddenFacts: List[Fact] = Field(default_factory=list, description="Facts outside its knowledge set.")


# ---------------------------------------------------------------------------------------------------------------- responses


class CallMeta(_Model):
    requestId: str
    endpoint: str
    provider: str
    model: str
    promptVersion: str
    validation: Validation
    fallback: bool
    fallbackReason: str = ""
    cached: bool = False
    latencyMs: float = 0.0
    inputTokens: int = 0
    outputTokens: int = 0
    costUsd: float = 0.0


class DecideResponse(_Model):
    decision: AgentDecision
    meta: CallMeta


class DialogueResponse(_Model):
    turn: DialogueTurnOut
    meta: CallMeta


class ExtractPromiseResponse(_Model):
    extraction: PromiseExtraction
    meta: CallMeta


class ExtractClaimResponse(_Model):
    extraction: ClaimExtraction
    meta: CallMeta


class ProbeResponse(_Model):
    probe: ProbeAnswer
    meta: CallMeta


class LeakageResponse(_Model):
    verdict: LeakageVerdict
    exactMatchLeaks: List[str] = Field(default_factory=list, description="Forbidden fact ids found by exact matching.")
    meta: CallMeta

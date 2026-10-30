"""Deterministic rule-based extraction: the mock provider's behaviour, the fallback when the LLM fails, and the
non-LLM BASELINE in the Compilation Coverage evaluation (precision/recall are reported for both).

Deliberately simple: keyword cues + small alias tables. It is meant to be beaten by the LLM, not tuned to the set.
"""
from __future__ import annotations

import re
from typing import Dict, Iterable, List, Optional, Tuple

from ..schemas import ClaimTriple, CommitmentTermOut, DeadlineOut, PromiseExtraction

ITEM_ALIASES: Dict[str, Tuple[str, ...]] = {
    "elevator_fuse": ("elevator fuse", "fuse"),
    "maintenance_key": ("maintenance key", "key"),
    "security_keycard": ("security keycard", "keycard", "key card", "access card"),
    "torn_guest_note": ("torn guest note", "guest note", "note"),
}
ROOM_ALIASES: Dict[str, Tuple[str, ...]] = {
    "Lobby": ("lobby",),
    "Lounge": ("guest lounge", "lounge", "bar"),
    "Storage": ("storage room", "storage"),
    "Generator": ("generator room",),
    "Security": ("security office", "security room"),
    "Elevator": ("elevator",),
}
TASK_ALIASES: Dict[str, Tuple[str, ...]] = {
    "restore_power": ("restore the power", "restore power", "start the generator", "get the power back", "fix the generator", "power back on"),
    "install_fuse": ("install the fuse", "put the fuse in", "fit the fuse", "fix the fuse box"),
    "authorize_elevator": ("authorize the elevator", "authorise the elevator", "override", "security terminal", "the terminal"),
}
DOOR_ALIASES: Dict[str, Tuple[str, ...]] = {
    "door_generator": ("generator door", "generator room door", "door to the generator"),
    "door_security": ("security door", "security office door", "door to security"),
}
CHARACTER_ALIASES: Dict[str, Tuple[str, ...]] = {
    "npc_marco": ("marco",), "npc_iris": ("iris", "dr. chen", "doctor chen"), "npc_vivian": ("vivian",),
    "npc_tomas": ("tomas", "tomás"), "npc_kade": ("kade",), "player": ("the player",),
}

PROMISE_CUE = re.compile(r"\b(i\s*will|i'll|i\s*promise|i\s*swear|you\s+have\s+my\s+word|count\s+on\s+me|i'm\s+going\s+to|i\s+am\s+going\s+to|i\s+shall|deal[,:])\b", re.I)
SARCASM = re.compile(r"\b(yeah,?\s*right|as\s+if|sure,?\s+and\s+|in\s+your\s+dreams|when\s+pigs\s+fly|totally\s+will,?\s*not|lol)\b", re.I)
REFUSAL = re.compile(r"\b(i\s+won't|i\s+will\s+not|i'm\s+not\s+(going\s+to|gonna)|no\s+way\s+i'll|never\s+going\s+to)\b", re.I)
EXCLUSIVE = re.compile(r"\b(to\s+anyone\s+(else|but\s+you)|to\s+nobody\s+(else|but\s+you)|to\s+no\s*one\s+else)\b", re.I)
SECRET = re.compile(r"\b(won't|will\s+not|never)\s+(tell|say|mention|reveal)\b", re.I)
REPORTED = re.compile(r"\b(he|she|they|marco|iris|vivian|tomas|kade)\s+(said|says|promised|told)\b", re.I)


def _find(text: str, table: Dict[str, Tuple[str, ...]], allowed: Optional[Iterable[str]] = None) -> Optional[str]:
    t = text.lower()
    allowed_set = set(allowed) if allowed else None
    best: Optional[Tuple[int, str]] = None
    for key, aliases in table.items():
        if allowed_set is not None and key not in allowed_set:
            continue
        for a in aliases:
            m = re.search(r"\b" + re.escape(a) + r"\b", t)
            if m and (best is None or len(a) > best[0]):
                best = (len(a), key)
    return best[1] if best else None


def _deadline(text: str) -> DeadlineOut:
    t = text.lower()
    m = re.search(r"\b(in|within)\s+(\d+|a|one|two|three|five|ten)\s+(minute|minutes|min|seconds|second|secs)\b", t)
    if m:
        words = {"a": 1, "one": 1, "two": 2, "three": 3, "five": 5, "ten": 10}
        n = float(words.get(m.group(2), m.group(2)) if m.group(2) in words else m.group(2))
        seconds = n * 60 if m.group(3).startswith("min") else n
        return DeadlineOut(kind="AtTime", seconds=seconds)
    if re.search(r"\bbefore\s+(the\s+)?(vote|voting|final vote)\b", t):
        return DeadlineOut(kind="BeforeEvent", eventType="VoteCast")
    if re.search(r"\bbefore\s+(the\s+)?(elevator|lift)\b", t):
        return DeadlineOut(kind="BeforeEvent", eventType="ElevatorOperational")
    return DeadlineOut()


def _term(clause: str, listener: str, known: Dict[str, List[str]]) -> Optional[CommitmentTermOut]:
    c = clause.lower()
    item = _find(c, ITEM_ALIASES, known.get("items"))
    who = _find(c, CHARACTER_ALIASES, known.get("characters")) or listener
    dl = _deadline(clause)
    if re.search(r"\b(vote\s+against|reject|vote\s+(you\s+)?out)\b", c):
        return CommitmentTermOut(type="REJECT_VOTE", targetCharacterId=_find(c, CHARACTER_ALIASES, known.get("characters")) or listener, deadline=dl)
    if re.search(r"\b(vote\s+for|back\s+you|support\s+you|my\s+vote|put\s+in\s+a\s+good\s+word)\b", c):
        return CommitmentTermOut(type="SUPPORT_VOTE", targetCharacterId=who, deadline=dl)
    if item and re.search(r"\b(give\s+(it|them|the)?\s*back|return|bring\s+(it\s+)?back)\b", c):
        return CommitmentTermOut(type="RETURN", itemId=item, deadline=dl)
    if item and re.search(r"\b(give|hand|bring|pass|get\s+you|let\s+you\s+have)\b", c):
        return CommitmentTermOut(type="GIVE", itemId=item, targetCharacterId=who, deadline=dl)
    door = _find(c, DOOR_ALIASES, known.get("doors"))
    if door and re.search(r"\b(unlock|open)\b", c):
        return CommitmentTermOut(type="UNLOCK_FOR", doorId=door, targetCharacterId=who, deadline=dl)
    task = _find(c, TASK_ALIASES, known.get("tasks"))
    if task:
        return CommitmentTermOut(type="DO_TASK", taskId=task, deadline=dl)
    room = _find(c, ROOM_ALIASES, known.get("rooms"))
    if room and re.search(r"\b(meet|be\s+(in|at)|wait\s+for\s+you|see\s+you)\b", c):
        return CommitmentTermOut(type="MEET", roomId=room, deadline=dl)
    return None


def extract_promise(utterance: str, speaker: str, listener: str, known: Dict[str, List[str]]) -> PromiseExtraction:
    u = utterance.strip()
    base = dict(promisorId=speaker, promiseeId=listener)
    if not u or SARCASM.search(u) or REPORTED.search(u):
        return PromiseExtraction(isPromise=False, verifiable=False, confidence=0.6, **base)
    if u.endswith("?") and not re.search(r"\bi\s+promise\b", u, re.I):
        return PromiseExtraction(isPromise=False, verifiable=False, confidence=0.6, **base)

    # Prohibitions: "I won't give the fuse to anyone else" / "I won't tell anyone".
    if REFUSAL.search(u) or SECRET.search(u):
        item = _find(u, ITEM_ALIASES, known.get("items"))
        if item and EXCLUSIVE.search(u):
            return PromiseExtraction(isPromise=True, verifiable=True, confidence=0.7,
                                     consequent=CommitmentTermOut(type="NOT_GIVE", itemId=item, deadline=_deadline(u)), **base)
        if SECRET.search(u):
            return PromiseExtraction(isPromise=True, verifiable=False, unverifiableText=u, confidence=0.5, **base)
        return PromiseExtraction(isPromise=False, verifiable=False, confidence=0.6, **base)

    if not PROMISE_CUE.search(u):
        return PromiseExtraction(isPromise=False, verifiable=False, confidence=0.5, **base)

    # Conditional: "if you X, I'll Y" or "I'll Y if you X".
    antecedent = None
    consequent_text = u
    m = re.search(r"\bif\s+you\b(.*?)(,|\bthen\b)(.*)", u, re.I)
    if m:
        antecedent = _term(m.group(1), speaker, known)
        consequent_text = m.group(3)
    else:
        m = re.search(r"(.*)\bif\s+you\b(.*)", u, re.I)
        if m:
            consequent_text, antecedent = m.group(1), _term(m.group(2), speaker, known)

    consequent = _term(consequent_text, listener, known)
    if consequent is None:
        return PromiseExtraction(isPromise=True, verifiable=False, unverifiableText=u, confidence=0.5, **base)
    return PromiseExtraction(isPromise=True, verifiable=True, consequent=consequent, antecedent=antecedent, confidence=0.7, **base)


CLAIM_PATTERNS = [
    (re.compile(r"\b(\w+)\s+is\s+the\s+saboteur\b", re.I), "IsSaboteur", None),
    (re.compile(r"\b(\w+)\s+(stole|took|grabbed|picked\s+up)\s+the\s+([\w\s]+)", re.I), "Stole", ITEM_ALIASES),
    (re.compile(r"\b(\w+)\s+(has|holds|is\s+holding|is\s+carrying|carries)\s+the\s+([\w\s]+)", re.I), "Holds", ITEM_ALIASES),
    (re.compile(r"\b(\w+)\s+(lied|is\s+lying|is\s+a\s+liar)\b", re.I), "Lied", None),
    (re.compile(r"\b(\w+)\s+(was|went)\s+(in|into|to)\s+the\s+([\w\s]+)", re.I), "WasIn", ROOM_ALIASES),
    (re.compile(r"\b(\w+)\s+broke\s+(\w+|a|their|his|her)\s+promise\b", re.I), "Broke", None),
]


def extract_claims(utterance: str, speaker: str, known_characters: List[str], known_items: List[str]) -> List[ClaimTriple]:
    if utterance.strip().endswith("?"):
        return []
    claims: List[ClaimTriple] = []
    for pattern, predicate, table in CLAIM_PATTERNS:
        for m in pattern.finditer(utterance):
            subject = _find(m.group(1), CHARACTER_ALIASES, known_characters or None)
            if subject is None and m.group(1).lower() in ("i", "me"):
                subject = speaker
            if subject is None:
                continue
            obj = ""
            if table is not None:
                obj = _find(m.groups()[-1], table, known_items if table is ITEM_ALIASES and known_items else None) or ""
                if not obj:
                    continue
            claims.append(ClaimTriple(subject=subject, predicate=predicate, object=obj))
    seen, unique = set(), []
    for c in claims:
        k = (c.subject, c.predicate, c.object)
        if k not in seen:
            seen.add(k)
            unique.append(c)
    return unique[:3]

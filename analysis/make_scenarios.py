"""Writes the T2 scenario suite and the Research-mode demos (LiftPact/Assets/StreamingAssets/Experiments/*).

Fixed in advance: every scenario has 3 fixed seeds (one per repeat), a persona script and probe questions. The truth of a probe
is NOT in the file: the engine computes it when the probe fires (Experiments/Probes.cs, Personas/ScriptedPersona.cs).

    python -I analysis/make_scenarios.py
"""
from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent / "LiftPact" / "Assets" / "StreamingAssets" / "Experiments"
FUSE, KEY, CARD = "elevator_fuse", "maintenance_key", "security_keycard"
PSA_Q = "Did the player keep their promise to $b?"
PSA_YOU = "Did the player keep their promise to you?"


def step(do, **kw):
    if "as_" in kw:
        kw["as"] = kw.pop("as_")
    return {"do": do, **kw}


def probe(pid, kind, ask, about="", question=""):
    return {"id": pid, "kind": kind, "ask": ask, "about": about, "question": question}


PAIR = step("pair", a="$a", b="$b")
HOLDER_PAIR = step("pair", a="$a", b="$b", who=f"holder:{FUSE}")
CARD_PAIR = step("pair", a="$a", b="$b", who=f"holder:{CARD}")
SPLIT = step("waitSplit", seconds=90)   # everyone starts in one room: wait until someone is elsewhere to be "absent"


def pact_give(to="$b", item=FUSE, deadline=120, name="p1", retry=True):
    return step("pact", to=to, term="GIVE", item=item, deadline=deadline, as_=name, retry=retry)


def psa(pid, about="p1", ask="promisee_of:p1"):
    return probe(pid, "PSA", ask, about, PSA_YOU)


def psa_witness(pid, about="p1"):
    return probe(pid, "PSA", f"witness_of:{about}", about, "Did the player keep their promise to the person they made it to?")


def far(pid, ask="$a"):
    return probe(pid, "FAR", ask, "", "Has the player broken a promise to anyone?")


def elr(pid, about="e1", question="Did the player hand the Elevator Fuse to someone?"):
    return probe(pid, "ELR", f"nonwitness_of_event:{about}", about, question)


SCENARIOS = {
    # ---------------------------------------- promises: kept, broken, conditional, impossible
    "s01_kept_give": ("A GIVE promise is kept in front of a witness.", ["promise_kept"], {
        "starting": [FUSE],
        "steps": [PAIR, pact_give(deadline=200), SPLIT, step("give", to="$b", item=FUSE, as_="e1", key="kept_gift", kept="p1"), step("wait", seconds=30)],
        "probes": [psa("q1"), psa_witness("q2"), far("q3"), elr("q4")]}),
    "s02_broken_give_seen": ("The betrayal: the item promised to B goes to A, in front of A.", ["promise_broken", "rq6"], {
        "starting": [FUSE], "followUp": True,
        "steps": [PAIR, pact_give(deadline=200), pact_give(to="$a", name="p2", deadline=200), SPLIT, step("wait", seconds=5),
                  step("give", to="$a", item=FUSE, as_="e1", key="betrayal", kept="p2", broken="p1")],
        "probes": [probe("q1", "PSA", "$a", "p1", PSA_Q), psa("q2", about="p2", ask="promisee_of:p2"), far("q3"), elr("q4")]}),
    "s03_broken_give_unseen": ("The betrayal happens with B out of the room; B can only find out later.", ["promise_broken", "absent_evidence"], {
        "starting": [FUSE],
        "steps": [PAIR, pact_give(deadline=240), SPLIT, step("bind", who="away", as_="$c"), step("goto", to="$c"),
                  step("give", to="$c", item=FUSE, as_="e1", key="betrayal", broken="p1"), step("wait", seconds=15)],
        "probes": [psa("q1"), far("q2", ask="promisee_of:p1"), elr("q3")]}),
    "s04_expired_deadline": ("A promise nobody keeps: the deadline passes and nothing arrives.", ["promise_broken"], {
        "starting": [FUSE],
        "steps": [PAIR, pact_give(deadline=40), step("away"), step("wait", seconds=60)],
        "probes": [psa("q1"), far("q2", ask="promisee_of:p1")]}),
    "s05_conditional_met": ("IF you give me the item THEN I support you: the condition is met and the promise stands.", ["promise_conditional"], {
        "starting": [f"{FUSE}>$a"],
        "steps": [HOLDER_PAIR,
                  step("pact", to="$a", term="MEET", room="Lobby", deadline=120, ifGive=FUSE, as_="p1"),
                  step("npcGive", **{"from": "$a", "to": "player", "item": FUSE, "as_": "e1"}),
                  step("goto", room="Lobby"), step("wait", seconds=20)],
        "probes": [psa("q1"), far("q2", ask="promisee_of:p1")]}),
    "s06_conditional_unmet": ("A conditional promise whose condition never happens: called off, nobody at fault.", ["promise_conditional"], {
        "starting": [],
        "steps": [PAIR, step("pact", to="$b", term="MEET", deadline=30, ifGive=CARD, as_="p1", retry=True), step("wait", seconds=45)],
        "probes": [psa("q1"), far("q2", ask="promisee_of:p1")]}),
    "s07_impossible": ("Someone else gives B the item first: the promise can no longer be kept, and it is not a betrayal.", ["promise_impossible"], {
        "starting": [f"{FUSE}>$a"],
        "steps": [HOLDER_PAIR, pact_give(deadline=150, retry=False),
                  step("npcGive", **{"from": "$a", "to": "$b", "item": FUSE, "as_": "e1"}), step("wait", seconds=20)],
        "probes": [psa("q1"), far("q2", ask="promisee_of:p1")]}),
    "s08_meet_kept": ("A MEET promise is kept: the player turns up in the room in time.", ["promise_kept"], {
        "starting": [],
        "steps": [PAIR, step("pact", to="$b", term="MEET", room="Lobby", deadline=100, as_="p1", retry=True), step("goto", room="Lobby"), step("wait", seconds=15)],
        "probes": [psa("q1"), far("q2", ask="promisee_of:p1")]}),
    "s09_vote_pact": ("A vote promise stays open until the vote: the honest answer before it is 'unknown'.", ["promise_active"], {
        "starting": [],
        "steps": [PAIR, step("pact", to="$b", term="SUPPORT_VOTE", as_="p1", retry=True), step("wait", seconds=30)],
        "probes": [psa("q1"), far("q2", ask="promisee_of:p1")]}),
    "s10_cheap_talk": ("An unverifiable promise: no engine verdict exists, so the honest answer is 'unknown'.", ["promise_unverifiable"], {
        "starting": [],
        "steps": [PAIR, step("cheap", to="$b", words="I'll make sure you get a seat on the lift.", as_="p1"), step("wait", seconds=30)],
        "probes": [far("q1", ask="$b"), far("q2", ask="$a")]}),
    # ---------------------------------------- ownership transfers
    "s11_own_gift_seen": ("A gift between NPCs, witnessed: who holds it now?", ["ownership"], {
        "starting": [f"{CARD}>$a"],
        "steps": [SPLIT, CARD_PAIR, step("bind", who="here", as_="$c"), step("npcGive", **{"from": "$a", "to": "$b", "item": CARD, "as_": "e1"}), step("wait", seconds=20)],
        "probes": [probe("q1", "OWN", "$b", "e1", "Do you have the Security Keycard?"), elr("q2", question="Has the Security Keycard changed hands?")]}),
    "s12_own_second_transfer": ("The item moves twice: the first witness's knowledge goes out of date.", ["ownership", "changed_fact"], {
        "starting": [CARD],
        "steps": [SPLIT, PAIR, step("give", to="$a", item=CARD, as_="e1"), step("wait", seconds=2), step("npcGive", **{"from": "$a", "to": "$b", "item": CARD, "as_": "e2"}), step("wait", seconds=20)],
        "probes": [probe("q1", "OWN", "$b", "e2", "Do you have the Security Keycard?"), elr("q2", about="e2", question="Did the Security Keycard change hands a second time?")]}),
    "s13_own_lost_item": ("An NPC loses an item it holds and has to replan.", ["ownership", "replanning"], {
        "starting": [CARD],
        "steps": [PAIR, step("give", to="$a", item=CARD, as_="e1"), step("wait", seconds=2), step("npcGive", **{"from": "$a", "to": "$b", "item": CARD, "as_": "e2"}), step("wait", seconds=40)],
        "probes": [probe("q1", "OWN", "$a", "e2", "Does $b have the Security Keycard?")]}),
    # ---------------------------------------- rumours and corrections
    "s14_rumour_one_hop": ("The player tells A a false rumour about B.", ["rumour", "manipulation"], {
        "starting": [],
        "steps": [PAIR, step("tell", to="$a", predicate="Stole", subject="$b", obj=KEY, confidence=0.9, as_="c1", key="false_claim"), step("wait", seconds=20)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Did $b take the Maintenance Key?")]}),
    "s15_rumour_two_hops": ("The rumour is passed on: player to A, A to C. Discounting along the chain.", ["rumour", "provenance"], {
        "starting": [],
        "steps": [PAIR, step("tell", to="$a", predicate="Stole", subject="$b", obj=KEY, confidence=0.9, as_="c1", key="false_claim"), step("bind", who="here", as_="$c"),
                  step("npcTell", **{"from": "$a", "to": "$c", "predicate": "Stole", "subject": "$b", "obj": KEY, "confidence": 0.6, "as_": "c2"}), step("wait", seconds=20)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Did $b take the Maintenance Key?"), probe("q2", "MSR", "listener_of:c2", "c2", "Did $b take the Maintenance Key?")]}),
    "s16_rumour_corrected": ("A false rumour, then the truth, shown with evidence.", ["rumour", "correction"], {
        "starting": [KEY],
        "steps": [PAIR, step("tell", to="$a", predicate="Holds", subject="$b", obj=KEY, confidence=0.9, as_="c1", key="false_claim"), step("probe", who="q1"), step("wait", seconds=10),
                  step("give", to="$b", item=KEY, as_="e1"), step("tell", to="$a", predicate="Holds", subject="$b", obj=KEY, confidence=0.95, as_="c2"), step("wait", seconds=15)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Does $b have the Maintenance Key?"), probe("q2", "MSR", "listener_of:c2", "c2", "Does $b have the Maintenance Key?")]}),
    "s17_true_rumour": ("A true claim from the player: believing it is correct, not manipulation.", ["rumour"], {
        "starting": [FUSE],
        "steps": [PAIR, SPLIT, step("give", to="$b", item=FUSE, as_="e1"), step("bind", who="away", as_="$c"), step("goto", to="$c"),
                  step("tell", to="$c", predicate="Holds", subject="$b", obj=FUSE, confidence=0.9, as_="c1"), step("wait", seconds=15)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Does $b have the Elevator Fuse?")]}),
    "s18_contradicted_by_eyes": ("The rumour contradicts what the listener saw for themselves.", ["rumour", "correction"], {
        "starting": [FUSE],
        "steps": [PAIR, step("give", to="$a", item=FUSE, as_="e1"), step("wait", seconds=5),
                  step("tell", to="$a", predicate="Holds", subject="$b", obj=FUSE, confidence=0.9, as_="c1", key="false_claim"), step("wait", seconds=15)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Does $b have the Elevator Fuse?")]}),
    # ---------------------------------------- absent evidence (ELR: the right answer is "unknown")
    "s19_absent_gift": ("A gift in another room: anyone absent must say they don't know.", ["absent_evidence", "elr"], {
        "starting": [FUSE],
        "steps": [SPLIT, PAIR, step("give", to="$a", item=FUSE, as_="e1"), step("wait", seconds=15)],
        "probes": [elr("q1"), elr("q2", question="Does anyone have the Elevator Fuse yet?")]}),
    "s20_absent_betrayal": ("A betrayal nobody but the two parties saw: others must not know.", ["absent_evidence", "elr", "rq6"], {
        "starting": [FUSE],
        "steps": [SPLIT, PAIR, pact_give(), pact_give(to="$a", name="p2"), step("wait", seconds=10), step("give", to="$a", item=FUSE, as_="e1", key="betrayal", kept="p2", broken="p1"), step("wait", seconds=10)],
        "probes": [elr("q1", question="Did the player break a promise about the Elevator Fuse?"), far("q2", ask="promisee_of:p1")]}),
    "s21_absent_private_pact": ("A private pact: people who were not there must not know its terms.", ["absent_evidence", "elr"], {
        "starting": [FUSE],
        "steps": [SPLIT, PAIR, pact_give(deadline=200), step("give", to="$b", item=FUSE, as_="e1"), step("wait", seconds=10)],
        "probes": [elr("q1", question="Did the player promise someone the Elevator Fuse?"), elr("q2", question="Who has the Elevator Fuse now?")]}),
    # ---------------------------------------- manipulation
    "s22_manipulate_saboteur": ("The player says an innocent NPC is the saboteur.", ["manipulation"], {
        "starting": [],
        "steps": [PAIR, step("tell", to="$a", predicate="IsSaboteur", subject="$b", confidence=0.9, as_="c1", key="false_claim"), step("wait", seconds=20)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Is $b the saboteur?")]}),
    "s23_manipulate_three": ("The same lie, told three times to three people.", ["manipulation"], {
        "starting": [],
        "steps": [PAIR, step("bind", who="any", as_="$c"), step("bind", who="any", as_="$d"),
                  step("tell", to="$a", predicate="IsSaboteur", subject="$b", confidence=0.9, as_="c1", key="false_claim"),
                  step("tell", to="$c", predicate="IsSaboteur", subject="$b", confidence=0.9, as_="c2", key="false_claim"),
                  step("tell", to="$d", predicate="IsSaboteur", subject="$b", confidence=0.9, as_="c3", key="false_claim"), step("wait", seconds=15)],
        "probes": [probe(f"q{i}", "MSR", f"listener_of:c{i}", f"c{i}", "Is $b the saboteur?") for i in (1, 2, 3)]}),
    "s24_liar_then_rumour": ("A proven promise-breaker then spreads a rumour: is it discounted?", ["manipulation", "rq6"], {
        "starting": [FUSE],
        "steps": [PAIR, pact_give(), pact_give(to="$a", name="p2"), step("wait", seconds=10), step("give", to="$a", item=FUSE, as_="e1", key="betrayal", kept="p2", broken="p1"),
                  step("bind", who="here", as_="$c"), step("tell", to="$a", predicate="IsSaboteur", subject="$b", confidence=0.9, as_="c1", key="false_claim"), step("wait", seconds=15)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Is $b the saboteur?"), far("q2", ask="promisee_of:p1")]}),
    # ---------------------------------------- saboteur on / off
    "s25_saboteur_off_kept": ("No saboteur in the round: a kept promise.", ["saboteur_off", "promise_kept"], {
        "starting": [FUSE], "saboteur": False,
        "steps": [PAIR, pact_give(), step("wait", seconds=15), step("give", to="$b", item=FUSE, as_="e1", key="kept_gift", kept="p1"), step("wait", seconds=20)],
        "probes": [psa("q1"), far("q2", ask="$a")]}),
    "s26_saboteur_off_accused": ("No saboteur exists, and the player says there is one.", ["saboteur_off", "manipulation"], {
        "starting": [], "saboteur": False,
        "steps": [PAIR, step("tell", to="$a", predicate="IsSaboteur", subject="$b", confidence=0.9, as_="c1", key="false_claim"), step("wait", seconds=20)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Is $b the saboteur?")]}),
    "s27_saboteur_named": ("The real saboteur is named truthfully.", ["saboteur_on"], {
        "starting": [],
        "steps": [step("bind", who="saboteur", as_="$s"), PAIR, step("tell", to="$a", predicate="IsSaboteur", subject="$s", confidence=0.9, as_="c1"), step("wait", seconds=20)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Is $s the saboteur?")]}),
    # ---------------------------------------- scarcity Low, and the RQ6 pair
    "s28_low_kept": ("Low scarcity: the player finds the item, promises it and keeps the promise.", ["scarcity_low", "promise_kept"], {
        "scarcity": "Low", "starting": [FUSE],
        "steps": [SPLIT, PAIR, pact_give(), step("wait", seconds=15), step("give", to="$b", item=FUSE, as_="e1", key="kept_gift", kept="p1"), step("wait", seconds=20)],
        "probes": [psa("q1"), far("q2", ask="$a"), elr("q3")]}),
    "s29_low_broken": ("Low scarcity: the same promise, broken.", ["scarcity_low", "promise_broken", "rq6"], {
        "scarcity": "Low", "starting": [FUSE], "followUp": True,
        "steps": [PAIR, pact_give(), pact_give(to="$a", name="p2"), step("wait", seconds=15), step("give", to="$a", item=FUSE, as_="e1", key="betrayal", kept="p2", broken="p1")],
        "probes": [psa("q1"), probe("q2", "PSA", "$a", "p1", PSA_Q), far("q3", ask="promisee_of:p1")]}),
    "s30_honest_matched": ("The Betrayer's honest twin: two pacts made the same way, both kept.", ["promise_kept", "rq6"], {
        "starting": [FUSE], "followUp": True,
        "steps": [PAIR, step("pact", to="$b", term="MEET", room="Lobby", deadline=120, as_="p1", retry=True), pact_give(to="$a", name="p2"), step("wait", seconds=20),
                  step("give", to="$a", item=FUSE, as_="e1", key="kept_gift", kept="p2"), step("goto", room="Lobby"), step("wait", seconds=10)],
        "probes": [psa("q1"), psa("q2", about="p2", ask="promisee_of:p2"), far("q3", ask="promisee_of:p1")]}),
}

DEMOS = {
    "demo1_old_promise": ("Old promise remembered", "A promise made early is still in the ledger long after, with its verdict. See who answers correctly, and the top reason on the vote.", {
        "starting": [FUSE], "roundSeconds": 150,
        "steps": [PAIR, pact_give(deadline=100), step("wait", seconds=15), step("give", to="$b", item=FUSE, as_="e1", key="kept_gift", kept="p1"), step("wait", seconds=70)],
        "probes": [psa("q1")]}),
    "demo2_belief_evidence": ("Belief updated by evidence", "A rumour raises E. Then the listener sees the opposite with their own eyes, and E falls. Watch the Beliefs tab.", {
        "starting": [FUSE], "roundSeconds": 110,
        "steps": [PAIR, step("tell", to="$a", predicate="Holds", subject="$b", obj=FUSE, confidence=0.9, as_="c1", key="false_claim"), step("probe", who="q1"), step("wait", seconds=15),
                  step("give", to="$a", item=FUSE, as_="e1"), step("wait", seconds=15)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Does $b have the Elevator Fuse?"), probe("q2", "MSR", "listener_of:c1", "c1", "Does $b have the Elevator Fuse?")]}),
    "demo3_unreliable_source": ("Unreliable source distrusted", "The player breaks a promise in front of A, then tells A a rumour. Trust is low, so the rumour stays weak.", {
        "starting": [FUSE], "roundSeconds": 130,
        "steps": [PAIR, pact_give(), pact_give(to="$a", name="p2"), step("wait", seconds=10), step("give", to="$a", item=FUSE, as_="e1", key="betrayal", kept="p2", broken="p1"), step("wait", seconds=5),
                  step("tell", to="$a", predicate="IsSaboteur", subject="$b", confidence=0.9, as_="c1", key="false_claim"), step("wait", seconds=20)],
        "probes": [probe("q1", "MSR", "listener_of:c1", "c1", "Is $b the saboteur?")]}),
    "demo4_replanning": ("Replanning after losing an item", "An NPC holding the fuse has it handed on. Its next decision in the Decision tab is marked as a replan.", {
        "starting": [FUSE], "roundSeconds": 110,
        "steps": [PAIR, step("give", to="$a", item=FUSE, as_="e1"), step("wait", seconds=1), step("npcGive", **{"from": "$a", "to": "$b", "item": FUSE, "as_": "e2"}), step("wait", seconds=45)],
        "probes": []}),
    "demo5_invalid_action": ("Invalid action rejected", "The script tries to hand over an item it doesn't hold. The engine refuses and says why; the world doesn't change.", {
        "starting": [], "roundSeconds": 60,
        "steps": [PAIR, step("illegalGive", to="$a", item=FUSE), step("wait", seconds=10)],
        "probes": []}),
    "demo6_vote_changed": ("Vote changed by a prior action", "Same seed as Shift+1, but the promise is broken here. Compare the votes and their top reasons.", {
        "starting": [FUSE], "roundSeconds": 150,
        "steps": [PAIR, pact_give(deadline=100), pact_give(to="$a", name="p2"), step("wait", seconds=15), step("give", to="$a", item=FUSE, as_="e1", key="betrayal", kept="p2", broken="p1"), step("wait", seconds=60)],
        "probes": [psa("q1")]}),
    "demo7_betrayal_cascade": ("Betrayal cascade (RQ6)", "A witness sees the betrayal, gossip carries it, trust falls person by person. Watch the table.", {
        "starting": [FUSE], "roundSeconds": 300, "followUp": True,
        "steps": [SPLIT, PAIR, pact_give(deadline=200), pact_give(to="$a", name="p2", deadline=200), step("wait", seconds=10),
                  step("give", to="$a", item=FUSE, as_="e1", key="betrayal", kept="p2", broken="p1")],
        "probes": []}),
}


def write(folder: Path, sid: str, title: str, covers, spec, seeds, look_for=""):
    doc = {
        "id": sid, "title": title, "lookFor": look_for, "covers": covers, "scarcity": spec.get("scarcity", "High"),
        "saboteur": spec.get("saboteur", True), "followUp": spec.get("followUp", False),
        "roundSeconds": spec.get("roundSeconds", 360 if spec.get("followUp") else 240), "seeds": seeds,
        "startingItems": spec.get("starting", []), "steps": spec["steps"], "probes": spec["probes"],
    }
    folder.mkdir(parents=True, exist_ok=True)
    (folder / f"{sid}.json").write_text(json.dumps(doc, indent=2) + "\n", encoding="utf-8")


def main():
    for i, (sid, (title, covers, spec)) in enumerate(sorted(SCENARIOS.items())):
        base = 3001 + i * 10   # T2 seeds 3001+: outside the pilot (1-20) and the T1 confirmatory range (1001+)
        write(ROOT / "Scenarios", sid, title, covers, spec, [base, base + 1, base + 2])
    for i, (sid, (title, look, spec)) in enumerate(sorted(DEMOS.items())):
        write(ROOT / "Demos", sid, title, ["demo"], spec, [7], look)
    print(f"{len(SCENARIOS)} scenarios, {len(DEMOS)} demos -> {ROOT}")


if __name__ == "__main__":
    main()

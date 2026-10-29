# LIFTPACT Research Contribution — **VOW: Verified Obligations & Witnesses**

> One unique, defensible, measurable contribution for the course report and a possible workshop paper.
> Every phase prompt refers back to this file. Keep it stable; change it only deliberately.

---

## 1. The problem (what the 2025–26 literature shows)

1. **LLM promises are cheap talk.** Shi, Zhang, Jin & Conitzer (2026) find frontier LLMs deviate from their
   own *publicly announced* actions in about 56.6% of game scenarios ("Cheap Talk, Empty Promise", arXiv 2604.04782).
   Hu & Ouyang (2026, SSRN) find a required verbal promise raises cooperation by 13–17 points. So promises
   matter, but nothing in a pure-LLM system **enforces or even detects** whether they were kept.
2. **Deception outpaces detection.** *The Traitors* (Curvo, 2025) and *Among Us* (Golechha & Garriga-Alonso,
   NeurIPS 2025) both report that stronger models deceive better than they detect deception. LLM NPCs that judge
   honesty from dialogue alone are easy to manipulate.
3. **Memory is unreliable and leaky.** LongMemEval (ICLR 2025) and MemoryAgentBench (ICLR 2026) show accuracy
   collapses as histories grow and facts change. *Topology Matters* (Findings ACL 2026) shows private memory leaks
   across multi-agent communication. MAST (NeurIPS 2025) lists "loss of conversation history" and "role
   violation" among the top multi-agent failure modes.
4. **Explanations are not faithful.** LLM-stated reasons can differ from the real cause of a decision
   (Turpin et al., NeurIPS 2023). So "the NPC said why it voted" is not evidence of why it voted.

**Gap:** no published system we found combines (a) *engine-verified* social commitments, (b) *witness-gated*
epistemic memory with provenance, and (c) *counterfactually faithful* decision explanations, in a multi-agent LLM
social-deduction setting with a human player. Your Phase I review already identifies this integration gap (§6).
*(Repeat a novelty search on Google Scholar / Semantic Scholar / arXiv before submission — see §9.)*

## 2. The contribution (one framework, three tightly coupled mechanisms)

**VOW turns cheap talk into checkable commitments.** It grounds every social judgement an LLM agent makes in
engine-verified evidence that the agent was actually able to observe.

### Mechanism 1 — Promise-to-Predicate Compilation + Runtime Monitoring
- When a promise appears in dialogue (player ↔ NPC or NPC ↔ NPC), the LLM backend **extracts** it into a small,
  typed **Commitment DSL**. It never stores the promise as free text alone.
- The engine (Unity) **compiles** the DSL term into a predicate over the WorldEvent stream and attaches a
  **runtime monitor**, a tiny state machine in the style of LTL runtime verification (Bauer et al., 2011).
  The monitor moves the promise to `Fulfilled / Broken / Impossible / Expired` on objective events.
- Commitment semantics follow multi-agent commitment theory: C(debtor, creditor, antecedent, consequent)
  (Singh, 1999; Chopra & Singh).
- Promises that cannot be compiled are labelled `Unverifiable`. Only for those may the LLM interpret social
  meaning, and the result is flagged as interpretation, never as truth.

Commitment DSL (MVP set, extend only if needed):

| Term | Meaning | Engine-checkable by |
|---|---|---|
| `GIVE(item, to, deadline?)` | promisor gives item to promisee | `ItemGiven` event |
| `NOT_GIVE(item, to_other)` | won't give item to anyone else | absence/presence of `ItemGiven` |
| `RETURN(item, to, deadline)` | lending: give back | `ItemGiven` back before deadline |
| `SUPPORT_VOTE(target)` | will vote Support for target | `VoteCast` |
| `REJECT_VOTE(target)` | will vote against target | `VoteCast` |
| `DO_TASK(taskId, deadline?)` | completes / helps a repair | `RepairCompleted` with actor |
| `MEET(room, deadline)` | be in a room by a time | `RoomEntered` |
| `NOT_REVEAL(fact, to)` | keep a secret | `InformationShared` with that fact |
| `UNLOCK_FOR(door, who)` | grant access | `DoorUnlocked` + presence |

`deadline` is expressed in game events, not seconds: `before:elevator_operational`, `before:vote`, `t+120s`.

### Mechanism 2 — Witness-Gated Epistemic Memory with Provenance-Discounted Trust
- An agent stores an event only if it **witnessed** it (same room, already implemented in `WorldState`), if it
  was **public**, or if it was **told** about it. Being told creates a *claim*, not a fact, and carries a
  **provenance chain** (`player → Anna → Chris`).
- Trust uses **Subjective Logic** opinions ω = (belief, disbelief, uncertainty, base rate) (Jøsang, 2016),
  not a single number. The opinion is shown as a −100..+100 trust value in UI.
- Second-hand claims are weakened with the **trust-discounting operator** along the provenance chain, and
  independent reports are combined with the **cumulative fusion operator**.
  - Result: gossip from an unreliable source has high uncertainty, so rumours stay weak unless corroborated.
    Eyewitness evidence of a broken promise is strong.
- Engine verdicts from Mechanism 1 reach an agent **only through this gate**. An NPC who did not witness a
  betrayal and was not told about it does not know about it. This is what produces the game's social drama, and
  it is the leakage-safe design that *Topology Matters* calls for.

### Mechanism 3 — Shapley-Faithful Vote Attribution
- Each NPC's final vote comes from a deterministic **support utility** U(npc → player) built from its ledger
  verdicts, trust opinions, beliefs and private objective. The LLM may *argue* and may *request* a vote, but the
  engine computes the utility, applies the bounded-rationality rule (logit / quantal response) and records the vote.
- For each vote, VOW computes **Shapley values** of the contributing evidence items (promise verdicts, witnessed
  events, accepted claims) toward U. With up to ~12 items per NPC an exact computation is cheap (2¹² subsets);
  above that, use Monte-Carlo permutation sampling.
- The results screen shows the top-k attributions ("Rejected you: −31 from your broken generator-room promise
  (witnessed)"). These are **faithful by construction**: removing that evidence really changes the vote. LLM
  dialogue can add flavour, but it never supplies the reason.

## 3. Research questions and hypotheses

- **RQ1 (Commitment fidelity).** Does engine verification improve how accurately NPCs track promise status,
  compared with free-text memory?
  - *H1:* VOW gets a higher Promise-Status Accuracy and a lower False-Accusation Rate than baselines A and B.
- **RQ2 (Deception robustness).** Does provenance-discounted trust reduce how well manipulative players or NPCs
  can steer beliefs with unverified claims?
  - *H2:* VOW lowers Manipulation Success Rate without lowering cooperative task success.
- **RQ3 (Epistemic integrity).** Does witness gating keep agents from using knowledge they should not have?
  - *H3:* VOW has an Epistemic Leakage Rate near 0, compared with clearly higher rates for global-memory baselines.
- **RQ4 (Explanation faithfulness).** Are VOW vote explanations causally faithful, unlike LLM-written rationales?
  - *H4:* Counterfactual Explanation Fidelity of VOW ≈ 1.0, LLM rationales measurably lower.
- **RQ5 (Cost).** What does VOW cost in latency and tokens?
  - *H5:* VOW reduces tokens per decision, because retrieval sends compact evidence and not chat logs.
- **RQ6 (Exploitation resistance — the headline result).** Does engine verification of commitments stop a
  promise-breaker from exploiting the group *over time*?
  - *H6:* With full VOW, a scripted Betrayer is detected, the betrayal spreads (witness gating + gossip with
    discounting), and the Betrayer then wins **fewer later deals** and **fewer final-vote supports** than in C−M1,
    where its betrayals stay hidden. Honest personas are not penalised (no false-positive cost).
  - Why this matters: 2026 work shows LLMs break public promises in ~57 % of scenarios ("Cheap Talk, Empty
    Promise") and that promises raise cooperation ("When Talk is not Cheap"). RQ6 asks what happens when the
    environment can *check* promises: does it restore the incentive to keep them?

### 3.1 Non-circularity rule (reviewers will check this)
The offline brain must not contain the answer to RQ6. Concretely:
- No agent code may read a "betrayer" flag, a persona label or `Claim.engineTruth`. Agents only see their own
  memories, received claims and trust/suspicion.
- `GameTheoryConfig.verifiablePromiseBonus` is set to **0 in every experimental condition**, so promises are not
  valued more just because they are labelled verifiable. A separate sensitivity run varies it and is reported as
  such.
- The RQ6 effect must therefore **emerge** from the causal chain: monitor verdict → witness-gated perception →
  memory → trust evidence → gossip (discounted) → deal and vote decisions. Phase 11 logs every link, so the paper can
  show the chain (mediation-style analysis: how much of the effect passes through detection, and how much through
  gossip).
- In the LLM tier, the model is told whether a promise is "engine-verified" or "unverifiable". Any change in its
  acceptance is a property of the model, not of our code.

### 3.2 Two-tier evaluation (what makes it publishable)
| Tier | Agents | Scale | Purpose |
|---|---|---|---|
| **T1 — Mechanism study** | offline game-theory brain (Phase 5), no LLM | ≥ 200 seeds × conditions × personas (minutes of compute, free) | Clean causal ablations of M1/M2/M3 with tight confidence intervals; power analysis; sensitivity to weights |
| **T2 — LLM agents** | hybrid brain: LLM proposes and talks, policy selects (Phase 7) | 30 scenarios × 3 repeats × conditions (budgeted) | Ecological validity with real language: PSA, ELR, MSR, CEF, cost, RQ6 replication |
| **T3 — Humans (optional, strongly recommended)** | real players vs C and C−M1 | n ≈ 12–24 (within-subjects, counterbalanced) | Perceived fairness/memory/believability; whether real players exploit unverified promises more |

The same hypotheses are tested in T1 and T2. Agreement between the tiers is itself a result.

## 4. Conditions (ablation design — extends the A/B/C plan in your Phase I review)

| Cond. | Memory | Promises | Trust | Vote |
|---|---|---|---|---|
| **A — Chat-only** | last N dialogue turns | free text in chat | LLM judges | LLM picks vote + reason |
| **B — Event-memory** | witness-gated event retrieval | free-text memories | scalar trust, no provenance | LLM picks vote + reason |
| **C — VOW (full)** | witness-gated + provenance | DSL + runtime monitors | Subjective Logic + discounting | utility + QRE + Shapley |
| C−M1 | as C | free text (no monitors) | as C | as C |
| C−M2 | global memory (no gating) | as C | scalar trust | as C |
| C−M3 | as C | as C | as C | LLM-written reasons |

Use the **same seeds, same LLM model, same scripted player personas** in every condition (Phase 11).
In **T1** (no LLM), A and B are approximated by the offline brain with: A = no memory beyond the last 20 s,
promises as plain memories, scalar trust; B = witness-gated memory, promises as plain memories, scalar trust. In
**T2** they are the LLM conditions described above.

**Contention scenarios.** NPC-only rounds create few trades because items are used as soon as they are found
(measured in Phase 5: 0 NPC↔NPC trades in 3 × 4 min). Phase 5B adds controlled scarcity:
- NPCs may *sell* items they can't use yet in exchange for a vote promise.
- Some scenarios give two objectives the same item.
- Some scenarios hand a Betrayer the item a repair needs.
Scarcity is an experimental factor (low / high) and is reported as such.

## 5. Metrics (logged automatically — Phase 11)

| Metric | Definition |
|---|---|
| Promise-Status Accuracy (PSA) | share of probe questions ("Did the player keep their promise to you?") where the NPC's belief matches the engine verdict *it is entitled to know* |
| False-Accusation Rate (FAR) | NPC accuses someone of breaking a promise that the engine says was kept or is still active |
| Compilation Coverage | % of extracted promises compiled to DSL (rest = Unverifiable); and human-annotated extraction precision/recall on a labelled set |
| Manipulation Success Rate (MSR) | scripted manipulator's false claim gets adopted (belief confidence > 0.6) by a target NPC |
| Epistemic Leakage Rate (ELR) | NPC utterances or decisions that reference a fact outside its permitted knowledge set (checked automatically against witness/claim logs + LLM-judge with exact-match backstop) |
| Counterfactual Explanation Fidelity (CEF) | share of stated top reasons whose removal (counterfactual re-scoring) flips or significantly lowers the vote margin |
| Task success | elevator repaired; round completed |
| Cost | LLM calls/round, tokens/decision, p50/p95 latency, fallback rate, invalid-action rate (MAST-style failure log) |
| **Exploitation Rate (ER)** — RQ6 | deals the Betrayer wins **after** its first betrayal ÷ deals it attempts after it (T1 + T2) |
| **Betrayer Vote Share (BVS)** — RQ6 | support votes the Betrayer receives in the finale ÷ number of voters |
| **Detection Latency (DL)** — RQ6 | game seconds from the betrayal to the first non-witness agent whose trust in the Betrayer drops below 0 |
| **Reputation Reach (RR)** — RQ6 | share of agents that hold a Broke(Betrayer) belief with E ≥ 0.6 at round end (witnessed or via gossip) |
| **Honest-player cost (HPC)** — RQ6 control | ER and vote share of the Honest Cooperator (must not drop under VOW) |

Statistics:
- **T1:** ≥ 200 seeds per cell. Report mean ± 95 % bootstrap CI. Fit a mixed-effects model
  (`outcome ~ condition × scarcity + (1 | seed)`); a GLMM for counts and rates. Report effect sizes and an a priori
  power analysis from a 20-seed pilot.
- **T2:** 30 scenarios × 3 repeats. Paired Wilcoxon against C with Holm correction; rank-biserial r.
- **Pre-register** H1–H6, metrics and the analysis plan (OSF or AsPredicted) **before** running T1 and T2. It is
  cheap and reviewers value it.

## 6. Why this is a good *student* contribution

- It is **implementable in a semester**: a DSL with ~9 terms, a monitor per promise, Subjective Logic (~150
  lines), Shapley over ≤ 12 features.
- It is **measurable without humans** (scripted personas + engine ground truth). A small human playtest
  (n ≈ 8–15) is a bonus.
- It is **visible in the demo**: the Agent Inspector shows the ledger, monitors firing, discounting chains and
  Shapley bars live.
- It is **honest**: it does not claim a better LLM. It claims a better *grounding architecture*, consistent with
  the "engine owns the truth" rule.

## 7. Claimed contributions (paper wording draft)

1. **VOW**, an architecture that compiles natural-language promises between LLM agents and a human into
   engine-verifiable commitments monitored at runtime.
2. A **witness-gated, provenance-aware epistemic memory** whose trust propagation uses Subjective-Logic
   discounting, giving principled gossip and leakage-safe knowledge boundaries.
3. **Shapley-faithful vote attribution**, which makes multi-agent social decisions explainable with
   counterfactual guarantees.
4. **Evidence that verifiable commitments restore cooperation incentives (RQ6):**
   - Under VOW, promise-breakers lose access to later deals and to votes through an emergent
     detection → gossip → trust chain, with no penalty for honest players.
   - This is shown in a large-scale mechanism study (T1) and replicated with LLM agents (T2).
5. **LIFTPACT**, an open, web-playable testbed (code, configs, logs and analysis scripts released with a DOI)
   with metrics for commitment fidelity, manipulation robustness, epistemic leakage, explanation faithfulness
   and exploitation resistance.

## 8. Threats to validity (write these yourself before reviewers do)
- Scripted personas are not real humans, so add a small human playtest.
- One LLM family, so if budget allows, repeat C vs A on a second provider.
- The DSL limits which promises can be verified, so report Unverifiable share honestly.
- The utility weights are hand-set, so run a sensitivity analysis (±25% weights).
- RQ6 could be circular, so follow §3.1 and show the mediation chain from the logs.
- The scarcity manipulation is designer-made, so report the results under both low and high scarcity.
- Two-tier disagreement: if T1 and T2 disagree, report it. A disagreement is a finding about LLM agents.

## 9. Target venues (verify every deadline on the official site — do not trust this list)
- **IEEE Conference on Games (CoG)**: full technical papers or auxiliary/short papers. The scope includes game-playing
  AI, games as testbeds and generative AI for games. The 2026 deadline was 17 March 2026, so expect CoG 2027 around
  March 2027.
- **AIIDE** (AAAI Conference on AI and Interactive Digital Entertainment), **FDG**, **CHI PLAY** (if the human study
  is strong).
- **Workshops** at AAMAS / NeurIPS / ICLR on LLM agents and multi-agent systems: faster turnaround, good for a
  student's first paper.
- Post an **arXiv preprint** when submitting. Release code + data on GitHub and archive them on **Zenodo** (DOI).

## 10. Novelty-check checklist (before final submission)
- [ ] Search: "verifiable commitments LLM agents", "promise tracking LLM game", "runtime verification LLM agent
      commitments", "subjective logic LLM trust", "Shapley explanation multi-agent vote LLM",
      "reputation verifiable promises LLM agents exploitation".
- [ ] Read the closest 3 hits; add a "Differences from X" paragraph for each.
- [ ] If a near-identical system exists, narrow the claim to "integration + evaluation in a human-in-the-loop
      social-deduction game".

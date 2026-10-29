# Literature Map — Papers → Techniques → Where they appear in LIFTPACT

Legend: 📄 = in your Phase I review (venue already checked by you) · ✅ = venue/ID confirmed by web search on
2026-10-18 · ⚠️ = preprint/SSRN, so cite as a preprint and re-check the venue before submission · 📘 = classic
foundational reference.

**Rule:** before submitting anything, open each source and check authors, year, venue and numbers yourself.
Do not quote numbers from this table without checking the paper.

---

## A. Social reasoning, deception, hidden-role games

| Paper | Key idea we reuse | LIFTPACT use | Phase |
|---|---|---|---|
| 📄 SOTOPIA — Zhou et al., ICLR 2024 | Private social goals; goal-completion evaluation | Each NPC has a private objective; score goal completion per NPC | 1, 11 |
| 📄 Xu et al., *Language Agents with RL for Strategic Play in Werewolf*, ICML 2024 | LLM **generates candidate actions**, a separate policy **selects** | LLM proposes ≤ 3 candidates; utility + quantal-response selector picks | 5, 7 |
| 📄 Wu et al., *Deciphering Digital Detectives*, Findings ACL 2024 | Retrieval + self-verification of clues (ThinkThrice) | Evidence check before belief update; claim-vs-evidence consistency | 3 |
| ✅ Curvo, *The Traitors: Deception and Trust in Multi-Agent LM Simulations*, arXiv 2505.12923 (2025; NeurIPS 2025 workshop) | Deceivers vs detectors; trust dynamics; deception-success metrics | Saboteur role; Manipulation Success Rate metric; deception ≠ detection motivation | 7, 11 |
| ✅ Golechha & Garriga-Alonso, *Among Us: A Sandbox for Measuring and Detecting Agentic Deception*, NeurIPS 2025 | Open-ended long-term deception emerges from objectives | Saboteur design that stays believable; deception logging | 7 |
| ✅ Light et al., *Strategist: Bi-Level Tree Search*, ICLR 2025 | LLM writes high-level strategy, search refines low-level actions (Avalon) | Agent "strategy note" (plan) updated at reflection points; deterministic low-level execution | 7 |
| ✅ Cross et al., *Hypothetical Minds: Scaffolding Theory of Mind*, ICLR 2025 | Agents keep **hypotheses about other agents' strategies** and score them by prediction accuracy | `OpponentModel`: per-character hypotheses ("player is a betrayer") with running accuracy | 3, 7 |

## B. Memory

| Paper | Key idea | LIFTPACT use | Phase |
|---|---|---|---|
| 📘 Park et al., *Generative Agents*, UIST 2023 | Retrieval = recency + importance + relevance; reflection | Base of the deterministic retrieval score; reflection at meaningful moments | 2 |
| 📄 Wu et al., *LongMemEval*, ICLR 2025 | Indexing → retrieval → reading; time-aware facts; abstention | Time-stamped facts; "I don't know" abstention when no supporting memory | 2, 11 |
| 📄 Hu, Wang & McAuley, *MemoryAgentBench*, ICLR 2026 | Incremental updates; conflict resolution / fact consolidation | Superseding memories (item changed owner, promise cancelled, rumour disproved) | 2, 3 |
| 📄 Yu et al., *AgeMem (Agentic Memory)*, ACL 2026 | Memory ops as tools (store/retrieve/update/summarize) | Engine-side memory ops; no RL training (out of scope) | 2 |
| ✅ Xu et al., *A-Mem: Agentic Memory for LLM Agents*, NeurIPS 2025 | Zettelkasten notes: keywords/tags + links between memories | Each memory has tags + `linkedMemoryIds` (promise ↔ evidence ↔ accusation) | 2 |
| ✅ Zhang et al., *G-Memory: Hierarchical Memory for Multi-Agent Systems*, NeurIPS 2025 | Insight / query / interaction tiers | Three tiers: raw events → episodic memories → insights ("Player keeps deals") | 2 |
| ⚠️ Chhikara et al., *Mem0*, arXiv 2504.19413 (2025) | Extract → consolidate (ADD/UPDATE/DELETE/NOOP) | Consolidation step when new memory conflicts with old | 2 |

## C. Multi-agent reliability, security, leakage

| Paper | Key idea | LIFTPACT use | Phase |
|---|---|---|---|
| 📄 Zhu et al., *MultiAgentBench (MARBLE)*, ACL 2025 | Milestone-based coordination metrics | Repair milestones + "deals made" as coordination KPIs | 11 |
| 📄 Liu et al., *Topology Matters: Memory Leakage in Multi-Agent LLMs*, Findings ACL 2026 | Denser communication → more leakage | Witness gating + explicit share actions; Epistemic Leakage Rate | 2, 3, 11 |
| 📄 Debenedetti et al., *AgentDojo*, NeurIPS 2024 | Treat tool output / text as untrusted data | Player dialogue cannot issue commands; server-side tool whitelist; injection test scenarios | 6, 11 |
| 📄 Cemri et al., *Why Do Multi-Agent LLM Systems Fail? (MAST)*, NeurIPS 2025 | 14 failure modes, 3 categories | Failure log taxonomy (invalid action, loop, role violation, history loss) | 6, 11 |
| 📘 Turpin et al., *Language Models Don't Always Say What They Think*, NeurIPS 2023 | Unfaithful stated reasoning | Why VOW computes explanations instead of trusting LLM reasons | 8, 13 |

## D. Game theory with LLM agents

| Paper | Key idea | LIFTPACT use | Phase |
|---|---|---|---|
| ✅ Akata et al., *Playing repeated games with large language models*, Nature Human Behaviour 9 (2025) | LLMs good at self-interested games, poor at coordination; "social chain-of-thought" helps | Prompt asks NPC to consider the other's perspective before deals ("social CoT" kept internal; only summary stored) | 6, 7 |
| ✅ Huang et al., *Competing LLMs in Multi-Agent Gaming Environments (GAMA-Bench)*, ICLR 2025 | Robustness of LLM play across 8 classic games | Motivates deterministic fallback + stable utility layer | 5 |
| ✅ Xie et al., *Can LLM Agents Simulate Human Trust Behavior?*, NeurIPS 2024 | Trust Game behaviour of LLM agents | Item-lending mechanic modelled as a Trust Game | 7 |
| ⚠️ Shi, Zhang, Jin & Conitzer, *Cheap Talk, Empty Promise*, arXiv 2604.04782 (2026) | Frontier LLMs break ~56.6% of public promises | Core motivation for VOW verification | 4, 13 |
| ⚠️ Hu & Ouyang, *When Talk is not Cheap*, SSRN (2026) | Required promises raise cooperation 13–17 pts | Motivation: promises as a first-class mechanic | 4, 13 |
| ⚠️ Lorè, Zhu & Heydari, *Cheap Talk Stabilizes Strategic Interaction in LLM Agents*, arXiv 2609.16270 (2026) | Pre-play communication → more persistent policies | Pre-vote "pitch" phase | 8 |
| ⚠️ *When Agents Lie: Premeditation, Persistence, and Exploitation in Repeated Games*, arXiv 2607.05132 (2026) | Separates private intent / public announcement / action | Inspector shows **intent vs announcement vs action** for each NPC | 6, 7 |
| ⚠️ *Coalition Formation in LLM Agent Networks (LCFG)*, arXiv 2604.14386 (2026) | Hedonic coalition games; Nash-stable partitions | Escape-seat alliances as a hedonic game; stability check in finale | 7, 8 |
| ⚠️ *Game-Theoretic Lens on LLM-based Multi-Agent Systems* (survey), arXiv 2601.15047 (2026) | Survey | Related-work framing | 13 |
| 📘 Piatti et al., *Cooperate or Collapse (GovSim)*, NeurIPS 2024 | Sustainability of cooperation in LLM societies | Public-goods framing of shared repairs | 7 |
| 📘 Abdelnabi et al., *LLM-Stakeholders Interactive Negotiation*, NeurIPS 2024 D&B | Multi-party scorable negotiation | Deal offers with explicit utilities | 7 |

## E. Classic theory used directly in code

| Reference | Used for |
|---|---|
| 📘 Nash (1950) bargaining solution | Deal acceptance: accept if both gain over the disagreement point; counter-offer maximises the Nash product |
| 📘 Shapley (1953) value | Mechanism 3 vote attribution; coalition contribution |
| 📘 Banzhaf (1965) power index | Inspector "pivotal voter" display in the final vote |
| 📘 Berg, Dickhaut & McCabe (1995) Trust Game | Item lending / returning |
| 📘 Crawford & Sobel (1982) cheap talk; Schelling (1960) commitment | Why unverifiable promises get low weight; verified ones act as credible commitments |
| 📘 Harsanyi (1967–68) Bayesian games | Hidden saboteur role; posterior over "who is the saboteur" |
| 📘 McKelvey & Palfrey (1995) Quantal Response Equilibrium | Bounded-rational action/vote choice: P(a) ∝ exp(λ·U(a)), λ per personality |
| 📘 Nowak & Sigmund (2005) indirect reciprocity / image scoring | Reputation spreads via gossip; helping raises image score |
| 📘 Jøsang (2016) *Subjective Logic* | Trust opinions, discounting, fusion (Mechanism 2) |
| 📘 Singh (1999) commitments in MAS; Chopra & Singh | Commitment lifecycle semantics (Mechanism 1) |
| 📘 Bauer, Leucker & Schallhart (2011) runtime verification for LTL | Promise monitors (Mechanism 1) |
| 📘 Bogomolnaia & Jackson (2002) hedonic games | Coalition stability check |

## Sources confirmed this session
- [The Traitors (arXiv 2505.12923)](https://arxiv.org/abs/2505.12923v1) · [NeurIPS 2025 workshop page](https://neurips.cc/virtual/2025/128077)
- [A-Mem, NeurIPS 2025](https://proceedings.neurips.cc/paper_files/paper/2025/hash/19909c36f51abc4856b4560aff3d36d6-Abstract-Conference.html)
- [Among Us, NeurIPS 2025](https://papers.nips.cc/paper_files/paper/2025/hash/105c4de1195135fae4974aa8c5e27bbf-Abstract-Conference.html)
- [Hypothetical Minds, ICLR 2025](https://proceedings.iclr.cc/paper_files/paper/2025/hash/12f483f624b378f9f3058d8ecd3c7ff5-Abstract-Conference.html)
- [G-Memory, NeurIPS 2025](https://papers.neurips.cc/paper_files/paper/2025/hash/136a45cd9b841bf785625709a19c6508-Abstract-Conference.html)
- [Akata et al., Nature Human Behaviour 2025](https://www.ncbi.nlm.nih.gov/pmc/articles/PMC12283376/)
- [GAMA-Bench, ICLR 2025](https://proceedings.iclr.cc/paper_files/paper/2025/hash/a46adbe2f0ca0e16ef8857e188991ad7-Abstract-Conference.html)
- [Strategist, ICLR 2025](https://proceedings.iclr.cc/paper_files/paper/2025/hash/439dbffb7a044ee4b636babff57d4994-Abstract-Conference.html)
- [Mem0 (arXiv 2504.19413)](https://arxiv.org/abs/2504.19413v1)
- [Agent Trust, NeurIPS 2024](https://proceedings.neurips.cc/paper_files/paper/2024/hash/1cb57fcf7ff3f6d37eebae5becc9ea6d-Abstract.html)
- [Cheap Talk, Empty Promise (arXiv 2604.04782)](https://arxiv.org/abs/2604.04782)
- [When Talk is not Cheap (SSRN)](https://papers.ssrn.com/sol3/papers.cfm?abstract_id=6884058)
- [Cheap Talk Stabilizes Strategic Interaction (arXiv 2609.16270)](https://arxiv.org/abs/2609.16270)
- [When Agents Lie (arXiv 2607.05132)](https://arxiv.org/html/2607.05132)
- [Coalition Formation in LLM Agent Networks (arXiv 2604.14386)](https://arxiv.org/abs/2604.14386)
- [Game-Theoretic Lens survey (arXiv 2601.15047)](https://arxiv.org/pdf/2601.15047)
- [LLM-Stakeholders Interactive Negotiation, NeurIPS 2024 D&B](https://proceedings.neurips.cc/paper_files/paper/2024/file/984dd3db213db2d1454a163b65b84d08-Paper-Datasets_and_Benchmarks_Track.pdf)

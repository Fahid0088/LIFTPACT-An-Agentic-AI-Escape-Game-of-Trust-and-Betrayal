# PHASE 13 — Publishable Paper, Course Report & Demo Package

> `Read MasterPrompts/PHASE_13_Research_Paper_and_Demo.md and execute it.`

## 0. Session start
Read `01_RESEARCH_CONTRIBUTION_VOW.md` (contributions, RQ1–RQ6, §3.1 non-circularity, §8 threats, §9 venues),
`02_LITERATURE_MAP_2024_2026.md`, `results/` (CSVs, figures, MANIFEST, DEVIATIONS), `docs/` (screenshots, perf,
SUS, human study) and the Phase I literature review in `Litrature Review/`.

**Academic integrity:**
- No invented results, citations, page numbers or quotes. Every number traces to a CSV cell.
- Every reference is opened and checked; flag the ⚠️ preprints so the user can verify their venues.
- **The writing must be the user's.** Claude drafts outlines, structure, figure and table code and suggested
  paragraphs; the user rewrites them and follows the university's AI-assistance disclosure policy.

## 1. Goal
1. A submission-ready paper. Targets (check the CFPs):
   - IEEE **CoG 2027** full technical paper (8 pages) or auxiliary / short paper
   - **AIIDE**, **FDG**, or **CHI PLAY** if T3 is strong
   - a **NeurIPS / ICLR / AAMAS workshop** on LLM agents as a fast first venue
2. An arXiv preprint.
3. The course report.
4. A 5-minute demo and video.

## 2. Paper (LaTeX, Overleaf-compatible: `paper/`)
**Working title:** *Keeping Their Word: Engine-Verified Commitments Make LLM Social Agents Resistant to Exploitation*
(alternative: *VOW: Verified Obligations and Witnesses for Trustworthy LLM Social Agents*).

1. **Abstract** (≤ 200 words):
   - Problem: cheap-talk promises (~57 % broken), deception > detection, leaky memory, unfaithful explanations.
   - Solution: VOW (M1–M3).
   - Headline RQ6 result with numbers from the CSVs.
   - The testbed, and code + data with a DOI.
2. **Introduction:**
   - A logged betrayal cascade as the opening vignette, with Inspector screenshots.
   - The gap, then the 5 contributions (VOW §7).
3. **Related work** (4 short subsections, each ending "unlike X, we…"):
   - hidden-role / social LLM agents: SOTOPIA, Werewolf-RL, Traitors, Among Us, Strategist, Hypothetical Minds
   - agent memory: Generative Agents, LongMemEval, MemoryAgentBench, A-Mem, G-Memory, Mem0, AgeMem
   - multi-agent reliability and security: MAST, AgentDojo, Topology Matters, MultiAgentBench
   - commitments, trust and game theory with LLMs: Akata et al., GAMA-Bench, Cheap Talk Empty Promise, When Talk is
     not Cheap, Singh's commitments, Jøsang's Subjective Logic, runtime verification
4. **LIFTPACT testbed:** rules, the engine-authority architecture diagram, the agent loop (offline brain + LLM
   proposer), tools and validation (MAST failure taxonomy).
5. **Method — VOW:**
   - M1: DSL table + monitor state machine figure + the **observability rule**.
   - M2: Subjective-Logic formulas + provenance discounting example.
   - M3: Shapley definition + counterfactual check.
   - The non-circularity design (§3.1).
6. **Experimental design:** two tiers (+ humans), conditions, personas, scarcity, scenarios, probes, metrics,
   statistics, pre-registration link, compute and LLM cost.
7. **Results:**
   - RQ6 first (hero figure + mediation), then RQ1–RQ5.
   - T1 vs T2 agreement; sensitivity analysis.
8. **Qualitative case studies:** a betrayal cascade (who knew what, when) and a manipulation resisted by high
   uncertainty.
9. **Human study** (if done): descriptive + paired tests, SUS.
10. **Limitations and ethics:**
    - Scripted personas, hand-set weights, designer-made scarcity, DSL coverage, model families.
    - Deception is in-game fiction; player text goes to an LLM provider; no personal data stored; ethics approval.
11. **Conclusion and future work:** learned selection policies (RL as in Werewolf / AgeMem), embedding retrieval,
    larger human studies.
12. **Appendix / artifact statement:** seeds, configs, prompts (versioned), commit hash, the commands that regenerate
    every figure, the Zenodo DOI, and the play link.

## 3. MUST HAVE deliverables
1. `paper/main.tex`, `sections/*.tex`, `refs.bib` (BibTeX copied from publisher pages / DBLP / arXiv, not typed from
   memory), `figures/` (from `analysis/` + TikZ/SVG diagrams), the venue template the user chooses.
2. **Self-review pass:**
   - a reviewer-style critique (`paper/self_review.md`) against the venue's review form, covering novelty, soundness,
     clarity, reproducibility and ethics
   - fix or answer each point
   - re-run the novelty check (VOW §10) → `docs/novelty_check.md`
3. **Course report** (the course template) reusing the paper sections plus an engineering appendix (architecture,
   tests, Inspector screenshots).
4. `docs/DEMO_SCRIPT.md` (5 minutes, Research mode):
   1. pact with Marco
   2. betray it in front of Iris
   3. Inspector: memory → verdict → provenance
   4. gossip reaches Tomas
   5. finale: Shapley reasons
   6. the RQ6 hero figure
   Include the backup video plan and an offline (mock) fallback.
5. `docs/VIDEO_SCRIPT.md` (3–5 min trailer + explainer) and `docs/PRESENTATION_OUTLINE.md` (10–12 slides + backup
   slides with the formulas).

## 4. Acceptance
- [ ] The paper compiles; every number traces to a CSV cell; every reference opens; ⚠️ items are verified by the user.
- [ ] The self-review is done and the novelty check is documented.
- [ ] The demo has been rehearsed end-to-end on the deployed build.

## 5. Finish
List the deliverables and what the user must still write or verify personally. Update `DEVELOPMENT_STATUS.md` to
"Project complete" with links (play URL, repository, DOI, preprint).

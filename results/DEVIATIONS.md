# Deviations from the pre-registration

Every departure from the registered plan goes here, with its date and reason. Empty rows are not allowed to be filled in after the fact without saying so.

**Status: the study has not been registered yet.** Nothing below is a deviation until it is. These are the known differences between the phase plan (`MasterPrompts/01`, `PHASE_11`) and what the code does, so the registered text can state them up front.

| Date | Item | Plan said | What happens | Why |
|---|---|---|---|---|
| 2026-10-31 | T1 PSA and FAR (H1) | Tested in T1 and T2 | The offline brain holds no verdicts without monitors, so its PSA gap is true by construction and FAR can't differ in the predicted direction. Both are still reported, with this note. T2 is the real test of H1 | Follows from the ablation |
| 2026-10-31 | `verifiablePromiseBonus` sensitivity | PHASE_11: {0, 0.2}. Draft pre-registration: {0, 0.1, 0.2} | All three are run | A superset of both |
| 2026-10-31 | Mediation | "Baron–Kenny-style or causal mediation" | Both a path decomposition (attempts by what the NPC knew: saw it, heard it, neither) and a within-seed Baron–Kenny through trust. Descriptive. In C−M1 no verdict exists, so a mediator that needs one is 0 there by construction | The decomposition adds up exactly and needs no model |
| 2026-10-31 | Conditions A and B in T2 | LLM picks vote + reason | The LLM picks the vote (one question per voter). "unknown" counts as an abstention, so no Support; only a failed call falls back to the utility. Every answer is logged. No written reason is collected, since H4 compares only C and C−M3 | The pilot's memoryless LLM often said "unknown"; substituting the utility's vote would mix the two systems |
| 2026-10-31 | T2 repeats | "3 repeats" | Each repeat is a different fixed seed of that scenario, paired across conditions | Repeating a seed would only resample the model's noise |
| 2026-10-31 | Non-RQ6 scenarios | Fixed round length | They end when the script and its probes are done (`script_done`). RQ6 scenarios keep the follow-up loop | Lowers T2 cost |

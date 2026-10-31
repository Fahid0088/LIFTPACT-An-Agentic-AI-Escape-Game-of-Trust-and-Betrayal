# Results

Everything under `results/figures`, `results/tables` and `results/NUMBERS.md` is generated. To regenerate it from the raw logs, from the repository root:

```
python -m pip install -r analysis/requirements.txt
python -m analysis.all
```

`analysis.all` reads `results/t1`, `results/t2` and `results/t3`. A tier with no data is reported as not run; nothing is estimated in its place.

## Running the experiments

The per-round logs are not in the repository (they are archived with the release). To produce them again:

| Step | Command | Notes |
|---|---|---|
| Build the runner | Unity: LiftPact ▸ Experiments ▸ Build Headless Runner | From the commit tagged `eval-v1` |
| Freeze | `python -m analysis.manifest --tag eval-v1 --registration-url <url>` | Writes `MANIFEST.json`. The confirmatory stages refuse to run without it |
| T1 | `python -m analysis.run_t1 --stage main` | 5 conditions × 5 personas × 2 scarcity × 200 seeds (1001–1200) = 10,000 rounds |
| T1 sensitivity | `python -m analysis.run_t1 --stage sensitivity` | Each weight at ±25 %, `verifiablePromiseBonus` 0.1 and 0.2. Reported separately |
| T1 exploratory | `python -m analysis.run_t1 --stage exploratory` | Scripted players honour no vote pact. Labelled exploratory |
| T2 dry run | `python -m analysis.run_t2 --stage mock` | Mock provider, $0, dev seeds |
| T2 pilot | `python -m analysis.run_t2 --stage pilot --provider <p> --model <m>` | 3 scenarios, dev seeds |
| T2 projection | `python -m analysis.run_t2 --project` | Prints the projected cost |
| T2 | `python -m analysis.run_t2 --stage full --provider <p> --model <m> --approved-usd <n>` | Only after the author approved that budget; it is also the backend's hard cap |
| T2 judge | `python -m analysis.t2_judge --run t2_main` | Spoken lines through the judge and exact match. Draws 50 lines for the author to label |
| T3 | `docs/human_study_protocol.md` | Needs ethics approval. Sessions go in `results/t3/sessions.csv` |

Every stage resumes: run the same command again and finished cells are skipped. T2 answers are kept per session, so a crashed round is not billed twice, and two repeats stay independent samples.

## What reproduces exactly

- **A round's setup** (saboteur, objectives, item rooms) depends only on its seed.
- **A round's exact path** also depends on the rounds before it in the same process, and the simulation is chaotic. Measured on 12 cells: separate processes running the same shard in the same order gave 12 / 12 identical rows, full and lean logs included; a reversed order gave 0 / 12. So an exact CSV needs the same `--workers` value and the same runner build. The comparisons pair rounds by seed and setup, not by path, so this adds noise, not bias.
- **Rebuilding the scene draws a new sample.** Hence the freeze.
- **T2** can't reproduce exactly: the model's answers aren't deterministic.

## Seeds

| Range | Use |
|---|---|
| 1–20 | Pilots. Excluded from everything confirmatory |
| 21–1000 | Development and dry runs. Exploratory |
| 1001–1200 | T1 confirmatory |
| 3001–3292 | T2: each scenario has 3 fixed seeds, one per repeat. Dry runs use these minus 2500 |

## Files

| Path | What |
|---|---|
| `MANIFEST.json` | Commit, tag, Unity version, model ids, prompt version, config hashes, registration URL |
| `DEVIATIONS.md` | Every departure from the pre-registration, with date and reason |
| `NUMBERS.md` | Headline numbers and each hypothesis's verdict, generated |
| `t1/t1_main__NN.csv` | One row per round, one file per shard |
| `t1/derived/*.csv.gz` | Tidy tables extracted from the logs |
| `t1/t1_main_analysis.json` | Every number used in the tables and figures |
| `t2/...` | The same for T2, plus `*_llm.csv` (calls, tokens, cost per round) and `*_judge.csv` |
| `figures/*.pdf`, `tables/*.tex` | For the paper (tables need `booktabs`) |

The file `t1/pilot*` and the older `t2/t2_smoke*` are from earlier phases, on earlier scenes. They are exploratory and not part of the study.

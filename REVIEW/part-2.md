# Part 2: Measure

**Status:** Human-only benchmark run (no code changed, per Notes for Helium).

## Checklist for real PC
1. Run the 12 baseline tasks in `tools/bench/tasks.json` on the installed app.
2. Add 8 tasks to `tools/bench/tasks.json` (2 file, 2 browser, 2 Telegram, 2 unknown app) covering real daily scenarios.
3. Run `tools\bench\report.ps1`.
4. Save `bench-results.csv` as the baseline (verify success manually for each task, plus seconds, AI calls, cost, wrong clicks, loops).
5. Repeat after each stage to compare progress.

## Note on local `%LOCALAPPDATA%\Eychi\tasks.jsonl`
A real `tasks.jsonl` (66 KB) exists on this PC and was inspected strictly for anonymized command frequencies in Part 3 (no secrets or personal data copied into the repo).

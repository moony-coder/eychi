# Part 1: Check the loop fixes on a real PC

**Status:** Human-only PC test (no code changed, per Notes for Helium).

## Baseline finding before Part 1
When running the unmodified `Eychi-loopfix2` baseline test suite:
- Build: `0 Error(s)`
- Tests: 1 pre-existing failure: `FAIL cost: instructions are short (3304 chars, were about 12300)` (`DeepSeekTests.cs:36` requires `< 3200`).
- Known open defects: 3 `XFAIL D3` lines (addressed in Part 5).
- `Prompt.cs` wording was trimmed without removing any rule (and preserving all exact test-checked phrases) in the baseline-fix commit so `check.log` passes (`ALL PASS`).

## Checklist for real PC
1. Run `check.bat` and verify it prints `HAMMASI OK`.
2. Run `install.bat` to publish and launch the latest build.
3. Run `ask-eval.bat` and record the score in `EYCHI-PLAN.md`.
4. Test on a real PC:
   - A task that previously looped -> stops and asks instead of repeating endlessly.
   - A checkbox click -> toggles once and verifies state.
   - Enter in an empty field -> does not submit empty/unintended action.
   - A vague request -> asks one short clarifying question ending in `?`.
5. Record the date, result, and `ask-eval` score in `EYCHI-PLAN.md`.

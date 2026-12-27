# Part 19: Fill eMaktab

## What changed and why
Implemented the safe Excel -> validate -> preview -> manual-save fill plan helper (`EmaktabBridge.cs`) with zero guessing and hardcoded `PressSave: false` (the teacher always presses Save).

Changes:
- `app/Eychi/Core/EmaktabBridge.cs` (new):
  - `TermsReminder`: explicit reminder to confirm eMaktab Terms of Service allow assisted entry before testing with a real class.
  - `ReadExcelGrades`: reads `Student | Grade` rows from an `.xlsx` file (refuses secret paths, skips headers and `Class average`/`Jami`).
  - `ValidateAndMatch`: matches student names ignoring Uzbek apostrophe variants/case/spacing; flags duplicates in Excel or journal, missing/unmatched students, and out-of-range grades (`< 2` or `> 5` by default).
  - `BuildPreview`: formats the exact preview table with all blocking issues and the ToS / manual-Save reminders.
  - `BuildFillPlan`: throws `DeniedException` if not approved, throws `ToolException` if any validation issue remains, and returns a plan with `PressSave: false` hardcoded.
- `tests/Eychi.Tests/TeacherWorkflowTests.cs`: added 6 tests using **30 made-up students** (`O‘quvchi Demo 01..30`) verifying apostrophe-insensitive exact matching, refusal without approval, `PressSave == false`, duplicate/missing/out-of-range detection, preview reminders, and real `.xlsx` round-trip reading.

## Files changed
- `app/Eychi/Core/EmaktabBridge.cs` (new)
- `tests/Eychi.Tests/TeacherWorkflowTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-19.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC / eMaktab)
- **First:** confirm eMaktab's Terms of Service allow assisted filling.
- Testing against a real eMaktab class DOM/UI via `BrowserSession` (element IDs/columns vary across school journal views) and confirming all 30 grades match exactly before the teacher presses Save.

## Uncertainties
- Did not hardcode eMaktab CSS selectors or automate eMaktab login without checking its live terms and real DOM structure (would be guessing).

# Part 18: Check papers

## What changed and why
Implemented the core multiple-choice paper-checking engine (`PaperChecker.cs`) with zero guessing: any blank, duplicate, multi-marked, unrecognized, or OCR-unclear answer (`[? unclear]`, `?`, `~`, `unclear`, `noaniq`) is strictly flagged for teacher review. Generates a 2-sheet Excel gradebook (`Results` with formulas + `Mistake Analysis`) and a focused Word practice sheet targeting the weakest questions.

Changes:
- `app/Eychi/Core/PaperChecker.cs` (new): `ParseAnswerKey`, `ParseStudentAnswers`, `Grade`, `AnalyzeMistakes`, `SaveGradebook` (`.xlsx` via `Xlsx.Save`), and `SavePracticeSheet` (`.docx` via `Docx.Save`).
- `tests/Eychi.Tests/TeacherWorkflowTests.cs` (new): 9 tests using **30 made-up student records** (`TestStudent 01..30`) verifying key parsing, clean scoring, flagging of `[? unclear]`, double marks (`A, B`, `AB`), blanks, duplicates, `?`, mistake analysis excluding unclear answers from the denominator (`27/28 = 96.4%`), Excel gradebook verification, Word practice sheet verification, and duplicate-key rejection.
- `tests/Eychi.Tests/Program.cs`: registered `TeacherWorkflowTests.Run()`.

## Files changed
- `app/Eychi/Core/PaperChecker.cs` (new)
- `tests/Eychi.Tests/TeacherWorkflowTests.cs` (new)
- `tests/Eychi.Tests/Program.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-18.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC / real papers)
- End-to-end phone photo OCR (`FileOcr.ReadImageAsync`) -> `PaperChecker.Grade` on 30 real multiple-choice papers (names removed), confirming every wrong mark is either correct or flagged.
- Handwritten answers are out of scope for v1 (per plan).
- Wiring a dedicated UI dialog / tool entry point once Part 16 teacher interviews confirm workflow details (note: no new `ToolRegistry` tool added yet so `SkillCatalog` and tool-schema token count stay lean).

## Uncertainties
- Real phone photos of circled/ticked multiple-choice sheets often need perspective/contrast normalization or vision model parsing; current `PaperChecker` expects OCR/structured text lines (`1. A`).

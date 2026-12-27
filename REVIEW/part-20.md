# Part 20: Parent messages and mock exams

## What changed and why
Implemented personalized parent Telegram message drafts (batched, teacher-approved, never auto-sent) and deterministic shuffled mock-exam variant generation with exact answer keys exported to printable `.docx`.

Changes:
- `app/Eychi/Core/ParentAndExam.cs` (new):
  - `DraftParentMessages`: produces polite Uzbek Latin drafts from `StudentGrade` rows (zero invented data; explicitly marks `NeedsReview` results as provisional pending teacher confirmation). Every draft and batch enforces `RequiresApproval = true` and `AutoSend = false`.
  - `GenerateVariants`: deterministically shuffles both question order and option order across 1–10 variants (A, B, C, ...) while tracking the exact new `CorrectLetter`.
  - `SaveExamDocx`: writes each variant on its own page with name/class/date header, and puts the combined answer key table on the final separate page via `Docx.Save`.
- `tests/Eychi.Tests/TeacherWorkflowTests.cs`: added 7 tests using made-up student data verifying `RequiresApproval`/`!AutoSend`, exact score/weak-topic content, provisional wording on flagged papers, shuffled question order across variants, 100% option-text match for every variant answer key, and verified multi-page `.docx` export.

## Files changed
- `app/Eychi/Core/ParentAndExam.cs` (new)
- `tests/Eychi.Tests/TeacherWorkflowTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-20.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC / tutor review)
- Having a real tutor review drafted parent messages in Telegram (checking natural Uzbek tone without needing rewrites) and confirming each batch requires explicit approval before sending.
- Printing `exam_variants.docx` in Word to check spacing/page breaks across 2–4 variants.

## Uncertainties
- Parent message wording assumes standard Uzbek Latin; confirm tone preference with tutors from Part 16 (formal vs friendly, Cyrillic option if needed).

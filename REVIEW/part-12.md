# Part 12: Safe bulk work

## What changed and why
Added `action="bulk"` to the existing guarded `file_operation` tool (keeping `SkillCatalog`'s guarded tool list unchanged and adding zero extra tool definitions) so organizing/renaming up to 100 files validates every item upfront, shows a complete numbered preview for user approval (`Danger: true`), records every created folder and move write-ahead in `Journal.cs`, and restores everything with a single `Bekor qilish` (`Journal.UndoLatest()`).

Changes:
- `app/Eychi/Core/Journal.cs`: added milliseconds (`yyyyMMdd-HHmmss-fff`) to journal filenames so rapid sequential journals sort strictly newest-first on undo.
- `app/Eychi/Core/FileTools.cs`: added `BulkMove` behind `file_operation` `action="bulk"` (`items: [{ path, target }]`, max 100).
  - Validates all items before touching disk: rejects secret sources/targets, missing sources, existing targets (never overwrites), duplicate sources/targets, and folders moved into themselves.
  - Records missing parent folders shallowest-first so reverse journal undo removes deepest-first after moving all files back.
  - Shows full numbered preview list in `ApprovalRequest.Code` with `Danger: true`.
  - On mid-batch `IOException`/`UnauthorizedAccessException`, stops immediately and reports that all already-moved items can be restored together with Undo.
- `tests/Eychi.Tests/FileSkillTests.cs`: added 13 tests with **50 real test files** verifying preview contents, refusal leaving all 50 untouched, target collision (#49), duplicate target (#10/#40), secret destination (#25), approved organization into 5 new folders (6 total including parent `sorted`), exact content verification, and a single `Journal.UndoLatest()` restoring all 50 files and removing all 6 created folders.

## Files changed
- `app/Eychi/Core/Journal.cs`
- `app/Eychi/Core/FileTools.cs`
- `tests/Eychi.Tests/FileSkillTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-12.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- Reviewing the visual approval card UI when `ApprovalRequest.Code` contains 50–100 preview lines (scrolling/readability inside the WPF card).
- Clicking the pill's `Bekor qilish` button after organizing 50 files in `Documents\Eychi`.

## Uncertainties
- Cross-volume bulk moves on Windows (`C:` -> `D:`) throw `IOException` on `File.Move`; the error reports partial completion cleanly without corrupting files.
- `Autonomy.Full` still triggers the 4-second Esc countdown for `Danger: true` actions rather than bypassing safely.

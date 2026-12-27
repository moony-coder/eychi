# Part 9: Numbered screenshots

## What changed and why
When Windows publishes few UI Automation controls, OCR now builds numbered clickable boxes (Set-of-Mark), draws numbered red badges on the captured screenshot, and lets the model click a target by number (`mouse_click mark:N`) instead of guessing raw coordinates. Card-like numbers remain masked and password/risky-button approvals remain enforced identically. Icons without text stay as `x,y` coordinates.

Changes:
- `app/Eychi/Core/ScreenText.cs`: added `MarkTarget`, `ScreenMarkSet`, `BuildMarks` (splits toolbar items separated by wide horizontal gaps, groups short phrases up to 5 words, skips punctuation-only noise, deduplicates overlapping centers, masks card numbers, caps at 60), `FormatMarks`, and `ResolveMark` (validates ID and region bounds).
- `app/Eychi/Core/Tooling.cs`: added per-task `Marks` (`ScreenMarkSet?`) on `ToolContext` so numbered boxes never leak across tasks.
- `app/Eychi/Services/UiTools.Ocr.cs`: added `CaptureMarked` (GDI+ red outlines + numbered badge pills on scaled max-1280px JPEG) and updated `OcrFallback` to attach a numbered screenshot and legend when OCR finds >= 3 targets (gracefully falls back to text-only OCR on capture error).
- `app/Eychi/Services/UiTools.Screen.cs`:
  - `look_screen`: added optional `numbers: true` parameter to request an OCR-numbered screenshot on any custom-drawn/unknown app; clears `ctx.Marks` on ordinary unnumbered captures.
  - `mouse_click`: added optional `mark: N` parameter (removed `required: ["x","y"]`, still throws clearly if neither is supplied or if mark ID is expired/out of range); preserves `ElementAt` password block, `RiskyName` / `RiskWords` approval using BOTH OCR mark text and UIA name, and `GuardSendButton`. Clears `ctx.Marks = null` after clicking so stale numbers are never reused.
- `tests/Eychi.Tests/AnyAppTests.cs`: added 5 unit tests covering horizontal gap splitting, grouping `"Save As"`, dropping `"|"`, deduplicating overlap, reading-order numbering, card-number masking, pixel resolution with region offset, and invalid/stale mark rejection.

## Files changed
- `app/Eychi/Core/ScreenText.cs`
- `app/Eychi/Core/Tooling.cs`
- `app/Eychi/Services/UiTools.Ocr.cs`
- `app/Eychi/Services/UiTools.Screen.cs`
- `tests/Eychi.Tests/AnyAppTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-9.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- Visual legibility of drawn numbered badges on high-DPI (125%–200%) displays and dense unknown apps (Paint, custom WinForms/Electron/Java apps, PDF viewer).
- Confirming `mouse_click mark:N` clicks the exact center of the target on a multi-monitor or scaled monitor setup.
- Measuring wrong-click rate drop on unknown-app bench tasks.
- Clicking risky OCR targets (e.g., `"Delete"`, `"Send"`, `"Yuborish"`) via `mark:N` still triggers the approval card.

## Uncertainties
- `OcrFallback` assumes `ctx.OfferScreenshot` attaches the numbered JPEG cleanly alongside `screen_snapshot`'s text result; verify visually in `activity.log` / real run.
- Icons without text have no OCR box and continue to require coordinate clicks (`x,y`).

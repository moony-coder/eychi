# Part 13: Per-app notes

## What changed and why
Added compact per-app shortcuts and trap warnings for Telegram, Chrome/Edge/Firefox, Word, Excel, and Explorer, loaded **only** when that app is in front and placed in the trailing dynamic system message (`progress` slot) so the static prompt prefix stays unchanged for DeepSeek prompt caching.

Changes:
- `app/Eychi/Core/AppNotes.cs` (new):
  - Short notes (<= 220 chars each) for `Telegram`, `Browser` (Chrome/Edge/Firefox/Brave/Opera), `Word`, `Excel`, and `Explorer`.
  - `For(string? frontInfo)` accepts `"process|title"` and prioritizes the **process name** so a Word file named `telegram_notes.docx` loads Word's note, never Telegram's, and Notepad editing `excel_telegram.txt` loads no note. Falls back to window title matching only when process name is omitted.
- `app/Eychi/Services/UiTools.Screen.cs`: added `FrontAppInfo()` and wired `AgentEngine.FrontApp = FrontAppInfo;`.
- `app/Eychi/Core/AgentEngine.cs` (listed explicitly):
  - Added static `public static Func<string?>? FrontApp;`.
  - In `Ask(ct, thinking)`: appends `AppNotes.For(FrontApp?.Invoke())` to the trailing `progress` system message (zero impact on `Prompt.System` length or static prompt caching).
- `tests/Eychi.Tests/TelegramTests.cs`: added 8 unit and engine tests covering all 5 apps, process-over-title precedence, negative unrelated/null cases, title fallback, and engine payload injection.

## Files changed
- `app/Eychi/Core/AppNotes.cs` (new)
- `app/Eychi/Services/UiTools.Screen.cs`
- `app/Eychi/Core/AgentEngine.cs`
- `tests/Eychi.Tests/TelegramTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-13.md`

## AgentEngine.cs changes
- Added static `FrontApp` hook.
- In `Ask(ct, thinking)`: appends `AppNotes.For(FrontApp?.Invoke())` to `progress` (trailing changing system message).

## What is untested (needs real PC)
- Confirming fewer AI calls on real Telegram, Chrome, Word, Excel, and Explorer bench tasks.
- Confirming `FrontAppInfo()` updates promptly after `switch_window` / `wait_for_window` (and does not emit Eychi's own window).

## Uncertainties
- When a task switches apps mid-task (e.g. Chrome -> Word), the trailing note updates automatically on the next AI turn because `FrontAppInfo()` reads `_target`.

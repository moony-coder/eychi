# Part 22: Show once, repeat later

## What changed and why
Implemented `RecordedSkills.cs` to save demonstrated workflows as named skills (requiring explicit preview approval and blocking `run_powershell` / temporary `ref`/`id` selectors) and replay them step by step with screen verification before every step — stopping immediately and asking the user whenever the active window or expected control differs from the recording.

Changes:
- `app/Eychi/Core/RecordedSkills.cs` (new):
  - `SaveAsync`: validates name/steps, blocks `run_powershell`/`batch`/`need_tools`, rejects temporary `ref`/`id` selectors, requires `ExpectedWindow` on every step, shows full step list in `ApprovalRequest.Code` (`Danger: true`), saves atomically to `recorded-skills.json`.
  - `ReplayAsync`: requires preview approval (`Danger: true`), inspects `(WindowTitle, SnapshotText)` before EVERY step, stops and asks if `ExpectedWindow` or `ExpectedControl` does not match, executes through `ToolRunner.Run` (preserving all normal tool approvals/guards), and stops on `DENIED`/`ERROR`/`[no-change]`.
- `tests/Eychi.Tests/TeachReplayTests.cs`: added 7 tests covering unapproved save refusal, `run_powershell` blocking, temporary `ref` rejection, save/reload, replay stop on window mismatch (step 2), replay stop on missing control (step 1), and clean completion on matching screens.

## Files changed
- `app/Eychi/Core/RecordedSkills.cs` (new)
- `tests/Eychi.Tests/TeachReplayTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-22.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- Recording a real multi-step demonstration via UI, approving the extracted steps, replaying on the same app, and intentionally opening a different window to confirm immediate stop-and-ask.
- Confirming `recorded-skills.json` is wiped on `AppSettings.DeleteAll()`. (It lives directly inside `Paths.DataFolder`, which `DeleteAll()` deletes.)

## Uncertainties
- Window title matching uses case-insensitive substring (`ExpectedWindow`), so a recording made inside Telegram should store the app/chat pattern carefully (or process name in a future extension).

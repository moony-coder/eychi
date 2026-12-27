# Part 14: Hard cases

## What changed and why
Handled four desktop hard cases explicitly: apps run as Administrator (stop immediately and say so instead of retrying silently), unresponsive/loading screens, pop-up modal dialogs, and duplicate controls with the same name (show exact screen positions and refuse to guess).

Changes:
- `app/Eychi/Core/HardCases.cs` (new):
  - `AdminMessage(appName)`: explains UIPI blocks non-elevated input and instructs the AI **not to retry**.
  - `HungMessage(title)`: flags unresponsive windows cleanly.
  - `IsLoadingSnapshot`: detects Uzbek/English/Russian loading screens when clickable controls <= 3 (does not trigger on normal main windows with many controls).
  - `DescribePopup`: detects Win32 `#32770` / `TaskDialog` / `*Dialog*` window classes and compact windows with 2+ dialog buttons (`OK`/`Cancel`/`Save`/`Don't Save`/`Ha`/`Yo‘q`/etc.).
  - `PositionHint`: labels control positions in a 3x3 window grid (`top-left`, ..., `center`, ..., `bottom-right`).
  - `DescribeDuplicates`: formats matching twins with `#index`, `[Role]`, label, and `(position)` while instructing not to guess.
- `app/Eychi/Services/UiTools.Guard.cs`: added Win32 `IsWindowElevated(IntPtr)` (`OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` + `OpenProcessToken(TOKEN_QUERY)` + `GetTokenInformation(TokenElevation)` with `CloseHandle` in `finally`; also returns `true` on `ERROR_ACCESS_DENIED` when Eychi itself is not elevated) and `IsWindowHung(IntPtr)` (`IsHungAppWindow`).
- `app/Eychi/Services/UiTools.cs`: `Grant` rejects elevated and hung target windows immediately; `Find` reports duplicate controls using `HardCases.DescribeDuplicates` + `HardCases.PositionHint`.
- `app/Eychi/Services/UiTree.cs`: `SnapshotAsync` appends admin, hung, pop-up dialog, and loading-screen notices right after the `SNAPSHOT#` header line (preserving `SNAPSHOT#` prefix for `HistoryCompactor` and `EvictSnapshots`).
- `tests/Eychi.Tests/AnyAppTests.cs`: added 10 positive and negative unit tests covering all `HardCases` helpers.

## Files changed
- `app/Eychi/Core/HardCases.cs` (new)
- `app/Eychi/Services/UiTools.Guard.cs`
- `app/Eychi/Services/UiTools.cs`
- `app/Eychi/Services/UiTree.cs`
- `tests/Eychi.Tests/AnyAppTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-14.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- Full `ANY-APP-TEST-LIST.md` manual pass (especially Section C "Twins and safety" and "wrong click" count).
- Bringing an elevated app (e.g., Registry Editor or Admin Command Prompt) to the front and confirming Eychi stops immediately with the Administrator message (zero retries).
- Testing a real `#32770` Save/Cancel pop-up dialog and an unresponsive/loading window.

## Uncertainties
- `IsWindowElevated` relies on `OpenProcess`/`OpenProcessToken` returning `ERROR_ACCESS_DENIED` for protected/higher-integrity processes when Eychi runs non-elevated; verify it never false-positives on standard UWP/Store apps (e.g. Calculator, Settings, Photos).

# Part 5: Faster follow-ups (D3)

## What changed and why
Fixed the three open D3 known defects so pre-capture runs for every accepted command in a voice session (including without the wake word and early commands) and follow-up tasks consume their fresh pre-captured snapshot. Noise, silence, idle `"stop"`, lesson mode, busy state, and outside-session speech without the wake word still never trigger pre-capture.

Changes:
- `app/Eychi/Core/VoiceBrain.cs`: call idempotent `RaiseWake(seq)` right before `Command?.Invoke(cmd, true)` (early command path) and right before `Awake?.Invoke(true); Command?.Invoke(cmd, false)` (final command path). `_wakeSeq == seq` prevents duplicate `WakeHeard` events when the wake word already triggered it.
- `app/Eychi/Core/AgentEngine.cs` (listed explicitly):
  - Line 325: removed `newTask &&` from `if (await Precapture.Instance.TakeAsync() is { Length: > 0 } screen)` so follow-up tasks in the same conversation also receive their fresh pre-captured window. Safety is unchanged: `TakeAsync()` consumes each snapshot once, enforces `MaxAgeMs`, wraps it in `FileTools.Untrusted(...)`, and triggers `ctx.ReadOutsideText = true`.
- `tests/Eychi.Tests/RegressionTests.cs`: converted all three D3 `KnownDefect.Expect` lines into normal `Check(...)` assertions; added checks that a named early command wakes only once and that a follow-up pre-captured window is marked untrusted.

Verified with `EYCHI_STRICT_DEFECTS=1`: **0 open `XFAIL`s remaining**, `ALL PASS`.

## Files changed
- `app/Eychi/Core/VoiceBrain.cs`
- `app/Eychi/Core/AgentEngine.cs`
- `tests/Eychi.Tests/RegressionTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-5.md`

## AgentEngine.cs changes
- Line 325: removed `newTask &&` guard before `Precapture.Instance.TakeAsync()`.

## What is untested (needs real PC)
- Real voice session latency on a second (follow-up) command without saying `"Eychi"`, confirming `activity.log` records `precapture` and the model acts without calling `screen_snapshot` first.
- Confirming noise (`"Aka."`), lesson mode, and speech while a task is running still do not trigger `PrecaptureAsync`.

## Uncertainties
- In `VoiceBrain.Partially`, `RaiseWake(seq)` runs only when an early command fires (`v.Fire`), so non-wake non-early commands in a session trigger pre-capture at `OnFinal` (immediately before `Command`). If pre-capture latency before `OnFinal` is still noticeable on a slow window, consider triggering on the first non-noise multi-word partial later.

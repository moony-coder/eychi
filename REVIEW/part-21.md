# Part 21: Record voice and screen

## What changed and why
Implemented chronological voice+screen demonstration recording (`TeachRecording.cs`) and updated `AgentEngine.cs` so multi-frame recordings stay intact in time order during a task (since DeepSeek V4.1 Flash takes multiple images, not video), while strictly masking/dropping password-field screenshots before they ever enter the API payload.

Changes:
- `app/Eychi/Core/TeachRecording.cs` (new):
  - `ShouldCaptureOnSpeech`: triggers on `"bu"`, `"shu"`, `"buni"`, `"shuni"`, `"mana"`, `"this"`, `"that"`, `"here"`, `"вот"`, `"это"`, `"эту"`.
  - `IsPasswordContext` + `AddFrame`: drops the screenshot URL and replaces text with `"[password field hidden]"` whenever the control is a password field or its label/title references password/parol/OTP/2FA/CVV/PIN.
  - `PointerCircle`: computes scaled pointer circle overlay coordinates (returns `null` when out of bounds).
  - `BuildMultimodalContent(maxFrames = 8)`: emits chronological `[text, image_url, ...]` parts prioritizing `click` and `deictic` frames while preserving exact time order.
- `app/Eychi/Services/UiTools.Screen.cs`: added `CaptureWithPointer` drawing a high-contrast circle around the pointer on scaled JPEG captures.
- `app/Eychi/Core/AgentEngine.cs` (listed explicitly):
  - Added `_timelineMsgs` reference set and `QueueRecording(TeachRecording)`.
  - Attaches queued multi-frame recording message in `Steps`, marks `ctx.ReadOutsideText = true` (screenshots are untrusted data), and adds `"screen"` tool group.
  - Updated `StripImages()` to preserve `_timelineMsgs` during the active task while still collapsing ordinary `look_screen` shots; clears `_timelineMsgs` on `Reset()` and when the task finishes (`CollapseFinished`).
- `tests/Eychi.Tests/TeachReplayTests.cs` (new, registered in `Program.cs`): 9 unit & engine tests covering deictic triggers, chronological ordering, password masking, pointer scaling, `maxFrames` cap, and `AgentEngine` retaining multiple recording frames alongside a normal `look_screen` shot.

## Files changed
- `app/Eychi/Core/TeachRecording.cs` (new)
- `app/Eychi/Core/AgentEngine.cs`
- `app/Eychi/Services/UiTools.Screen.cs`
- `tests/Eychi.Tests/TeachReplayTests.cs` (new)
- `tests/Eychi.Tests/Program.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-21.md`

## AgentEngine.cs changes
- Added `_timelineMsgs` (`HashSet<JsonObject>`) and `QueueRecording(TeachRecording)`.
- Attached queued recording message in `Steps` with `ctx.ReadOutsideText = true`.
- Skipped `_timelineMsgs` in `StripImages()` and cleared on `Reset()` / task finish.

## What is untested (needs real PC / live DeepSeek API)
- Confirming live DeepSeek V4.1 Flash accepts a user message containing 4–8 interleaved `text` + `image_url` parts in a single turn.
- Wiring a dedicated Record/Stop UI button (connecting live mouse hook + `VoiceLoop` final transcripts to `TeachRecording`).
- Verifying visual quality of `CaptureWithPointer` circle on 125%–200% DPI screens.

## Uncertainties
- DeepSeek API's max images per request and per-image token cost for 8 frames should be verified live on `deepseek-flash` before raising `maxFrames` above 8.

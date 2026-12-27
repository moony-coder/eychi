# Part 8: Think only when stuck

## What changed and why
Turned DeepSeek thinking mode ON dynamically after an error, `[no-change]` / `[same-screen]` (dead click), or loop-guard repeat refusal, and OFF again after real progress (`LoopGuard.Effect.Changed`). Preserved `reasoning_content` across streaming, non-streaming, subsequent turns (including after thinking switches back OFF), and `HistoryCompactor` compaction.

Changes:
- `app/Eychi/Core/SseAccumulator.cs`: accumulates `delta.reasoning_content` into `_reasoning` without emitting it to the visible text deltas shown in the pill; includes `reasoning_content` in `ToResponseJson()` when non-empty and counts it in `HasContent`.
- `app/Eychi/Core/DeepSeek.cs`: added `bool thinking = false` parameter to `Payload(...)`. When `thinking` is true: sets `thinking.type = "enabled"`, omits `temperature` (ignored by DeepSeek in thinking mode per API docs), and uses `MaxTokens` (8000) instead of `ControlTokens` (3000) since reasoning tokens count against `max_tokens`. Does NOT retroactively rewrite prior non-thinking assistant messages (caught by `DeepSeekTests` cache-prefix check).
- `app/Eychi/Core/AgentEngine.cs` (listed explicitly):
  - Added per-task `bool thinking = false;` flag, passed into `Ask(ct, thinking)`.
  - Preserved `reply["reasoning_content"]` verbatim on the stored assistant history message whenever DeepSeek returns it.
  - Enabled `thinking = true` on `ERROR`, `LoopGuard.Effect.Nothing` (`[no-change]`/`[same-screen]`), or `LoopGuard.IsRefusal(result)`; disabled `thinking = false` again on `LoopGuard.Effect.Changed` (excluding `DENIED`). Logged `think: on/off`.
- `tests/Eychi.Tests/StreamBatchTests.cs`: added 10 tests covering SSE `reasoning_content` accumulation, hiding from UI deltas, streaming dead click -> ON -> error -> keeps ON & resends `reasoning_content` -> progress -> OFF & keeps `reasoning_content`, non-streaming `EYCHI_STREAM=0` + `HistoryCompactor` (`CompactAboveChars = 0`) keeping `reasoning_content` on retained tool-call assistant messages without leaking it into `PROGRESS SO FAR`, and preserving the prompt-cache prefix.
- Repo hygiene: added `*_wpftmp.csproj` to `.gitignore` and removed leftover `app/Eychi/Eychi_km1xkvla_wpftmp.csproj` accidentally committed in Part 7 when a cancelled build exited mid-compile.

## HistoryCompactor verification
No edit to `HistoryCompactor.cs` was required: `Compact` removes dropped steps whole (assistant + tools + image), `Digest` never reads `reasoning_content`, and `Shorten` only trims `tool` content and `tool_calls[].function.arguments` while leaving `reasoning_content` untouched. Verified directly in `ThinkingModeTests`.

## Files changed
- `app/Eychi/Core/SseAccumulator.cs`
- `app/Eychi/Core/DeepSeek.cs`
- `app/Eychi/Core/AgentEngine.cs`
- `tests/Eychi.Tests/StreamBatchTests.cs`
- `.gitignore`
- `app/Eychi/Eychi_km1xkvla_wpftmp.csproj` (deleted)
- `TEST-ON-PC.md`
- `REVIEW/part-8.md`

## AgentEngine.cs changes
- Per-task `bool thinking = false;` flag.
- Pass `thinking` parameter to `Ask(ct, thinking)` and `DeepSeek.Payload(..., thinking)`.
- Copy `reply["reasoning_content"]` onto `assistant["reasoning_content"]`.
- Toggle `thinking` ON after `ERROR`/`[no-change]`/`[same-screen]`/loop-guard refusal; toggle OFF after `LoopGuard.Effect.Changed` (not `DENIED`).

## What is untested (needs real PC / live DeepSeek API)
- Switching `thinking` from `disabled` -> `enabled` mid-turn on the live DeepSeek API when earlier assistant messages have `tool_calls` produced with `thinking: disabled` (no `reasoning_content`). If DeepSeek returns HTTP 400 demanding `reasoning_content` on those earlier disabled-mode messages, we will need to either send `""` on them when `thinking` enables (trading prompt-cache hit on that step) or only toggle thinking at task boundaries / after a fallback.
- Real cost and bench success rate with thinking ON/OFF across the 20 bench tasks (per plan: remove if cost outweighs success gain).

## Update after real PC test (2026-12-26)
- **Live finding:** Switching `thinking` from `disabled` -> `enabled` mid-turn triggered **8 HTTP 400 errors** in `voice.log` / `activity.log` between `19:59:31` and `20:11:25`:
  `The \`reasoning_content\` in the thinking mode must be passed back to the API.`
- **Fix applied:** Per `EYCHI-PLAN.md` Part 8 (*"Otherwise remove it"*), removed the mid-turn `thinking = true` toggle in `AgentEngine.cs` (logging `recover` instead and keeping existing `RECOVERY` / `LOOP` / `STALL` hints). `SseAccumulator` / `DeepSeek.Payload` `reasoning_content` handling stays intact and tested in case thinking mode is ever revisited at task boundaries.

## Uncertainties
- DeepSeek API docs clearly state `reasoning_content` must be sent back when `tools` are included in thinking mode; docs search did not conclusively confirm whether DeepSeek accepts absent `reasoning_content` on prior *disabled-mode* tool-call messages when switching to `enabled` mid-turn. **Confirmed on live API (2026-12-26): it does NOT accept it (HTTP 400).**

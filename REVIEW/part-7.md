# Part 7: Check the goal

## What changed and why
Extended `FileVerifier.cs`, `DoneCheck.cs`, `PlanTools.cs`, `Tooling.cs`, and `AgentEngine.cs` so multi-step tasks can declare machine-checked success goals (`file_exists`, `file_contains`, `tool_succeeded`, `text_in_trace`). The app refuses premature `"done"` replies until goals pass, and appends a visible warning (and skips `Replay` caching) if the AI still insists after the guard nudges.

Changes:
- `app/Eychi/Core/FileVerifier.cs`: extracts text into `FileCheck.Text` for `.xlsx` (shared strings + inline strings + values), `.pptx` (slide `<t>` text), and plain text files (`.docx` already extracted text). Added `ContainsText(FileCheck, string)` normalizing Uzbek apostrophes and whitespace.
- `app/Eychi/Core/DoneCheck.cs`: added `TaskGoal`, `CheckGoal`, and `CheckGoals`.
  - `file_exists` / `file_contains`: resolves relative paths inside `outputFolder`, refuses `Paths.IsSecret` paths, runs `FileVerifier.Inspect`, and checks text contents when required.
  - `tool_succeeded`: verifies the named tool actually ran and succeeded (blocks meta tools `plan`, `plan_done`, `need_tools`, `remember`, `forget`; fails if last call returned `ERROR`/`DENIED`/`[no-change]`).
  - `text_in_trace`: verifies the target text appeared in a successful non-meta tool result.
- `app/Eychi/Core/Tooling.cs`: added `Goals` list to `ToolContext`.
- `app/Eychi/Core/PlanTools.cs`: added optional `goals` array parameter (max 6) to `plan` tool (backwards compatible with existing `steps`-only calls).
- `app/Eychi/Core/AgentEngine.cs` (listed explicitly):
  - `NotReallyDone`: checks `DoneCheck.CheckGoals(ctx.Goals, ctx.Trace, ctx.OutputFolder)` and sends the AI back with the exact unmet goals.
  - Final answer path: appends `"\n⚠ Maqsad tekshiruvidan o‘tmadi: ..."` when any goal remains unmet and skips `Replay.Save(...)` when `broken.Count > 0 || failedGoals.Count > 0`.
- `tests/Eychi.Tests/DoneCheckTests.cs`: added 17 unit and end-to-end engine tests including apostrophe normalization, `.xlsx`/`.pptx` extraction, secret-path refusal, meta-tool spoofing prevention, and a deliberately failed multi-step task.

## Files changed
- `app/Eychi/Core/FileVerifier.cs`
- `app/Eychi/Core/DoneCheck.cs`
- `app/Eychi/Core/Tooling.cs`
- `app/Eychi/Core/PlanTools.cs`
- `app/Eychi/Core/AgentEngine.cs`
- `tests/Eychi.Tests/DoneCheckTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-7.md`

## AgentEngine.cs changes
- `NotReallyDone`: added `DoneCheck.CheckGoals` check returning unmet goal details.
- Final completion path: checked `failedGoals`, appended `⚠ Maqsad tekshiruvidan o‘tmadi`, and gated `Replay.Save` on `broken.Count == 0 && failedGoals.Count == 0`.

## What is untested (needs real PC)
- Observing whether DeepSeek reliably populates `goals` on real multi-step prompts (e.g., open Word document edits, Telegram drafts, multi-file tasks) without extra retries or wasted tokens.

## Uncertainties
- `goals` is optional in `plan` so simple or legacy callers keep working; we did not lengthen `Prompt.System` (to stay under the 3200-char test budget). If DeepSeek rarely supplies `goals`, a short phrase in `Prompt.cs` can be added in Part 13 once per-app notes free space.

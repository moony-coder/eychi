# Eychi — What Was Done (`did.md`)

**Date:** 2026-12-27  
**Base code:** `Eychi-loopfix2` (baseline commit `94dfa83`)  
**Branch:** `master` (DeepSeek-only AI: `deepseek-flash`; no other AI provider added)  
**Scope:** All 27 parts of `EYCHI-PLAN.md` + real-PC live log review + Part 8 live-test fix + repository/doc cleanup.

---

## 1. Quick Prompt for Claude

> Review the attached Eychi zip and `did.md`. Check `git diff 94dfa83..HEAD` (or `REVIEW/part-*.md` and `REVIEW/part-*.diff`) for real bugs, safety issues, weak tests, and architectural gaps — especially `AgentEngine.cs`, `FileTools.cs`, `ToolRunner.cs`, `DoneCheck.cs`, `BrowserSession.cs`, `PaperChecker.cs`, `EmaktabBridge.cs`, `ParentAndExam.cs`, `TeachRecording.cs`, `RecordedSkills.cs`, `UpdateManager.cs`, and `Redact.cs`. Ignore style nitpicks. Flag anything untested or unsafe.

---

## 2. Status Summary Across Parts 1–27

| Part | Feature | Status | Key Files |
|---|---|---|---|
| Baseline fix | Trim `Prompt.cs` below 3200 chars (`3304 → 3026`) | Done | `app/Eychi/Core/Prompt.cs` |
| 1 | Check loop fixes on real PC | Human checklist | `REVIEW/part-1.md` |
| 2 | Baseline 20-task benchmark | Human checklist | `REVIEW/part-2.md` |
| 3 | More instant commands (0 AI calls) from `tasks.jsonl` gaps | Done | `FastPath.cs`, `VoiceTests.cs` |
| 4 | Shorter wait after speaking (kept `NormalEndSilenceMs = 850`; fixed initial `_endSilenceMs` `550 → 850`; more closed no-arg commands at `260 ms`) | Done | `VoiceBrain.cs`, `EarlyIntent.cs`, `Instant.cs`, `SkillRegistry.cs`, `Stage33Tests.cs` |
| 5 | D3 faster follow-ups (removed `newTask &&` guard; idempotent `RaiseWake`; converted all 3 D3 `KnownDefect.Expect` lines to normal `Check`) | Done | `VoiceBrain.cs`, `AgentEngine.cs`, `RegressionTests.cs` |
| 6 | ReadyToRun for `win-x64` framework-dependent publish (+3.61 MB without `asr/`) + `tools/bench-startup.ps1` | Done | `Eychi.csproj`, `install.bat`, `tools/bench-startup.ps1` |
| 7 | Machine-checked task goals (`file_exists`, `file_contains`, `tool_succeeded`, `text_in_trace`; refuses secret paths & meta tools) | Done | `DoneCheck.cs`, `FileVerifier.cs`, `PlanTools.cs`, `Tooling.cs`, `AgentEngine.cs`, `DoneCheckTests.cs` |
| 8 | Think only when stuck (`reasoning_content` plumbing + conditional toggle) | **Disabled after real PC test** (see §4) | `SseAccumulator.cs`, `DeepSeek.cs`, `AgentEngine.cs`, `StreamBatchTests.cs` |
| 9 | Numbered OCR screenshots (Set-of-Mark, max 60, card-masked) + `mouse_click mark:N` | Done | `ScreenText.cs`, `UiTools.Ocr.cs`, `UiTools.Screen.cs`, `Tooling.cs`, `AnyAppTests.cs` |
| 10 | Smart file search (Uzbek apostrophes, Cyrillic translit, edit-distance typos, relative/ISO dates, Windows Search index + bounded content fallback, ask on 2+ matches) | Done | `FileSearch.cs`, `FileTools.cs`, `FileSkillTests.cs` |
| 11 | Offline Windows OCR for scanned PDFs & photos + clearer locked/damaged/unsupported errors | Done | `DocReader.cs`, `Services/FileOcr.cs`, `App.xaml.cs`, `FileTools.cs`, `FileSkillTests.cs` |
| 12 | Safe bulk move/rename (`file_operation` `action="bulk"`, max 100, preview + `Danger: true`, single `Journal.UndoLatest()` restore; ms timestamp in `Journal.cs`) | Done | `FileTools.cs`, `Journal.cs`, `FileSkillTests.cs` |
| 13 | Short per-app notes (Telegram, Browser, Word, Excel, Explorer) appended at tail only when active | Done | `AppNotes.cs`, `UiTools.Screen.cs`, `AgentEngine.cs`, `TelegramTests.cs` |
| 14 | Hard cases: admin/elevated detection, hung window, loading snapshot, `#32770` popup, duplicate control position hints | Done | `HardCases.cs`, `UiTools.Guard.cs`, `UiTools.cs`, `UiTree.cs`, `AnyAppTests.cs` |
| 15 | Browser reliability: download events, upload `this.files.length` verify, delayed `FollowTabs`, expanded sign-in/2FA/CAPTCHA notices | Done | `BrowserSession.cs`, `BrowserTests.cs` |
| 16 | Ask 5 teachers/tutors before building | Human checklist | `REVIEW/part-16.md` |
| 17 | Teacher mode onboarding question + 3 front actions (timer & games moved under collapsed `Expander`) | Done | `AppSettings.cs`, `App.xaml.cs`, `WelcomeWindow.xaml/.cs`, `TeacherKit.cs`, `TeacherPanel.cs`, `Stage63Tests.cs` |
| 18 | Check papers (core engine): MCQ grading, flags unclear/blank/multi-marked, mistake analysis, 2-sheet `.xlsx` gradebook, practice `.docx` | Done (core + tests) | `PaperChecker.cs`, `TeacherWorkflowTests.cs` |
| 19 | Fill eMaktab (core engine): ToS reminder, Excel read, validate/match, preview, fill plan with hardcoded `PressSave: false` | Done (core + tests) | `EmaktabBridge.cs`, `TeacherWorkflowTests.cs` |
| 20 | Parent messages & mock exams (core engine): approval-gated Telegram drafts (`AutoSend = false`) + deterministic shuffled exam variants `.docx` | Done (core + tests) | `ParentAndExam.cs`, `TeacherWorkflowTests.cs` |
| 21 | Record voice & screen: interleaved timestamped frames (`bu`/`shu`/`this`, click, screen change), pointer circle, password frames dropped as `[password field hidden]` | Done | `TeachRecording.cs`, `UiTools.Screen.cs`, `AgentEngine.cs`, `TeachReplayTests.cs` |
| 22 | Show once, repeat later: blocks `run_powershell`/`batch`/`need_tools` & transient refs, approval preview (`Danger: true`), stops & asks if window/control differs on replay | Done (core + tests) | `RecordedSkills.cs`, `TeachReplayTests.cs` |
| 23 | Server for DeepSeek key proxy, auth, Payme/Click payment, quotas | **Design proposal only** (awaiting approval; no code, no secrets) | `REVIEW/part-23.md` |
| 24 | Privacy disclosure, delete-my-data, Uzbekistan O‘RQ-547 Art. 27¹ lawyer checklist | **Design proposal only** (awaiting approval; no code) | `REVIEW/part-24.md` |
| 25 | Update manager (HTTPS + 64-hex SHA-256 + atomic swap/rollback + crash scrubbing) + Inno Setup template | Done (signing cert pending) | `UpdateManager.cs`, `tools/installer/eychi.iss`, `UpdateSecurityTests.cs` |
| 26 | Security audit: `AIza`/`gsk_` redaction, 15 adversarial injection/guard/secret tests, repo & local log secret scans (0 real hits) | Done | `Redact.cs`, `UpdateSecurityTests.cs`, `REVIEW/part-26.md` |
| 27 | Beta plan & release bar (5–10 teachers, ≥9/10 bench, 0 unapproved send/delete, 0 crashes/week) | Human checklist | `REVIEW/part-27.md` |

---

## 3. Every `AgentEngine.cs` Change

1. **Part 5:** Removed `newTask &&` guard before `Precapture.Instance.TakeAsync()` so follow-up commands inside a voice session get pre-captured snapshots without repeating `"Eychi"`.
2. **Part 7:** `NotReallyDone` checks `DoneCheck.CheckGoals(...)`; final path appends `⚠ Maqsad tekshiruvidan o‘tmadi` and skips `Replay.Save` when any goal or verification fails.
3. **Part 8 (later disabled mid-turn):** Added `thinking` flag passed to `Ask`/`DeepSeek.Payload`, copied `reply["reasoning_content"]` onto assistant messages. After live PC errors (see §4), removed the mid-turn `thinking = true` toggle and replaced it with `_log.Write("recover", ...)` while keeping `RECOVERY`/`LOOP`/`STALL` hints.
4. **Part 13:** Added static `FrontApp` hook and appended `AppNotes.For(FrontApp?.Invoke())` to the trailing `progress` system message (does not mutate the static cached prompt prefix).
5. **Part 21:** Added `_timelineMsgs` reference set + `QueueRecording(TeachRecording)`, marked `ctx.ReadOutsideText = true`, skipped `_timelineMsgs` in `StripImages()`, and cleared on `Reset()` / task finish.

---

## 4. Real PC Test Results (2026-12-26)

Inspected `%LOCALAPPDATA%\Eychi\activity.log` and `voice.log` after hands-on testing:

- **Bug found & fixed (`187c58c`):** Enabling DeepSeek thinking mode mid-turn triggered **8 HTTP 400 errors** between `19:59:31` and `20:11:25`:
  > `The 'reasoning_content' in the thinking mode must be passed back to the API.`
  
  Earlier non-thinking tool-call messages from the same turn lacked `reasoning_content`, so DeepSeek rejected the request the moment a tool error flipped `thinking` ON. Per `EYCHI-PLAN.md` Part 8 (*"Otherwise remove it"*), mid-turn `thinking = true` switching was turned off in `AgentEngine.cs`. `SseAccumulator` / `DeepSeek.Payload(..., thinking)` support remains tested in case task-boundary thinking is ever revisited.
- **Worked live on PC:**
  - Instant commands (`fast`, 0 AI calls): `Youtube noch.`, `Telegramni och.`, `Fayllarni och.`
  - Follow-up `precapture` (Part 5): fired across Telegram, Notepad, Explorer, Word follow-ups.
  - Numbered OCR marks (Part 9): `ocr-marks` logged `40 marks` in Telegram.
  - Proof guard (`DoneCheck`): caught `claimed done without proof: NothingDone`.
  - File search & Word switching: found/opened `Alora xodimlar sifatlari.docx` and switched to `(2).docx`.

---

## 5. Cleanup Done Before Zipping

- **Fixed compiler warning:** `app/Eychi/Core/UpdateManager.cs` (`VerifySha256`) trimmed `expectedHex` once into `hex` and accepted `string?`, clearing `CS8602` in `Eychi.Tests.csproj`.
- **Removed obsolete root docs:** `ANY-APP-GEMINI-PROMPT.md`, `HANDOFF.md`, `HELIUM-BATCH3.md`, `HELIUM-BATCH5.md`, `HELIUM-PROMPT.md`, `REPORT.md`, `TODO.md`.
- **Removed 20 obsolete/unreferenced `docs/*.md` files** (all `STAGE*.md` except `STAGE32.md`, plus `AGENT-STAGE-1.md`, `ANY-APP.md`, `AUDIT-CHUNK1.md`, `CI-AND-REGRESSIONS.md`, `CONVERSATION-CHUNK2.md`, `FIXES-PART1.md`, `SKILL-BACKLOG.md`, `STATUS.md`).
  - Kept the 3 docs referenced directly by code/build/licenses: `docs/STAGE32.md`, `docs/SKILLS-ARCHITECTURE.md`, `docs/THIRD-PARTY.md` (plus `third_party/*` and `app/Eychi/Fonts/OFL-Inter.txt`).
- **Removed 23 bulky duplicate `REVIEW/*-check.log` files** (~5 MB) while keeping every `REVIEW/part-*.md` and `REVIEW/part-*.diff` for Claude review.
- **Updated `README.md`** folder table to match the cleaned layout.
- **Zip excludes:** `bin/`, `obj/`, `asr/`, `.git/`, `*.log`, `*.zip` (no secrets, no keys, no model weights, no build artifacts).

---

## 6. Known Risks, Tradeoffs & Items for Claude to Scrutinize

1. **`ToolRunner.cs:91-92` (`find_files` exemption):** `list_folder` and `find_files` wrap results in `FileTools.UntrustedMark` but intentionally do **not** set `ctx.ReadOutsideText = true` so folder tidying doesn't prompt on every move. `file_operation` `delete`/`move`/`rename`/`bulk` still always call `ctx.Ask(...)`, and `open_item` with `?`/`#`/`mailto:` is gated only when `ReadOutsideText == true`. Worth checking whether `find_files` with `content: true` or instruction-like filenames should taint.
2. **Parts 18–20 & 22 are pure core modules (not yet wired to `ToolRegistry` / UI buttons):** Kept out of `ToolRegistry.Standard()` because `AgentStageTests.cs` pins the exact catalog and `Guarded` list. UI wiring in `TeacherPanel.cs` / voice commands still needs to happen before teacher beta.
3. **Parts 23–24 awaiting user approval:** No server, auth, payment, or delete-my-data implementation exists yet. Must not ship to external teachers without Part 23 (no API key on client) and Part 24 (privacy + Uzbekistan O‘RQ-547 Art. 27¹ lawyer check).
4. **Part 25 signing & manifest authenticity:** `UpdateManager` checks HTTPS + SHA-256, not yet Authenticode/Ed25519 manifest signature; `tools/installer/eychi.iss` has a real-cert `signtool` hook but no cert provisioned. Also verify `stagedDir`/`backupDir`/`currentDir` stay on the same volume for atomic `Directory.Move`.
5. **Part 8 cleanup question:** `AgentEngine.cs` still keeps `bool thinking = false` and passes it to `Ask(ct, thinking)` (always `false`), and `SseAccumulator` / `DeepSeek.Payload` still support `thinking: true`. Ask Claude whether to keep that plumbing dormant or remove it completely.
6. **PC-only checks still pending:** Full list in `TEST-ON-PC.md` (especially Part 4 20-sentence pause test, Part 6 cold-start R2R measurement, Part 9 DPI scaling, Part 11 scanned Uzbek PDF OCR accuracy, Part 12 50-file UI undo, Part 14 `ANY-APP-TEST-LIST.md`, Part 15 10 real sites, Part 18–20 real teacher papers / eMaktab ToS, Part 21 live multi-frame image request, Part 26 live web prompt injection).
7. **Notice in local test folder:** `%LOCALAPPDATA%\Eychi` (NOT in this zip) still had old `gemini-live.log`, `model.gemini.txt`, `model.groq.txt`, `provider.txt` from earlier 2026-12-15/24 experiments — harmless leftovers outside the repo, not included in the zip.

---

## 7. Security Audit Notes (Part 26)

- **Repo secret scan (`git ls-files`):** 0 real secrets (only synthetic test strings in `MoreTests.cs`, `OpenSkydiveTests.cs`, `Phase1Tests.cs`, `UpdateSecurityTests.cs`).
- **Local log scan (`%LOCALAPPDATA%\Eychi\*.log`):** 0 matches in `activity.log`, `voice.log`, `crash.log`, `asr.log`, `vision.log`. (`*.key` files were never read.)
- **Prompt injection & guards:** Automated `p26` tests confirm hostile documents taint `ReadOutsideText`, all 9 guarded tools ask & refuse cleanly, `open_item` with query-string URL asks & refuses after hostile text, `file_operation delete` asks & refuses unconditionally even in `Autonomy.Auto`, `read_file` refuses `deepseek.key` even with `AllowGate`, and `Redact.Scrub` removes `sk-`, `AIza`, `gsk_`, `Bearer`, URL passwords, and `api_key`.

---

## 8. Final Verification

- Command: `dotnet build app\Eychi\Eychi.csproj -c Release` + `dotnet run --project tests\Eychi.Tests`
- Result: **`BUILD=0`, `TEST=0`, `0 Warning(s)`, `0 Error(s)`, `ALL PASS`** (verified after the `UpdateManager.cs` warning fix and doc cleanup).
- Git history: `94dfa83` (baseline) → `187c58c` (Part 8 live fix) → cleanup + `did.md` commit.

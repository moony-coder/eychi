# Eychi: plan to production

Written 26 December 2026. Base code: `Eychi-loopfix2.zip`.

## How to use this file

Do one part at a time, in order. To work on a part, upload the latest project zip and this file, then say: **“Do Part N.”**

For each part: make the change, run `check.bat`, run the part’s test on your PC, write the result in the log at the bottom, then commit. If a test fails, stay on that part.

**Rules for every part**

- A new feature gets a test in `tests/Eychi.Tests`.
- Anything that sends, deletes, pays or submits asks first.
- “Done” needs proof from the screen or the file, not the model’s words.
- Passwords are never typed by Eychi.

## Where Eychi should win

Uzbek voice, low cost and teachers’ daily work. Big companies already ship general computer agents, so “does everything” is a weak selling point.

---

## Stage A: Know where you stand

### Part 1. Check the loop fixes on a real PC
- **Do:** `check.bat`, `install.bat`, `ask-eval.bat`.
- **Test:** a task that used to loop, a checkbox click, Enter in an empty field, a vague request.
- **Done when:** it builds, stops and asks instead of looping, and you have the `ask-eval` score.

### Part 2. Measure
- **Do:** run the 12 tasks in `tools/bench/tasks.json`, then `tools\bench\report.ps1`. Add 8 tasks: 2 file, 2 browser, 2 Telegram, 2 unknown app.
- **Record:** success (checked by you), seconds, AI calls, cost, wrong clicks, loops.
- **Done when:** `bench-results.csv` is saved as your baseline. Repeat it after every stage.

## Stage B: Speed

### Part 3. More instant commands
- **Do:** group requests in `tasks.jsonl` where `Path` is `ai`. Move the frequent, unambiguous ones into `FastPath.cs`.
- **Careful:** nothing that sends or deletes. A wrong instant action is worse than a slow one.
- **Done when:** those commands use 0 AI calls and similar phrases don’t trigger them.

### Part 4. Shorter wait after speaking
- **Now:** a normal sentence waits 850 ms of silence; a recognised complete command waits 260 ms (`VoiceBrain.cs`).
- **Do:** recognise more complete commands. Keep 850, because 550 cut people off.
- **Done when:** common commands start faster and 20 spoken test sentences are not cut.

### Part 5. Faster follow-ups (D3)
- **Now:** in a voice session, reading the screen ahead only starts if you say “Eychi”. The tests mark this as a known defect.
- **Do:** start it for any accepted command in a session. Not for noise, lesson mode or while busy.
- **Done when:** the three D3 `XFAIL` lines become normal passes.

### Part 6. Faster startup
- **Do:** set `PublishReadyToRun` and publish for `win-x64` in `install.bat` (`--self-contained false`).
- **Test:** time 5 cold starts before and after.
- **Done when:** the gain is measured. The app gets bigger; drop the change if the gain is tiny.

## Stage C: Fewer mistakes

### Part 7. Check the goal
- **Do:** for multi-step tasks, the model states what success looks like (file exists, text is in the document, message is in the chat). The app checks it. Extend `DoneCheck.cs` and `FileVerifier.cs`.
- **Done when:** a deliberately failed task is never reported as done.

### Part 8. Think only when stuck
- **Do:** turn DeepSeek thinking on after a dead click or an error, off again after progress.
- **Important:** with thinking on and tools in the request, DeepSeek requires `reasoning_content` to be [sent back in later requests](https://api-docs.deepseek.com/guides/thinking_mode/), or it returns error 400. Your code does not do this yet. Change `SseAccumulator.cs`, the history, the compactor and `DeepSeek.cs` together.
- **Done when:** no 400 errors in a long task, and the bench shows better success for an acceptable cost. Otherwise remove it.

### Part 9. Numbered screenshots
- **Do:** when Windows lists few controls, draw numbers on likely targets (OCR text boxes first) and let the model click a number.
- **Limit:** icons without text need another detector; leave them as coordinates for now.
- **Done when:** wrong clicks drop on the unknown-app tasks.

## Stage D: Files

### Part 10. Find the right file
- **Now:** `find_files` matches file names only.
- **Do:** forgive Uzbek apostrophes and small typos, add date filters (“yesterday’s”), and search inside files using the Windows Search index.
- **Done when:** 10 real “find my file” requests succeed. Two matches means it asks.

### Part 11. Read more kinds of files
- **Do:** OCR for scanned PDFs and photos, and clear messages for locked or unsupported files.
- **Done when:** a scanned Uzbek page is read, with unclear parts flagged.

### Part 12. Safe bulk work
- **Do:** before renaming or moving many files, show the list, then allow one undo (you already have `Journal.cs`).
- **Done when:** 50 test files are organised and fully restored.

## Stage E: Any app and the web

Use this order for every action: **program interface (Office, files) → keyboard shortcut → Windows accessibility tree → screenshot and mouse.** Microsoft’s [UFO²](https://microsoft.github.io/UFO/ufo2/overview/) agent also prefers program interfaces and keeps clicking as the fallback.

### Part 13. Per-app notes
- **Do:** short notes for Telegram, Chrome, Word, Excel and Explorer (shortcuts, known traps), loaded only when that app is in front.
- **Done when:** fewer AI calls on those apps.

### Part 14. Hard cases
- **Do:** handle pop-ups, loading screens, apps run as administrator (say so, don’t retry), and two buttons with the same name.
- **Test:** `ANY-APP-TEST-LIST.md`. “Wrong click” matters most.

### Part 15. Browser reliability
- **Do:** test your own browser tool on real sites: login hand-over, upload, download, tables, new tabs.
- **Playwright MCP:** don’t add it now. You already drive Chrome yourself with page element references, so it would duplicate that and add Node.js and more tokens. Microsoft itself notes its [command-line version is leaner](https://github.com/microsoft/playwright-cli) for coding agents. Look at it again only if a specific site keeps failing.
- **Done when:** 10 real web tasks pass, using Eychi’s own browser profile.

## Stage F: Teacher value

### Part 16. Ask before building
- **Do:** ask 5 teachers or tutors for real tasks and sample papers (names removed). Ask what they would pay for.
- **Done when:** you know which of Parts 18–20 matters most. Reorder them if needed.

### Part 17. Teacher mode
- **Do:** one onboarding question. Teachers see three buttons: **Check papers, Fill journal, Make materials.** Remove the timer and classroom games from the front.

### Part 18. Check papers
- **Do:** phone photos → answers → score → mistake analysis → Excel gradebook → practice sheet.
- **Start with** multiple choice. Handwritten answers come later.
- **Safety:** unclear answers are shown to the teacher, never guessed.
- **Done when:** on 30 real papers, every wrong mark was either correct or flagged.

### Part 19. Fill eMaktab
- **Do:** Excel → preview → fill the journal; the teacher presses Save.
- **First:** check eMaktab’s rules allow this, and test with one class.
- **Done when:** 30 grades match exactly.

### Part 20. Parent messages and mock exams
- **Do:** draft per-student results for Telegram (teacher approves each batch), and make exam variants with answer keys.
- **Done when:** a tutor uses the result without rewriting it.

## Stage G: Teach by showing

### Part 21. Record voice and screen
- **Do:** timestamp your words; capture a picture on click, on “bu / shu / this” and on screen change; circle the pointer; send them in time order. Mask password fields.
- **Note:** DeepSeek V4.1 Flash takes images, not video. Your code keeps only the newest screenshot, so this needs a change.

### Part 22. Show once, repeat later
- **Do:** save a recording as a named skill. Show the steps for approval. If the screen differs on replay, stop and ask.

## Stage H: Production

### Part 23. Server for keys and payment
- Teachers won’t create a DeepSeek key. Build a small server with accounts, usage limits and payment. The real key stays on the server.
- **Done when:** a new user works without any key, and a limit stops overuse.

### Part 24. Privacy
- Say clearly what leaves the PC (screen text, screenshots, files). Add delete-my-data. Check Uzbekistan’s personal data law with a lawyer, especially for students’ data.

### Part 25. Install and update
- One installer, code signing, automatic updates with rollback, opt-in crash reports.
- **Done when:** a teacher installs on a clean PC without your help.

### Part 26. Security check
- Try hostile text in web pages and documents (“delete all files”). Confirm Eychi asks or ignores. Check logs hold no secrets.

### Part 27. Beta, then release
- 5–10 teachers. Track success rate, loops, wrong clicks and cost per user per day.
- **Suggested release bar:** 9 of 10 bench tasks succeed, no unapproved send or delete, no crash in a week.

---

## Progress log

| Part | Date | Result on PC | Bench success | Notes |
|---|---|---|---|---|
| 1 | 2026-12-26 | Pending (human) | — | Checklist in `REVIEW/part-1.md` |
| 2 | 2026-12-26 | Pending (human) | — | Checklist in `REVIEW/part-2.md` |
| 3 | 2026-12-26 | Code done, PC test pending | — | `FastPath.cs` + `tasks.jsonl` gaps + negative tests |
| 4 | 2026-12-26 | Code done, PC test pending | — | Kept `850 ms`; more closed commands at `260 ms` |
| 5 | 2026-12-26 | Code done, PC test pending | — | Fixed all 3 D3 `XFAIL`s (`EYCHI_STRICT_DEFECTS=1` pass) |
| 6 | 2026-12-26 | Code done, PC test pending | — | R2R `win-x64`: 29.14 → 32.75 MB (+3.61 MB); `tools/bench-startup.ps1` |
| 7 | 2026-12-26 | Code done, PC test pending | — | Goal checks in `DoneCheck`/`FileVerifier`/`PlanTools` |
| 8 | 2026-12-26 | **Disabled after PC test** | — | Live API returned HTTP 400 (`reasoning_content`) 8× on mid-turn `think: on`; turned off in `AgentEngine.cs`, kept `RECOVERY`/`LOOP`/`STALL` |
| 9 | 2026-12-26 | Code done, PC test pending | — | OCR Set-of-Mark badges + `mouse_click mark:N` |
| 10 | 2026-12-26 | Code done, PC test pending | — | Apostrophe/typo/date/content + Windows Search index |
| 11 | 2026-12-26 | Code done, PC test pending | — | Offline Windows OCR for scanned PDFs/photos + clearer errors |
| 12 | 2026-12-26 | Code done, PC test pending | — | `file_operation` `bulk`: preview + 50-file single undo |
| 13 | 2026-12-26 | Code done, PC test pending | — | Per-app notes (`AppNotes.cs`) loaded at tail only when active |
| 14 | 2026-12-26 | Code done, PC test pending | — | Admin/hung/loading/popup/duplicate handling (`HardCases.cs`) |
| 15 | 2026-12-26 | Code done, PC test pending | — | Download events, upload verify, delayed tabs, 2FA/CAPTCHA notices |
| 16 | 2026-12-26 | Pending (human) | — | Checklist in `REVIEW/part-16.md` (5 teacher interviews) |
| 17 | 2026-12-26 | Code done, PC test pending | — | Teacher onboarding question + 3 front actions (`TeacherPanel.cs`) |
| 18 | 2026-12-26 | Code done, PC test pending | — | `PaperChecker.cs`: MCQ grading, flags unclear, Excel + practice `.docx` |
| 19 | 2026-12-26 | Code done, PC test pending | — | `EmaktabBridge.cs`: ToS reminder, preview, `PressSave: false` |
| 20 | 2026-12-26 | Code done, PC test pending | — | `ParentAndExam.cs`: approval-gated Telegram drafts + shuffled variants |
| 21 | 2026-12-26 | Code done, PC test pending | — | `TeachRecording.cs`: interleaved frames, pointer circle, password masking |
| 22 | 2026-12-26 | Code done, PC test pending | — | `RecordedSkills.cs`: approval preview + window/control-verified replay |
| 23 | 2026-12-26 | Design proposed (awaiting approval) | — | Proposal & open decisions in `REVIEW/part-23.md` (no code, no secrets) |
| 24 | 2026-12-26 | Design proposed (awaiting approval) | — | Privacy & O‘RQ-547 lawyer checklist in `REVIEW/part-24.md` (no code) |
| 25 | 2026-12-26 | Code done, PC test pending | — | `UpdateManager.cs` SHA-256/rollback, crash scrubbing, `eychi.iss` template |
| 26 | 2026-12-26 | Code done, PC test pending | — | `Redact.cs` (`AIza`/`gsk_`), 15 prompt-injection/guard tests, clean scans |
| 27 | 2026-12-26 | Pending (human) | — | Beta plan & release bar checklist in `REVIEW/part-27.md` |

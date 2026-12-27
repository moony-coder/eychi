# Part 15: Browser reliability

## What changed and why
Hardened Eychi's existing CDP browser controller (`BrowserSession.cs`) — without adding Playwright MCP or Node.js — across the five reliability areas in the plan: login/2FA/CAPTCHA hand-over, file upload verification, download tracking, delayed new-tab tracking, and keeping existing table reading intact.

Changes:
- `app/Eychi/Core/BrowserSession.cs`:
  - **Download tracking**: best-effort `Browser.setDownloadBehavior` (`behavior: "allow"`, `downloadPath: Paths.Downloads`, `eventsEnabled: true`) on `Attach` (never fails `Attach` if unsupported). Listens to `Browser/Page.downloadWillBegin` and `downloadProgress` (`completed` / `canceled`), strips directory components via `Path.GetFileName` (prevents spoofed paths), and flushes `[download ...]` lines alongside dialogs in `Capture()` and `Act()`.
  - **Upload verification**: after `DOM.setFileInputFiles`, checks `this.files.length`; if `0`, throws a clear `ToolException` instead of falsely reporting `[ok] upload`.
  - **Delayed new tabs**: calls `FollowTabs(known, ct)` inside `Act()`'s 600 ms late-effect wait loop so delayed `target="_blank"` / `window.open()` tabs are followed instead of reporting `[no-change]`.
  - **Login, 2FA, and CAPTCHA hand-over**: expanded `Capture()` sign-in detection to cover `current-password`, `new-password`, `otp`, and `2fa` inputs, and added explicit CAPTCHA widget detection (`recaptcha`, `hcaptcha`, `turnstile`) instructing Eychi to stop and hand over to the user (never solve or bypass).
- `tests/Eychi.Tests/BrowserTests.cs`: added 6 tests with a fake CDP host covering sign-in/2FA hand-over, CAPTCHA stop-and-ask, download completed/canceled lifecycle with filename sanitization, rejected upload (`files.length == 0`), accepted upload (`files.length == 1`), and delayed new-tab tracking.

## Files changed
- `app/Eychi/Core/BrowserSession.cs`
- `tests/Eychi.Tests/BrowserTests.cs`
- `TEST-ON-PC.md`
- `EYCHI-PLAN.md`
- `REVIEW/part-15.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC / live Chrome)
- Running 10 real web tasks on Eychi's Chrome profile (see checklist in `TEST-ON-PC.md`): login hand-over, file upload, file download, multi-page tables, new tabs/popups, and CAPTCHA stop-and-ask.
- Confirming Chrome accepts `Browser.setDownloadBehavior` on the target Chrome version (note: CDP sometimes emits `Page.downloadWillBegin` instead of `Browser.downloadWillBegin` — both are handled).
- Running `BrowserE2ETests` against real Chrome.

## Uncertainties
- Some custom JS uploaders clear `input.files` synchronously after copying the file into `FormData` / XHR state. If a real site triggers a false `"did not accept"` error, inspect whether the upload actually succeeded on the page before retrying.
- `document.body.innerText` handles standard HTML tables well; test complex virtualized tables (e.g., Google Sheets / large dashboards) on a real PC before deciding whether Playwright CLI is needed.

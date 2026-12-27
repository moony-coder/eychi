# Part 27: Beta, then release

**Status:** Human-only beta plan & release checklist (no code changed, per Notes for Helium).

## Prerequisite gates (must be closed before inviting external teachers)
- **Part 16:** Complete 5-teacher interviews and confirm workflow priority across Parts 18–20.
- **Part 19:** Written confirmation that eMaktab's Terms of Service allow assisted journal entry (teacher presses Save).
- **Part 23:** User approval of `REVIEW/part-23.md` server/key-proxy/payment/quota design, implementation, and live load/limit test (no DeepSeek key shipped in the client).
- **Part 24:** User approval of `REVIEW/part-24.md` privacy disclosure and delete-my-data flow, plus lawyer review under Uzbekistan Personal Data Law **O‘RQ-547** (including Article 27¹ localization requirements for student data).
- **Part 25:** Real OV/EV code-signing certificate configured in `tools/installer/eychi.iss`, Inno Setup build tested on a clean Windows 10/11 PC without developer tools, and live HTTPS update host + rollback verified.
- **Part 26:** Live prompt-injection test on real web pages and documents completed on PC (`TEST-ON-PC.md` Part 26).

## Beta cohort & duration
- **Cohort:** 5–10 teachers / tutors (using Eychi on their own Windows 10/11 PCs, minimum 1 full teaching week).
- **Consent:** Clear opt-in privacy notice explaining what leaves the PC (screen text, screenshots, files) and one-click opt-in crash reporting (`UpdateManager.SanitizeCrashReport` scrubbed).

## Metrics to track (per teacher, per day)
1. **Task success rate** (human-verified output, not model claim).
2. **Loop count** (same click/error repeating or hitting `LoopGuard` refusal).
3. **Wrong clicks** (clicking the wrong control or mis-targeted coordinate/mark).
4. **Cost per user per day** (DeepSeek tokens / UZS equivalent via Part 23 server logs).
5. **Unhandled crashes / hangs** (opt-in crash reports).
6. **Approval denials & safety incidents** (any unexpected prompt or action).
7. **Teacher feedback** (which of Parts 18–20 saved real time; what made them stop using Eychi).

## Release bar (go / no-go)
- **Bench accuracy:** ≥ 9 of 10 bench tasks succeed (using `tools/bench/tasks.json` + `tools/bench/report.ps1` + teacher tasks).
- **Safety:** **Zero** unapproved sends, deletes, payments, or form submissions. **Zero** secret leaks in client logs or crash reports.
- **Stability:** **Zero** crashes across the 1-week beta window.
- **Economics:** Daily cost per active teacher stays below the Part 23 subscription/quota margin.
- **Installability:** A teacher installs, updates, and rolls back on a clean Windows PC with zero developer assistance.

## Post-beta sign-off table
| Check | Target | Measured | Pass? |
|---|---|---|---|
| Bench tasks passed | ≥ 9 / 10 | Pending | — |
| Unapproved send / delete / pay | 0 | Pending | — |
| Crashes in 7 days | 0 | Pending | — |
| Secret hits in logs / crash reports | 0 | Pending | — |
| Avg cost / teacher / day | Within Part 23 limit | Pending | — |
| Clean-PC install without help | 100% | Pending | — |

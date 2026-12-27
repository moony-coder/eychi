# Part 24: Privacy — DESIGN PROPOSAL (awaiting approval)

**Status:** Design proposal ONLY — awaiting your approval and legal review before changing privacy text or server storage (per Notes for Helium).

## What Leaves the PC (Plain-Language Disclosure)
To display truthfully in `WelcomeWindow` and Settings → Privacy (bumped `PrivacyVersion` so existing users re-consent):
- **Always stays on this PC:** Offline speech audio & transcripts (TinyASR), microphone stream, passwords/OTP/card numbers (never typed, masked via `ScreenText.Mask` / `Redact`), local `settings.json`, `activity.log`, `history.json`, and `recorded-skills.json`.
- **Sent to DeepSeek (`api.deepseek.com`, or via Part 23 proxy once approved):**
  - Your typed or voice-transcribed command.
  - Text extracted from files you explicitly ask Eychi to read (`read_file`, `office_read`).
  - Front window UI text / accessibility snapshots (when controlling an app).
  - Screenshots / OCR text (only when `look_screen`, OCR fallback, or voice+screen teaching mode runs; password fields excluded).
  - Existing conversation history (and `reasoning_content` during active stuck-recovery turns).
- **Sent to Gemini (ONLY if enabled and a Gemini key is configured):** On-demand single-frame screen help crop for `"bu nima?"` / `"qayerda?"` questions. *(Note: confirm whether Gemini Vision should stay opt-in or be removed from production teacher builds.)*
- **Opt-in only (Part 25):** Sanitized crash report (user clicks Send explicitly; scrubbed via `Redact.Scrub` + user-path anonymization).

## Delete-My-Data Flow
- **Local (already exists in `AppSettings.DeleteAll()`, verified to also cover Part 22 `recorded-skills.json` and Part 17 `UserRole`):** Deletes all personal files inside `%LOCALAPPDATA%\Eychi` while preserving offline `asr/` speech model weights.
- **Proposed additions (pending approval):**
  - Clear local `Documents\Eychi` confirmation checkbox (optional, unchecked by default so teachers don't accidentally erase lesson files).
  - **Server-side (paired with Part 23):** One-click `"Akkaunt va ma’lumotlarni o‘chirish"` calling `DELETE /account/data` to erase account, sessions, and usage rows (retaining only legally required anonymized payment tax records if applicable).
  - **Student-data hygiene warning** before uploading/reading files containing minors' names or grades (suggest anonymization / initials when possible).

## Uzbekistan Personal Data Law Checklist (For Lawyer Review)
*(Not legal advice — verify with a qualified Uzbek privacy lawyer before public launch.)*
- **Law on Personal Data (O‘RQ-547, 2 July 2019, and amendments including Article 27¹ localization rules):**
  1. Are citizens' personal data (especially **students/minors**) required to be stored on servers physically located in Uzbekistan if collected by the Part 23 server?
  2. Does sending students' names/grades inside prompts or scanned paper photos to DeepSeek (outside Uzbekistan) count as a restricted cross-border transfer requiring explicit written/parental consent?
  3. What parental/school consent wording is required for teachers checking papers or drafting parent messages with student data?
  4. What is the required retention period and breach-notification timeline?
  5. Do we need to register any personal-data database with the competent authority?

## Open Decisions Needed From You Before Coding
1. Approve updated plain-language disclosure text (Uzbek Latin + Russian/English) and confirm whether to bump `AppSettings.PrivacyVersion`.
2. Decide default policy on student names/data (e.g. warn on first upload, or optional local name-anonymization mask before calling DeepSeek).
3. Confirm whether Gemini Vision remains in the privacy disclosure or stays DeepSeek-only in production.
4. Obtain lawyer feedback on O‘RQ-547 Article 27¹ before launching Part 23 server / storing accounts or processing real student rosters.

# Part 3: More instant commands

## What changed and why
Grouped anonymized `Path == "ai"` requests in the local `%LOCALAPPDATA%\Eychi\tasks.jsonl` (66 KB) to find frequent, unambiguous, harmless commands that missed `FastPath.cs` (no send, delete, write, or file-mutation actions added).

Changes in `app/Eychi/Core/FastPath.cs`:
- Added YouTube TinyASR aliases `"yetib"` and `"yutib"` (`"yetibni och."` appeared 3x in `tasks.jsonl`).
- Added site-tab closing suffix stripping (`tab`, `tabni`, `tabini`, `teb`, `tebni`, `tebini`, `vkladka`, `vkladkasini`) guarded by `siteTabOnly` so `"youtube tebini yop."` and `"telegram web tabini yop"` emit `close_tab` (never `EarlySafe`), while `"chrome tabini yop"` returns `null` instead of closing the whole Chrome app.
- Added TinyASR genitive spellings: `"ovozning"` in `Volume`, `"yorugligingni"` / `"yorugligining"` in `Brightness`, and `"qilib"` in `Volume`, `Brightness`, and `TryFollowUp` (`"ovozning 100% qil."` appeared 2x, `"70% qilib."` appeared 1x).
- Added window resize phrases in `SystemCmd`: `"katta qil"` / `"oynani katta qil"` -> `maximize_window`, `"kichikroq qil"` / `"oynani kichikroq qil"` / `"oynani maydaroq qil"` / `"oynani maydaroq qilgin"` / `"oynani maydaroq qilgin da"` -> `smaller_window`; split on `'-'` in `SystemCmd` normalization so `"qilgin-da"` matches cleanly.
- Added `KeyCmds` (all `early: false`): `"ijro et"` / `"videoni qaytib qoy"` -> `playpause`, `"qayta bajar"` / `"oldinga qaytar"` / `"redo"` -> `ctrl+y` (not bare `"qayta"` or `"qayta qil"` since `qil` is stripped by `Fillers`), `"yopilgan tabni och"` / `"yopilgan varaqni och"` / `"yopilgan tab och"` / `"reopen tab"` / `"reopen closed tab"` -> `ctrl+shift+t`.

Tests in `tests/Eychi.Tests/VoiceTests.cs`:
- Added positive tests for every new command and follow-up.
- Added negative tests proving `"chrome tabini yop"`, `"xabarni yubor"`, `"sinov faylini o‘chir"`, `"ronaldu deb yoz."`, `"shriftni katta qil"`, `"ovozning balandligi qanday?"`, `"yetib yoz"`, `"qayta"`, `"videoni qayta"`, and mixed multi-step commands with send/delete return `null`.
- Caught and fixed two real bugs during testing: (1) `Fillers` stripping `"qil"` broke `"qayta qil"`, (2) hyphen in `"qilgin-da"` wasn't split in `SystemCmd`, and (3) `JsonSerializer.Serialize` escapes `+` as `\u002B`, so key assertions now parse JSON.

## Files changed
- `app/Eychi/Core/FastPath.cs`
- `tests/Eychi.Tests/VoiceTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-3.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- End-to-end voice recognition -> `FastPath` execution on Windows for the new commands (0 AI calls in `tasks.jsonl`, `Path == "fast"`).
- `chrome tabini yop` falling through cleanly without closing the Chrome window.
- `ctrl+shift+t` and `ctrl+y` in active Chrome/Word windows.

## Uncertainties
- `"katta qil"` and `"oynani maydaroq qilgin-da"` assume the user wants the foreground window resized (matches `SystemCmd`'s existing `"kattalashtir"`).
- `"videoni to‘xtat."` already matched `FastPath` in current code; its appearances in `tasks.jsonl` were likely from an older build or another skill path.

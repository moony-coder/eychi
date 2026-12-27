# Eychi skills: the app does the work, DeepSeek only chooses

## How one command flows
1. **Phrase match** (free, instant): `SkillRegistry.Match` knows the wording -> run.
2. Else the old **FastPath / Replay** (free).
3. Else, if a skill keyword is present, **one small DeepSeek call** (`SkillRouter`) picks skills.
4. Else the old **agent loop** (slow, flexible). It also takes over if a skill could not touch anything.

Every skill: DO (call existing tools) -> PROVE (read the result back) -> the app writes the sentence.

| Status | Meaning | Answer |
|---|---|---|
| Verified | read back and correct | "done", with the real value |
| Unverified | steps ran, cannot read back | "I tried, cannot confirm" |
| Failed | touched something, did not work | says it failed |
| NotStarted | nothing touched | agent loop takes over |

Switch off the whole layer: environment variable `EYCHI_SKILLS=0`.

## Folders
    app/Eychi/Core/Skills/
      Skill.cs          types
      SkillRun.cs       call tools, wait for proof
      SkillRegistry.cs  phrase matching
      SkillRouter.cs    the one small AI call
      SkillExecutor.cs  run steps, stop at first problem
      Library/          one file per app (YouTube, Media, App are written)
    tests/Eychi.Tests/SkillTests.cs

## Rules for every skill
1. Use tools through `run.Call`. Never call Windows from a skill: safety questions live in the tools.
2. Never return Verified without reading something back. If there is nothing to read, return Unverified.
3. Prefer, in order: Windows API -> UI Automation by exact control name -> keyboard shortcut -> OCR -> mouse coordinates.
4. Wait for a condition (`run.Until`), never a fixed sleep.
5. Never type into a field you have not identified. Use `exact = true`.
6. Nothing that sends, deletes, pays or posts is repeated or retried automatically. It asks first.
7. Phrases match the whole command, in en/uz/ru. A wrong match is worse than no match.
8. Arguments come from the user's words only, never from screen text.
9. A new skill comes with tests: match, success, no-proof, broken tool.

## Hard problems (need design before code)
| Problem | Plan |
|---|---|
| Unknown or new apps | A generic skill set: `ui.press(name)`, `ui.type(field, text)`, built on screen_snapshot/act, proof = the window changed as expected. |
| Apps with no readable controls (games, some custom apps) | OCR, then look_screen. These stay slow and less reliable. |
| Two controls with the same name | Rank by role, position, visibility; ask if still unsure. |
| Window titles and control names differ by language | Keep a list of known names per skill; test on your Windows language. |
| Keyboard layouts (Russian/Uzbek) | Type text as Unicode (already done); prefer clicking a named control over letter/symbol shortcuts. |
| External monitor brightness | Add DDC/CI (dxva2.dll) as a second method behind `IBrightness`. Some monitors refuse. |
| Play/pause is a toggle | Read the real state from Windows media sessions (GlobalSystemMediaTransportControls), then press only if needed. |
| Admin windows | A normal app cannot control them. Say so. |
| Sign-in, captcha, passwords | Hand over to the user. |
| Too many skills for the router | Above about 40 skills, send only the skills whose keywords match. |

## Not proven yet
The skill core is tested with a pretend PC on Linux. It has NOT run on Windows. YouTube, the "/" key, and the
volume bar need real tests. No claim of "no problems" is possible for software that controls other apps:
apps change. The design makes failures visible instead of hidden.

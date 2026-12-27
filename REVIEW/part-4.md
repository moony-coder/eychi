# Part 4: Shorter wait after speaking

## What changed and why
Kept `NormalEndSilenceMs = 850` (and fixed a subtle bug where `_endSilenceMs` initialized to `550` before the first `BeginPhrase()` call). Expanded `EarlyIntent` to recognise additional closed, complete commands outside `FastPath` so the segmenter ends the phrase after `CompleteEndSilenceMs = 260 ms` without firing early before final decode.

Changes:
- `app/Eychi/Core/VoiceBrain.cs`: changed initial field value `_endSilenceMs = 550` -> `850` so it matches `NormalEndSilenceMs`.
- `app/Eychi/Core/Instant.cs`: extracted `IsTimeOrDateQuestion(string request)` (intentionally excludes arithmetic like `12 + 3` because the speaker may still say `12 + 34` or `12 + 3 * 5`).
- `app/Eychi/Core/Skills/SkillRegistry.cs`: added `IsCompleteNoArgMatch(string request)` matching only single-step skills with `Args.Length == 0` (no free-text slots that could cut someone off mid-sentence).
- `app/Eychi/Core/EarlyIntent.cs`: returns `new EarlyVerdict(true, false, null)` (`Complete = true`, `Fire = false`) when `Instant.IsTimeOrDateQuestion`, `VoiceBrain.IsEndSession(command, true)`, `LessonSession.IsStart`, `TeacherKit.Match != null`, or `Skills.IsCompleteNoArgMatch` matches.
- `tests/Eychi.Tests/Stage33Tests.cs`: added 28 positive and negative tests covering `NormalEndSilenceMs == 850`, initial `EndSilenceMs == 850`, 10 complete non-early phrases, 15 unfinished sentences staying at 850 ms, and continuing a complete phrase returning `EndSilenceMs` to 850 ms.

## Files changed
- `app/Eychi/Core/VoiceBrain.cs`
- `app/Eychi/Core/Instant.cs`
- `app/Eychi/Core/Skills/SkillRegistry.cs`
- `app/Eychi/Core/EarlyIntent.cs`
- `tests/Eychi.Tests/Stage33Tests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-4.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- Speaking 20 natural Uzbek/English sentences (including pauses for breath, arithmetic like `12 + 3 * 4`, and multi-part commands) into the real microphone to confirm none are cut off.
- Measuring response latency on `"soat necha"`, `"doskani och"`, `"5 daqiqalik taymer"`, `"yopilgan tabni qayta och"`.

## Uncertainties
- `EarlyIntent` evaluates `SkillRegistry.Standard()` regexes once per partial decode (compiled lazily once via static field); verify zero noticeable CPU impact on low-end laptops.
- Multi-part commands joined by `va`/`keyin` intentionally remain at 850 ms so a speaker pausing before a 3rd part is not cut off.

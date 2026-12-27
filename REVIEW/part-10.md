# Part 10: Find the right file

## What changed and why
Upgraded `find_files` with Uzbek apostrophe forgiveness, Cyrillic/Latin transliteration, small typo tolerance, date filters (`today`/`yesterday`/`last_week`/`this_week`/`this_month`/`YYYY-MM-DD`/`bugun`/`kecha`), Windows Search index (`SystemIndex`) content search plus bounded `DocReader` fallback, and an explicit ambiguity reminder whenever 2+ files match.

Changes:
- `app/Eychi/Core/FileSearch.cs` (new):
  - `Normalize` + `QueryWords`: strips all apostrophe variants and transliterates Cyrillic via `FastPath.Translit`.
  - `ScoreName`: exact substring matches outrank typo matches (edit distance <= 1 for 5–7 chars, <= 2 for 8+ chars); short unrelated words never fuzzy-match.
  - `ParseDateFilter` + `MatchesDate`: supports English/Uzbek/Russian relative dates and ISO dates with exclusive end boundary.
  - `SanitizeIndexWords` + `QueryWindowsIndex`: late-bound ADODB query against `Provider=Search.CollatorDSO` (`SystemIndex`), strictly alphanumeric terms (no SQL injection), restricted to approved `roots` and filtered with `!Paths.IsSecret`. Gracefully falls back when ADODB or Windows Search is unavailable.
  - `SearchInsideFile`: bounded fallback using `DocReader.Read` (<= 5 MB, <= 60 files, 12 s budget).
  - `FormatMatches`: prints match origin (`index match` / `content match`) and appends `"[Multiple files match: ask the user which one they mean before opening, reading, or modifying it.]"` when `Count >= 2`.
- `app/Eychi/Core/FileTools.cs`: wired `FileSearch` into `find_files`, adding optional `date`, `after`, `before`, and `content` parameters. Existing `Paths.IsSecret` and `AllowOutside` protections are unchanged.
- `tests/Eychi.Tests/FileSkillTests.cs`: added 14 tests covering apostrophes, Cyrillic->Latin, typos, negative unrelated words, scoring priority, `kechagi` / exclusive end / `last_week` dates, SQL sanitization, content fallback, `date=yesterday`, and 2-match ask prompt.

## Files changed
- `app/Eychi/Core/FileSearch.cs` (new)
- `app/Eychi/Core/FileTools.cs`
- `tests/Eychi.Tests/FileSkillTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-10.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- Running 10 real "find my file" queries against Documents/Desktop/Downloads on Windows (including checking Windows Search index hits via `ADODB.Connection` on indexed `.docx`/`.pdf` files).
- Confirming latency when Windows Search Index service is disabled or paused (fallback completes within budget).

## Uncertainties
- `QueryWindowsIndex` uses late-bound COM `ADODB.Connection` so no new NuGet package (`System.Data.OleDb`) is added. Verify on Windows that `CONTAINS('"word1" AND "word2"')` returns expected rows and does not throw unexpected provider syntax errors on your locale.

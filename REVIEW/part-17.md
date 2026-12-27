# Part 17: Teacher mode

## What changed and why
Added a single onboarding question asking whether the user is a teacher or general user (`UserRole` saved in `AppSettings.cs`), and updated `TeacherPanel.cs` so teachers see three primary buttons on the front (**Testlarni tekshirish / Check papers**, **Jurnalni to‘ldirish / Fill journal**, **Materiallar yaratish / Make materials**) with timer and classroom games moved into a collapsed `Qo‘shimcha vositalar` expander.

Changes:
- `app/Eychi/Services/AppSettings.cs`: added `UserRole` (`"teacher"` | `"general"` | `""`) and `IsTeacher`.
- `app/Eychi/WelcomeWindow.xaml` & `WelcomeWindow.xaml.cs`: added `"Siz o‘qituvchimisiz?"` radio selector on the final onboarding page and persisted `app.Settings.UserRole` on completion.
- `app/Eychi/App.xaml.cs`: cleared `Settings.UserRole = ""` in `ResetVoiceAfterDeleteAll()`.
- `app/Eychi/Core/TeacherKit.cs`: added `FrontActions` (the 3 primary cards) plus `CheckPapersPrompt`, `FillJournalPrompt`, and `MakeMaterialsPrompt` (explicitly forbidding guessing unclear answers and forbidding pressing Save).
- `app/Eychi/Controls/TeacherPanel.cs`: promoted the 3 primary teacher buttons to a 3-column grid at the top; moved `Taymer`, `Kim javob beradi?`, `IELTS Speaking`, `Jamoalar hisobi`, and secondary prompt cards into a collapsed `Expander` (`Qo‘shimcha vositalar`). `StartTimer(int)` stays available for voice commands (`"5 daqiqalik taymer"`).
- `tests/Eychi.Tests/Stage63Tests.cs`: added 3 tests checking `FrontActions` contents, prompt safety rules, and `AppSettings.IsTeacher`.

## Files changed
- `app/Eychi/Services/AppSettings.cs`
- `app/Eychi/WelcomeWindow.xaml`
- `app/Eychi/WelcomeWindow.xaml.cs`
- `app/Eychi/App.xaml.cs`
- `app/Eychi/Core/TeacherKit.cs`
- `app/Eychi/Controls/TeacherPanel.cs`
- `tests/Eychi.Tests/Stage63Tests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-17.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- Visual layout and contrast of the onboarding radio buttons on `WelcomeWindow` Page 3 (verify scrollbar isn't cramped at 780x700).
- Visual layout of the 3-column primary cards and collapsed `Qo‘shimcha vositalar` expander inside `TeacherPanel`.
- Clicking each primary card switches to Chat and starts the corresponding prompt.

## Uncertainties
- `TeacherRoleRadio` defaults to checked on onboarding since teachers are the target audience; users can switch to `Oddiy foydalanuvchi` in one click.
- `HomeWindow` navigation can be further gated by `Settings.IsTeacher` once Part 16 teacher feedback confirms whether general users should hide the Teacher tab entirely.

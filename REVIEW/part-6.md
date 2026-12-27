# Part 6: Faster startup

## What changed and why
Enabled ReadyToRun compilation for framework-dependent `win-x64` publishes (`install.bat`) without affecting `make-release.bat` (`--self-contained true`). Added `tools/bench-startup.ps1` to measure 5 cold starts before/after on a real PC.

Changes:
- `app/Eychi/Eychi.csproj`: added `<PublishReadyToRun Condition="'$(RuntimeIdentifier)' == 'win-x64' And '$(SelfContained)' == 'false'">true</PublishReadyToRun>`.
- `install.bat`: changed `dotnet publish` line to include `-r win-x64 --self-contained false`.
- `tools/bench-startup.ps1`: PowerShell helper that launches a given `Eychi.exe` path 5 times, measures ms until `MainWindowHandle != 0`, prints folder size (MB) and median/avg/min/max.

## Measured publish comparison (this machine)
| Config | Exit | Publish time | Output size |
|---|---:|---:|---:|
| `win-x64 --self-contained false -p:PublishReadyToRun=false` | 0 | 6,647 ms | 29.14 MB |
| `win-x64 --self-contained false` (`PublishReadyToRun=true`) | 0 | 6,841 ms | 32.75 MB (+3.61 MB / +12.4%) |

First-ever R2R publish also downloads `microsoft.netcore.app.crossgen2.win-x64` once (cached in NuGet afterwards).

## Files changed
- `app/Eychi/Eychi.csproj`
- `install.bat`
- `tools/bench-startup.ps1`
- `TEST-ON-PC.md`
- `REVIEW/part-6.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- 5 cold starts before (`-p:PublishReadyToRun=false`) vs after (`PublishReadyToRun=true`) using `tools/bench-startup.ps1`. Per plan, revert if cold-start gain is tiny.
- Running `install.bat` end-to-end and launching from the Desktop shortcut on the target Windows PC.

## Uncertainties
- `bench-startup.ps1` measures until `MainWindowHandle != 0`, which approximates window creation (not WPF first-frame paint). Also test perceived time to first visible window manually.
- Notice `app/Eychi/asr/` was excluded by `.gitignore` and was not present in the zip; real PC publish size with `asr/` files included will be larger by the size of `tinyasr.dll`, `uz.tzf`, and `silero_vad.onnx`.

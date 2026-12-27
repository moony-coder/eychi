# Part 25: Install and update

## What changed and why
Added safe update verification and atomic rollback (`UpdateManager.cs`), opt-in crash-report scrubbing (stripping secrets, card numbers, user paths, and usernames), and an Inno Setup single-installer template (`tools/installer/eychi.iss`) with a documented code-signing hook (no fake/self-signed certs committed).

Changes:
- `app/Eychi/Core/UpdateManager.cs` (new):
  - `ParseManifest`: strictly requires valid semver `version`, `https://` URL (rejects HTTP), and 64-hex `sha256`.
  - `IsNewer`: safe `Version` comparison ignoring leading `v` and prerelease suffix.
  - `VerifySha256`: constant-time comparison via `CryptographicOperations.FixedTimeEquals`.
  - `ApplyWithRollback` & `Rollback`: atomic directory swap preserving `backupDir` and restoring automatically on move failure or failed post-update health check.
  - `SanitizeCrashReport`: scrubs API keys/tokens (`Redact.Scrub`), card numbers (`ScreenText.Mask`), user profile path, and username before any opt-in crash report leaves the PC.
- `tools/installer/eychi.iss` (new): Inno Setup 6 template creating a per-user x64 installer with Desktop/Start Menu shortcuts and clean uninstall, plus a commented `signtool` / `SignTool` hook for a real OV/EV code-signing certificate.
- `tests/Eychi.Tests/UpdateSecurityTests.cs` (new, registered in `Program.cs`): 8 tests verifying manifest parsing, HTTPS rejection, bad-hash rejection, SHA-256 verification/tamper detection, atomic swap + rollback, and crash-report scrubbing.

## Files changed
- `app/Eychi/Core/UpdateManager.cs` (new)
- `tools/installer/eychi.iss` (new)
- `tests/Eychi.Tests/UpdateSecurityTests.cs` (new)
- `tests/Eychi.Tests/Program.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-25.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC / signing cert)
- Compiling `tools/installer/eychi.iss` with Inno Setup 6 (`ISCC.exe`), signing `Eychi.exe` and the setup `.exe` with a real OV/EV certificate, and installing on a clean Windows 10/11 PC without developer help.
- Wiring `UpdateManager` to a live HTTPS release manifest host once Part 23/hosting is chosen.
- Confirming Windows SmartScreen accepts the signed installer.

## Uncertainties
- `UpdateManager` verifies SHA-256 over HTTPS; adding Authenticode / Ed25519 manifest signature verification before extracting updates is recommended once a release signing key is provisioned.
- Cross-volume `Directory.Move` is not atomic — ensure `stagedDir`, `backupDir`, and `currentDir` all sit under `%LOCALAPPDATA%\Eychi\bin`.

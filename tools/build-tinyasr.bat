@echo off
rem Builds app\Eychi\asr\tinyasr.dll on THIS PC (needs: git, Rust from rustup.rs, and Visual Studio Build Tools "Desktop development with C++").
rem Easier: use the GitHub workflow in .github\workflows\build-tinyasr.yml and download the DLL (see docs\STAGE32.md).
setlocal
cd /d "%~dp0.."
where git >nul 2>nul || (echo git topilmadi: winget install Git.Git & pause & exit /b 1)
where cargo >nul 2>nul || (echo Rust topilmadi: https://rustup.rs & pause & exit /b 1)
if exist "%TEMP%\tinyasr-src" rmdir /s /q "%TEMP%\tinyasr-src"
git clone --depth 1 https://github.com/dkaraush/tinyasr.git "%TEMP%\tinyasr-src" || (pause & exit /b 1)
powershell -NoProfile -Command "(Get-Content '%TEMP%\tinyasr-src\Cargo.toml') -replace 'crate-type = \[\"rlib\", \"staticlib\"\]','crate-type = [\"rlib\", \"staticlib\", \"cdylib\"]' | Set-Content '%TEMP%\tinyasr-src\Cargo.toml'"
pushd "%TEMP%\tinyasr-src"
cargo build --release --features c-api || (popd & pause & exit /b 1)
popd
if not exist app\Eychi\asr mkdir app\Eychi\asr
copy /y "%TEMP%\tinyasr-src\target\release\tinyasr.dll" app\Eychi\asr\tinyasr.dll
echo Tayyor: app\Eychi\asr\tinyasr.dll
pause

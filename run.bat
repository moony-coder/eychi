@echo off
setlocal
REM Eychi'ni ishga tushirish. Shu faylni ikki marta bosing.
dotnet --list-sdks 2>nul | findstr /r "^8\. ^9\. ^10\." >nul
if errorlevel 1 (
  echo .NET 8 SDK o'rnatilmoqda...
  winget install -e --id Microsoft.DotNet.SDK.8 --accept-source-agreements --accept-package-agreements
  echo Tugagach, bu oynani yopib run.bat ni qayta bosing.
  pause
  exit /b
)
set "KEYDIR=%LOCALAPPDATA%\Eychi"
if not exist "%KEYDIR%" mkdir "%KEYDIR%"
if exist "%KEYDIR%\deepseek.key" findstr /b /c:"ECHO" "%KEYDIR%\deepseek.key" >nul && del "%KEYDIR%\deepseek.key"
set "K="
if not exist "%KEYDIR%\deepseek.key" if "%DEEPSEEK_API_KEY%"=="" set /p K=DeepSeek API key (platform.deepseek.com): 
if not exist "%KEYDIR%\deepseek.key" if "%DEEPSEEK_API_KEY%"=="" if defined K >"%KEYDIR%\deepseek.key" echo %K%
if not exist "%~dp0app\Eychi\asr\tinyasr.dll" if not exist "%LOCALAPPDATA%\Eychi\asr\tinyasr.dll" if "%EYCHI_ASR_DIR%"=="" echo OGOHLANTIRISH: ovoz fayllari topilmadi. setup-voice.bat ni ishga tushiring.
dotnet run --project "%~dp0app\Eychi\Eychi.csproj" -c Release
echo.
echo Eychi yopildi.
pause

@echo off
rem For the person who receives the release zip: unzip, then double-click this file. No .NET needed.
cd /d "%~dp0"
set "D=%LOCALAPPDATA%\Eychi"
if not exist "%D%" mkdir "%D%"
if exist "%D%\deepseek.key" findstr /b /c:"ECHO" "%D%\deepseek.key" >nul && del "%D%\deepseek.key"
set "K="
if not exist "%D%\deepseek.key" set /p K=DeepSeek API key (platform.deepseek.com): 
if not exist "%D%\deepseek.key" if defined K >"%D%\deepseek.key" echo %K%
taskkill /im Eychi.exe /f >nul 2>nul
taskkill /im Eychi.Backend.exe /f >nul 2>nul
timeout /t 1 >nul
rmdir /s /q "%D%\bin" 2>nul
xcopy /e /i /y /q "%~dp0bin" "%D%\bin" >nul || (echo Nusxalashda xatolik. & pause & exit /b 1)
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Desktop')+'\Eychi.lnk');$s.TargetPath=$env:LOCALAPPDATA+'\Eychi\bin\app\Eychi.exe';$s.Save()"
start "" "%D%\bin\app\Eychi.exe"

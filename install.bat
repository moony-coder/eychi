@echo off
cd /d "%~dp0"
set "D=%LOCALAPPDATA%\Eychi"
if not exist "%D%" mkdir "%D%"
if exist "%D%\deepseek.key" findstr /b /c:"ECHO" "%D%\deepseek.key" >nul && del "%D%\deepseek.key"
set "K="
if not exist "%D%\deepseek.key" set /p K=DeepSeek API key (platform.deepseek.com): 
if not exist "%D%\deepseek.key" if defined K >"%D%\deepseek.key" echo %K%
rem Ovoz tanish kalit talab qilmaydi: asr\ papkasiga tinyasr.dll, uz.tzf, silero_vad.onnx ni qo'ying (docs\STAGE32.md).
if not exist "%~dp0app\Eychi\asr\tinyasr.dll" echo OGOHLANTIRISH: app\Eychi\asr\tinyasr.dll yo'q - ovoz ishlamaydi. docs\STAGE32.md ni o'qing.
taskkill /im Eychi.exe /f >nul 2>nul
taskkill /im Eychi.Backend.exe /f >nul 2>nul
echo O'rnatilmoqda, biroz kuting...
del "%D%\install-log.txt" 2>nul
dotnet publish app\Eychi\Eychi.csproj -c Release -r win-x64 --self-contained false -o "%D%\bin\app" >>"%D%\install-log.txt" 2>&1 || goto fail
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Desktop')+'\Eychi.lnk');$s.TargetPath=$env:D+'\bin\app\Eychi.exe';$s.Save()"
start "" "%D%\bin\app\Eychi.exe"
exit /b
:fail
echo Xatolik. Ochilgan faylni yuboring.
notepad "%D%\install-log.txt"
pause

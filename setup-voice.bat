@echo off
setlocal
REM Ovoz fayllarini bir marta ko'chiradi; yangi versiyada ham saqlanib qoladi.
set "SRC=%~1"
if "%SRC%"=="" set /p SRC=tinyasr.dll, uz.tzf, silero_vad.onnx turgan papka: 
set "SRC=%SRC:"=%"
for %%F in (tinyasr.dll uz.tzf silero_vad.onnx) do if not exist "%SRC%\%%F" (echo Topilmadi: %%F & pause & exit /b 1)
set "DST=%LOCALAPPDATA%\Eychi\asr"
if not exist "%DST%" mkdir "%DST%"
copy /y "%SRC%\*.*" "%DST%\" >nul || (echo Ko'chirishda xato. & pause & exit /b 1)
echo Tayyor: %DST%
pause

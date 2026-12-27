@echo off
rem Downloads Telegram's Uzbek speech model (uz.tzf, 34 MB) and the voice-activity model into app\Eychi\asr. (The zip already contains them; use this if they are missing.)
setlocal
cd /d "%~dp0.."
if not exist app\Eychi\asr mkdir app\Eychi\asr
set "B=https://huggingface.co/TelegramMessenger/TinyASR/resolve/main/models"
curl.exe -L -o "%TEMP%\uz.tzf.gz" "%B%/uz.tzf.gz" || (pause & exit /b 1)
curl.exe -L -o "%TEMP%\silero_vad.onnx.gz" "%B%/silero_vad.onnx.gz" || (pause & exit /b 1)
powershell -NoProfile -Command "foreach($n in 'uz.tzf','silero_vad.onnx'){ $i=[IO.File]::OpenRead($env:TEMP+'\'+$n+'.gz'); $g=New-Object IO.Compression.GzipStream($i,[IO.Compression.CompressionMode]::Decompress); $o=[IO.File]::Create('app\Eychi\asr\'+$n); $g.CopyTo($o); $o.Close(); $g.Close(); $i.Close() }"
dir app\Eychi\asr
pause

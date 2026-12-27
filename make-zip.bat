@echo off
rem Small zip of the source only (no builds, speech model or logs), made next to this folder.
cd /d "%~dp0"
tar -a -c -f ..\Eychi-source.zip --exclude=bin --exclude=obj --exclude=asr --exclude=.git --exclude=*.log .
pause

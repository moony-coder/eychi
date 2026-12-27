@echo off
set "D=%LOCALAPPDATA%\Eychi"
set "R=%USERPROFILE%\Desktop\eychi-report.txt"
type nul >"%R%"
for %%f in (crash.log errors.log voice.log activity.log mic.log install-log.txt) do (
  echo ===== %%f =====>>"%R%"
  rem older versions wrote overheard talk to voice.log: it never goes into the report
  if exist "%D%\%%f" findstr /v /l /c:"[standby: no wake word]" "%D%\%%f" >>"%R%"
)
notepad "%R%"

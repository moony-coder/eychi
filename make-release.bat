@echo off
rem Builds a package that runs on a PC WITHOUT the .NET SDK. Run this on your PC, send dist\Eychi-release.zip to your friend.
cd /d "%~dp0"
rmdir /s /q dist 2>nul
mkdir dist\Eychi\bin
echo [1/3] Testlar...
dotnet run -c Release --project tests\Eychi.Tests > dist\test-log.txt 2>&1 || (echo TESTLAR O'TMADI. dist\test-log.txt ni oching. & notepad dist\test-log.txt & pause & exit /b 1)
echo [2/3] Dastur...
dotnet publish app\Eychi\Eychi.csproj -c Release -r win-x64 --self-contained true -o dist\Eychi\bin\app >> dist\build-log.txt 2>&1 || goto fail
copy /y setup-friend.bat dist\Eychi\Setup.bat >nul
echo [3/3] Zip...
powershell -NoProfile -Command "Compress-Archive -Path dist\Eychi\* -DestinationPath dist\Eychi-release.zip -Force"
echo Tayyor: dist\Eychi-release.zip
pause
exit /b
:fail
echo Xatolik. dist\build-log.txt ni yuboring.
notepad dist\build-log.txt
pause

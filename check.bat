@echo off
cd /d "%~dp0"
echo Tekshirilmoqda... natija check.log faylida.
dotnet build app\Eychi\Eychi.csproj -c Release > check.log 2>&1
if %errorlevel% neq 0 (echo BUILD XATO & findstr /c:": error" check.log & pause & exit /b 1)
dotnet run --project tests\Eychi.Tests >> check.log 2>&1
if %errorlevel% neq 0 (echo TEST XATO & findstr /b /c:"FAIL" /c:"Unhandled exception" check.log & pause & exit /b 1)
echo HAMMASI OK
pause

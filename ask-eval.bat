@echo off
rem Checks with the real DeepSeek whether Eychi asks at the right moments. No tool touches your PC.
if "%DEEPSEEK_API_KEY%"=="" set /p DEEPSEEK_API_KEY=DeepSeek API key: 
cd /d "%~dp0tests\Eychi.Tests"
dotnet run -c Release -- ask
pause

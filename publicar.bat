@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File ferramentas\publicar.ps1 %*
echo.
pause

@echo off
cd /d "%~dp0"
dotnet run --project tests\CMOptimizer.Tests -c Release -- --workers=1 --noresult
pause

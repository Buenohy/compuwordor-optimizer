@echo off
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo Falta o .NET SDK. Instale com:
  echo   winget install Microsoft.DotNet.SDK.10
  pause
  exit /b 1
)
for %%A in (x64 x32) do (
  dotnet build src\CMOptimizer -c Release -p:Arq=%%A "-p:Entrega=%~dp0saida"
  if errorlevel 1 (
    pause
    exit /b 1
  )
)
echo.
echo Pronto, na pasta "saida":
dir /b "%~dp0saida\*-Portable.exe"
pause

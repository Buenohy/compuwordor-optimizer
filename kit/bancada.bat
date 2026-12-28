@echo off
rem Kit da bancada Compuword: os dados ficam nesta pasta (pendrive ou copia), nao no PC do cliente.
set CMOPTIMIZER_DADOS=%~dp0dados
start "" "%~dp0CMOptimizer.exe" --bancada

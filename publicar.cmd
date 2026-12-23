@echo off
rem Doble clic para publicar una version nueva de NOVA Desktop.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\publicar.ps1"
pause

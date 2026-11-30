@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Pressing.Lan.Api\Demarrer-PressingPro.ps1"
if errorlevel 1 pause

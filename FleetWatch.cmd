@echo off
powershell.exe -NoProfile -File "%~dp0scripts\FleetWatch-Local.ps1" %*
if errorlevel 1 pause

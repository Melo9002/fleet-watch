@echo off
powershell.exe -NoProfile -File "%~dp0scripts\Build-Portable.ps1"
if errorlevel 1 (
    pause
    exit /b 1
)
start "" "%~dp0data\FleetWatch-Portable"

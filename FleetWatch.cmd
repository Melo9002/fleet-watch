@echo off
setlocal
if not exist "%~dp0data\local\portable-v2.flag" goto legacy
if /i "%~1"=="-Action" (
    if /i "%~2"=="Stop" goto stop
    if /i not "%~2"=="Start" if /i not "%~2"=="Open" goto legacy
)
title FleetWatch Portable
if not exist "%~dp0data\local\app\FleetWatch.Web.exe" (
    echo Incomplete copy / Copia incompleta: FleetWatch.Web.exe
    pause
    exit /b 1
)
set "mode=--portable"
if /i "%~1"=="-NoBrowser" set "mode=--portable-no-browser"
if /i "%~3"=="-NoBrowser" set "mode=--portable-no-browser"
"%~dp0data\local\app\FleetWatch.Web.exe" %mode%
set "result=%errorlevel%"
if not "%result%"=="0" pause
exit /b %result%

:stop
call "%~dp0Stop-FleetWatch.cmd"
exit /b %errorlevel%

:legacy
powershell.exe -NoProfile -File "%~dp0scripts\FleetWatch-Local.ps1" %*
if errorlevel 1 pause

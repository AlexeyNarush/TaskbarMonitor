@echo off
rem Double-click to start TaskbarMonitor with real sensor data (no admin needed).
rem Prefers the installed copy in Program Files, which is the one the CPU temperature helper talks to.
set "EXE=%ProgramFiles%\TaskbarMonitor\TaskbarMonitor.exe"
if not exist "%EXE%" set "EXE=%~dp0TaskbarMonitor.exe"
if not exist "%EXE%" set "EXE=%~dp0artifacts\publish\TaskbarMonitor\TaskbarMonitor.exe"
if not exist "%EXE%" (echo TaskbarMonitor.exe not found. Build or install it first. & pause & exit /b 1)
rem Start the CPU temperature helper task if it exists and is not already running (harmless if it is).
schtasks /run /tn "TaskbarMonitor CPU Temperature Helper" >nul 2>&1
start "" "%EXE%"

@echo off
rem Double-click to close TaskbarMonitor. Works from the project folder or next to TaskbarMonitor.exe.
set "EXE=%~dp0TaskbarMonitor.exe"
if not exist "%EXE%" set "EXE=%~dp0artifacts\publish\TaskbarMonitor\TaskbarMonitor.exe"
if not exist "%EXE%" (echo TaskbarMonitor.exe not found. & pause & exit /b 1)
start "" "%EXE%" --exit

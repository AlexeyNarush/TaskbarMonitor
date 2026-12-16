@echo off
rem Double-click: build, then run the widget with mock data. Window stays open.
powershell.exe -NoProfile -NoExit -ExecutionPolicy Bypass -File "%~dp0scripts\run-mock.ps1"

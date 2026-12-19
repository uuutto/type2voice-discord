@echo off
cd /d "%~dp0"
if not exist ".artifacts\desktop-win-x64\Type2Voice.exe" (
  echo Please build the desktop app with next\scripts\publish-legacy-desktop.ps1
  pause
  exit /b 1
)
start "" ".artifacts\desktop-win-x64\Type2Voice.exe" --data-dir "%~dp0.artifacts\user-data"

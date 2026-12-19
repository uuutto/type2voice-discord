@echo off
cd /d "%~dp0.."
if not exist ".artifacts\studio-win-x64\Type2Voice.exe" (
  echo Please build the desktop package using next\scripts\publish-desktop.ps1
  pause
  exit /b 1
)
start "" ".artifacts\studio-win-x64\Type2Voice.exe"

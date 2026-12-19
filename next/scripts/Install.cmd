@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -File "%~dp0Install.ps1"
if errorlevel 1 (
  echo Installation failed. You can still run Type2Voice.exe from the extracted folder.
  pause
  exit /b 1
)

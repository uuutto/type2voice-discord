@echo off
chcp 65001 >nul
cd /d "%~dp0.."
if not exist ".artifacts\core-win-x64\Type2Voice.Cli.exe" (
  echo 请先按照 next\README.md 构建核心运行包。
  pause
  exit /b 1
)
".artifacts\core-win-x64\Type2Voice.Cli.exe" interactive --device "CABLE Input" --legacy-key-file "config.yaml"
pause

@echo off
cd /d "%~dp0"
if not exist "ak-rain.exe" (
  echo [错误] 找不到 ak-rain.exe，请确认本文件与 exe 在同一个文件夹。
  pause
  exit /b 1
)
start "" "ak-rain.exe"
exit /b 0
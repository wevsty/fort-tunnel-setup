@echo off
setlocal
set "BASE=%~dp0.."
set "EXE=%BASE%\fort-tunnel-service.exe"

fltmc >nul 2>&1
if errorlevel 1 (
  echo Administrator privileges are required. Requesting elevation...
  powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)

if not exist "%EXE%" (
  echo Cannot find "%EXE%".
  pause
  exit /b 1
)

cd /d "%BASE%"
"%EXE%" restart
echo.
"%EXE%" status
echo.
pause

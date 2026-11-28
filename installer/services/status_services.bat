@echo off
setlocal
set "BASE=%~dp0.."
set "EXE=%BASE%\fort-tunnel-service.exe"

if not exist "%EXE%" (
  echo Cannot find "%EXE%".
  pause
  exit /b 1
)

cd /d "%BASE%"
"%EXE%" status
echo.
pause

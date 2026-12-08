@echo off
setlocal EnableExtensions
title fort-tunnel service manager

rem Interactive manager for the fort-tunnel Windows service.
rem Installed to <app>\services\services_manager.bat; the WinSW wrapper lives one level up.

set "BASE=%~dp0.."
set "EXE=%BASE%\fort-tunnel-service.exe"
set "CONFIG=%~dp0service.yaml"
set "LOGS=%~dp0logs"

if /i "%~1"=="start" goto :cli
if /i "%~1"=="stop" goto :cli
if /i "%~1"=="restart" goto :cli

:menu
cls
echo fort-tunnel service manager
echo ---------------------------
echo.
if not exist "%EXE%" (
    echo Cannot find "%EXE%".
    echo Reinstall fort-tunnel and keep the service task enabled.
    echo.
    pause
    exit /b 1
)
call :show_status
echo.
echo 1. Start service
echo 2. Stop service
echo 3. Restart service
echo 4. Refresh status
echo 5. Exit
echo.
choice /c 12345 /n /m "Select: "
set "CHOICE=%errorlevel%"
if "%CHOICE%"=="1" call :invoke start
if "%CHOICE%"=="2" call :invoke stop
if "%CHOICE%"=="3" call :invoke restart
if "%CHOICE%"=="5" exit /b 0
goto :menu

:show_status
set "STATE="
for /f "usebackq delims=" %%s in (`""%EXE%" status" 2^>nul`) do set "STATE=%%s"
if not defined STATE set "STATE=Unknown"
echo Service ID   : fort-tunnel
echo State        : %STATE%
if exist "%CONFIG%" echo Configuration: %CONFIG%
if not exist "%CONFIG%" echo Configuration: missing - %CONFIG%
if exist "%LOGS%" echo Log folder   : %LOGS%
if not exist "%LOGS%" echo Log folder   : not created yet
if /i "%STATE%"=="NonExistent" (
    echo.
    echo The service is not installed. Reinstall fort-tunnel with the service task enabled.
)
exit /b 0

:invoke
rem %1 = start, stop or restart
fltmc >nul 2>&1
if not errorlevel 1 (
    call :do_%~1
    exit /b 0
)
echo.
echo Administrator privileges are required. Requesting elevation...
powershell -NoProfile -ExecutionPolicy Bypass -Command "try { Start-Process -FilePath '%~f0' -ArgumentList '%1' -Verb RunAs -Wait -ErrorAction Stop } catch { Write-Host 'Elevation was cancelled.' }"
exit /b 0

:cli
fltmc >nul 2>&1
if errorlevel 1 (
    echo Administrator privileges are required.
    echo.
    pause
    exit /b 1
)
call :do_%~1
exit /b 0

:do_start
cd /d "%BASE%"
echo Starting the service...
"%EXE%" start
call :report
exit /b 0

:do_stop
choice /c yn /n /m "Stop the fort-tunnel service? Active connections will be disconnected. [y/N]: "
if errorlevel 2 exit /b 0
echo.
cd /d "%BASE%"
echo Stopping the service...
"%EXE%" stop
call :report
exit /b 0

:do_restart
choice /c yn /n /m "Restart the fort-tunnel service? Active connections will be disconnected. [y/N]: "
if errorlevel 2 exit /b 0
echo.
cd /d "%BASE%"
echo Restarting the service...
"%EXE%" restart
call :report
exit /b 0

:report
echo.
call :show_status
echo.
pause
exit /b 0

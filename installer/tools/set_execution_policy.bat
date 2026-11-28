@echo off
setlocal
set "PSExecutionPolicyPreference="

fltmc >nul 2>&1
if errorlevel 1 (
  echo Administrator privileges are required. Requesting elevation...
  powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)

echo Setting PowerShell execution policy to RemoteSigned...
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; try { Set-ExecutionPolicy -Scope LocalMachine -ExecutionPolicy RemoteSigned -Force } catch { Write-Warning 'LocalMachine scope was not changed (overridden or blocked).' }; $ErrorActionPreference='Continue'; try { Set-ExecutionPolicy -Scope CurrentUser -ExecutionPolicy RemoteSigned -Force } catch { Write-Warning 'CurrentUser scope was not changed (overridden or blocked).' }; Get-ExecutionPolicy -List; $p=Get-ExecutionPolicy; if ($p -eq 'Restricted' -or $p -eq 'AllSigned') { exit 1 }"
if errorlevel 1 (
  echo.
  echo The effective execution policy still blocks local PowerShell scripts.
  echo Check Group Policy, or set the CurrentUser scope manually.
  pause
  exit /b 1
)

echo.
echo PowerShell scripts are allowed.
pause

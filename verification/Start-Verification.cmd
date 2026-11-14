@echo off
setlocal
where pwsh.exe >nul 2>nul
if errorlevel 1 (
  echo PowerShell 7 was not found. Please contact the kit coordinator.
  pause
  exit /b 1
)
pwsh.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Start-Verification.ps1" -Kit "%~dp0." %*
set "verificationExitCode=%errorlevel%"
pause
exit /b %verificationExitCode%

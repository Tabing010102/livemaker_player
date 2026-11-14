@echo off
chcp 65001 >nul
where pwsh.exe >nul 2>nul
if errorlevel 1 (
  echo 未找到 PowerShell 7。请联系协调者补齐后重新运行。
  pause
  exit /b 1
)
pwsh.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Start-Verification.ps1" -Kit "%~dp0." %*
if errorlevel 1 echo 验证中断，结果和进度已保留。请把错误文字一起反馈。
pause

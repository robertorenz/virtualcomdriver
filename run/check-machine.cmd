@echo off
rem Read-only check of COM ports and printers for Virtual COM Manager.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0check-machine.ps1" %*
echo.
pause

@echo off
chcp 65001 >nul
title AirType Bridge
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0start_sogou_bridge.ps1" %*
echo.
pause

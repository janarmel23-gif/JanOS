@echo off
title JanOS uninstaller
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\uninstall.ps1" %*
echo.
pause

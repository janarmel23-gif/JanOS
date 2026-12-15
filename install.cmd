@echo off
title JanOS installer
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\install.ps1" %*
echo.
pause

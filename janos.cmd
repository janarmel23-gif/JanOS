@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\janos.ps1" %*
exit /b %errorlevel%

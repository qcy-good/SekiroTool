@echo off
pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
set "RC=%ERRORLEVEL%"
if "%~1"=="" pause
exit /b %RC%
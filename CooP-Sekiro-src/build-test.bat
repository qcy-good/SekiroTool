@echo off
call "%~dp0build-dev.cmd" %*
set "RC=%ERRORLEVEL%"
if "%~1"=="" pause
exit /b %RC%
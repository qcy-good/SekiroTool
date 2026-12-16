@echo off
call "%~dp0build.cmd" %*
set "RC=%ERRORLEVEL%"
if "%~1"=="" pause
exit /b %RC%
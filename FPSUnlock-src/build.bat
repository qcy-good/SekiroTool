@echo off
setlocal
pushd "%~dp0" || exit /b 1
where make >nul 2>nul
if errorlevel 1 (
  echo [build] make not found in PATH. Install MinGW make and retry.
  popd
  if "%~1"=="" pause
  exit /b 1
)
make %*
set "RC=%ERRORLEVEL%"
popd
if "%~1"=="" pause
exit /b %RC%
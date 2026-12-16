@echo off
setlocal
pushd "%~dp0" || exit /b 1
where cargo >nul 2>nul
if errorlevel 1 (
  echo [build] cargo not found in PATH. Install Rust toolchain and retry.
  popd
  if "%~1"=="" pause
  exit /b 1
)
cargo build --release %*
set "RC=%ERRORLEVEL%"
popd
if "%~1"=="" pause
exit /b %RC%
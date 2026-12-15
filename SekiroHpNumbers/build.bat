@echo off
setlocal EnableExtensions
set "ROOT=%~dp0"
set "SRC=%ROOT%src"
set "TP=%ROOT%third_party"
set "OUT=%ROOT%build"
if not exist "%OUT%" mkdir "%OUT%"

set "VCVARS="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" (
  "%VSWHERE%" -latest -products * -property installationPath > "%TEMP%\sekiro_hpnumbers_vs.txt" 2>nul
  if exist "%TEMP%\sekiro_hpnumbers_vs.txt" (
    set /p VSDIR=<"%TEMP%\sekiro_hpnumbers_vs.txt"
    del "%TEMP%\sekiro_hpnumbers_vs.txt" >nul 2>&1
  )
)
if defined VSDIR if exist "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=%VSDIR%\VC\Auxiliary\Build\vcvars64.bat"
if not defined VCVARS if exist "%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
if not defined VCVARS (
  echo vcvars64.bat not found. Install Visual Studio with the C++ desktop workload.
  exit /b 1
)
call "%VCVARS%" >nul
if errorlevel 1 ( echo vcvars64 failed & exit /b 1 )

pushd "%OUT%"
cl /nologo /LD /MT /O2 /EHsc /std:c++20 /utf-8 /DNOMINMAX /D_CRT_SECURE_NO_WARNINGS /DNDEBUG ^
  /I"%SRC%" /I"%TP%\imgui" /I"%TP%\kiero" /I"%TP%\kiero\minhook\include" ^
  "%SRC%\main.cpp" "%SRC%\settings.cpp" "%SRC%\overlay.cpp" "%SRC%\font_picker.cpp" ^
  "%SRC%\input_block.cpp" "%SRC%\memory.cpp" "%SRC%\paths.cpp" ^
  "%TP%\imgui\imgui.cpp" "%TP%\imgui\imgui_draw.cpp" "%TP%\imgui\imgui_widgets.cpp" ^
  "%TP%\imgui\imgui_impl_dx11.cpp" "%TP%\imgui\imgui_impl_win32.cpp" ^
  "%TP%\kiero\kiero.cpp" ^
  "%TP%\kiero\minhook\src\buffer.c" "%TP%\kiero\minhook\src\hook.c" ^
  "%TP%\kiero\minhook\src\trampoline.c" "%TP%\kiero\minhook\src\hde\hde32.c" ^
  "%TP%\kiero\minhook\src\hde\hde64.c" ^
  /Fe:SekiroHpNumbers.dll ^
  /link d3d11.lib dxgi.lib user32.lib gdi32.lib dinput8.lib dxguid.lib
if errorlevel 1 (
  popd
  exit /b 1
)
popd
echo built %OUT%\SekiroHpNumbers.dll
endlocal
# 编译 只狼存档管理器.exe（csc / .NET Framework 4）。
$root = $PSScriptRoot
$out  = Join-Path $root "只狼存档管理器.exe"
$csc  = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"

& $csc /nologo /target:winexe /optimize+ `
    /win32icon:"$root\savemgr.ico" `
    /win32manifest:"$root\app.manifest" `
    /out:"$out" `
    /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "$root\SaveManager.cs"

if ($LASTEXITCODE -ne 0) { Write-Host "BUILD FAILED"; exit 1 }
Write-Host ("done: " + (Resolve-Path $out).Path)

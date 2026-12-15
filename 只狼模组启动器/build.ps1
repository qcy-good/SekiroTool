# 编译 只狼模组启动器.exe（csc / .NET Framework 4）。
# 用 PowerShell 脚本而不是纯 bat：输出路径里有中文，cmd 传参会按 ANSI 丢掉，csc 报 CS1567。
# 输出在本目录；部署到整合包根（与 .me3 同目录）用仓库根 deploy.ps1 -Unit launcher，
# 目标目录由未跟踪的 deploy.local.json 决定。
$root = $PSScriptRoot
$out  = Join-Path $root "只狼模组启动器.exe"
$csc  = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"

& $csc /nologo /target:winexe /optimize+ `
    /win32icon:"$root\launcher.ico" `
    /win32manifest:"$root\app.manifest" `
    /out:"$out" `
    /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    "$root\Launcher.cs"

if ($LASTEXITCODE -ne 0) { Write-Host "BUILD FAILED"; exit 1 }
Write-Host ("done: " + (Resolve-Path $out).Path)
Write-Host "deploy with: pwsh -NoProfile -File ..\deploy.ps1 -Unit launcher"

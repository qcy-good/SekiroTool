# 编译 只狼模组启动器.exe（csc / .NET Framework 4）。
# 用 PowerShell 脚本而不是纯 bat：输出路径里有中文，cmd 传参会按 ANSI 丢掉，csc 报 CS1567。
#
# 本机（2026-12-10）：exe 必须和 只狼.me3 同目录才能找到清单，部署位置是
#   D:\Games\Sekiro\mods\只狼模组启动器.exe
# 旧版这里写的是 ..\只狼me3整合\（他机结构），本机没有那个目录，编译必失败。
$root = $PSScriptRoot
$out  = Join-Path $root "只狼模组启动器.exe"
$mods = "D:\Games\Sekiro\mods\只狼模组启动器.exe"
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
Write-Host ("deploy with: 工具\部署mod.ps1 -Source `"" + $out + "`" -Target `"" + $mods + "`"")

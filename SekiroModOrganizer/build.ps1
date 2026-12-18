# 编译 SekiroModOrganizer.exe（csc / .NET Framework 4）。
# 源文件按 UTF-8 处理：/codepage:65001 防止中文系统把无 BOM 源码按 GBK 误读。
$root = $PSScriptRoot
$out  = Join-Path $root "SekiroModOrganizer.exe"
$csc  = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"

$src = @(
    "Program.cs",
    "AppSettings.cs",
    "UiKit.cs",
    "ProfileStore.cs",
    "ModOps.cs",
    "ModDialogs.cs",
    "SaveStore.cs",
    "SaveDialogs.cs",
    "DodgeHelper.cs",
    "GameLauncher.cs",
    "ModsPage.cs",
    "SavesPage.cs",
    "ShellForm.cs"
) | ForEach-Object { Join-Path $root $_ }

& $csc /nologo /target:winexe /optimize+ /codepage:65001 `
    /win32icon:"$root\SekiroModOrganizer.ico" `
    /win32manifest:"$root\app.manifest" `
    /out:"$out" `
    /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    $src

if ($LASTEXITCODE -ne 0) { Write-Host "BUILD FAILED"; exit 1 }
Write-Host ("done: " + (Resolve-Path $out).Path)
Write-Host "先行测试版：暂不自动部署到 mods，需要时手动复制 exe"
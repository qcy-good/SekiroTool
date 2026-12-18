# check-all.ps1 脚本说明

> 本文件由 `check-all.ps1 -WriteDoc` 自动生成，请勿手改；检查项增减后重新运行生成命令即可。

共 2 项检查：

### 0. 脚本自身可执行
1. **脚本纯 ASCII**: check-all.ps1 不得出现非 ASCII 字节；所有中文文案与路径字面量用 Unicode 转义构造，避免 Windows PowerShell 5.1 按 ANSI 解码导致检查静默失效。

### 1. 容器结构
2. **跟踪文件无个人标识**: git 跟踪文件中不得出现作者 SteamID 或本机用户路径等个人标识。

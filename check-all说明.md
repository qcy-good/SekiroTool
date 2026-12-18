# check-all.ps1 脚本说明

> 本文件由 `check-all.ps1 -WriteDoc` 自动生成，请勿手改；检查项增减后重新运行生成命令即可。

共 2 项检查：

### 0. 脚本编码
1. **跟踪 .ps1 编码**：所有被 git 跟踪的 .ps1 必须二选一：纯 ASCII（可无 BOM），或 UTF-8 带 BOM。否则 Windows PowerShell 5.1 会按 GBK/ANSI 误读无 BOM 的非 ASCII 脚本，中文变乱码、正则匹配不到、路径拼不出，检查静默失效。

### 1. 容器结构
2. **跟踪文件无个人标识**：git 跟踪文件里不得出现作者 SteamID 或本机用户路径等个人标识，避免公开仓库泄露。

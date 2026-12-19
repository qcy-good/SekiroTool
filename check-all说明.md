# check-all.ps1 脚本说明

> 本文件由 `check-all.ps1 -WriteDoc` 自动生成，请勿手改；检查项增减后重新运行生成命令即可。

共 2 项检查：

### 0. 脚本编码
1. **跟踪 .ps1 编码**：所有被 git 跟踪的 .ps1 必须二选一：纯 ASCII（可无 BOM），或 UTF-8 带 BOM。否则 Windows PowerShell 5.1 会按 GBK/ANSI 误读无 BOM 的非 ASCII 脚本，中文变乱码、正则匹配不到、路径拼不出，检查静默失效。

### 1. 容器结构
2. **跟踪文件无绝对路径**：git 跟踪文件里不得出现带盘符的绝对路径（盘符 + 冒号 + 反斜杠或正斜杠），对别人毫无意义；改成相对路径或占位符。判红时在 [FAIL] 下面逐行列出全部命中（文件:行 路径片段），方便照着直接改。白名单按前缀放行（不区分大小写）：标准系统路径（C:\Windows\、C:\Program Files\、C:\Program Files (x86)\）、占位符（C:\Users\<user>、C:\Users\<你>、C:\path\to\）、上游快照示例（C:\Users\admin\、C:\game-archive\、D:\ModBase）、单测夹具（C:\Users\xCl、C:\Users\a\、C:\S0000.sl2\、C:\x\、C:\mods\、D:\Games\SteamLibrary、E:\MoreGames）。

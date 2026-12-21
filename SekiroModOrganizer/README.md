# SekiroModOrganizer（v1.1）

只狼整合工具的新外壳：把「只狼模组启动器」与「只狼存档管理器」合并成一个程序、一个窗口。
当前已迁入模组页五项常用操作（拖放导入 / 重命名 / 删除+还原 / 扫描新 mod / 拖拽排序）和存档页整套功能（打勾判定 / 读回 / 删除+还原 / 改备注 / 拖拽排序 / 自动备份轮询 / 启动游戏）以及 AHK 垫步脚本联动；原只狼模组启动器与只狼存档管理器已合并进本工具并从仓库移除（旧交接文档归档在 `docs\archive\`）。

## 这一版有什么

- 单个 exe：`SekiroModOrganizer.exe`（C# WinForms / .NET Framework 4，csc 命令行编译）
- 统一窗口 1000x640（最小 900x580），顶部「模组 / 存档」页签
- 模组页：读取 `.me3` 清单、开关条目（写回 `enabled` 行）、搜索、全部开启/关闭、打开目录、重新读取、启动游戏（me3 自动查找）
  - 拖放导入：把目录 / `.zip` / `.dll` / `.asi` 拖进窗口（或拖到列表指定位置）即复制到 `packages/` 或 `natives/` 并写进清单，重复项自动去重 id；导出 `InitializeASI` 的 ASI 会自动补 `initializer = { function = "InitializeASI" }`
  - 右键菜单：修改名称（可同时改 id / 磁盘文件夹）、打开位置、删除模组（移入回收站后从清单摘除，绝不直接删；`natives/` 模组连同 `natives/<文件夹>` 整个目录一起移入回收站并摘除同文件夹条目）、还原删除（从删除记录里找回并还原）；空白处右键也能「还原删除」（其余项置灰）
  - 扫描新 mod：在 `packages/` / `natives/` 下找清单里没登记的新目录，勾选后添加到清单
  - 拖拽排序：在列表里上下拖动条目调整顺序（只在同组内移动，搜索过滤时禁用），松手即写回清单
  - 删除记录：`%LOCALAPPDATA%\SekiroTool\SekiroModOrganizer\删除记录.txt`（最多 20 条）
- 存档页：列出游戏当前存档与存档库快照（表头 当前 / 备注 / 备份时间 / 类型 / 存档写入 / 大小 / 文件夹）
  - 打勾判定：只有「上次读取的快照」与游戏当前存档内容一致时才在该快照行打 ✔；否则游戏当前存档行打 ✔
  - 读回：Enter 或双击 / 右键「读取存档」，可选「备份并读取（先自动存一份 读取前 安全档）/ 直接读取 / 取消」；自动档固定走「备份并读取」
  - 删除：Delete 或右键删除，移入回收站并记进删除记录，可「还原删除」（从回收站快照列表里选回）
  - 改备注：F2 或右键修改备注，同时重命名快照文件夹并同步排序文件
  - 排序：拖动快照行调整顺序（「游戏里的当前存档」固定第一行不可拖），写 `排序_<账号>.txt`
  - 自动备份轮询：每 2 秒查 `sekiro` 进程；`自动备份=1` 时启动后与退出游戏后各自动快照一份（同内容不重复），自动档超过 `自动快照上限` 移到 `备份\存档库回收_<日期>\`
  - 备份备注 + `备份当前存档` 按钮；底部 `启动游戏`（两页共用一份逻辑 GameLauncher：交给 me3 启动并最小化窗口，游戏运行中两页按钮同步置灰，退出或 20 秒没起来会自动还原窗口并恢复按钮，退出后照旧刷新/收档）+ 刷新 / 打开存档库 / 打开游戏存档目录 / 打开设置目录
- AHK 垫步脚本联动：启动程序时拉起 `ahk路径` 指向的脚本（留空 = exe 同目录 `垫步Alt冲刺Shift分离_优化版A2.ahk`）；关窗时先向具名事件 `Local\SekiroTool.ExitDodgeHelper` 发退出信号，脚本不支持该事件则直接结束本程序自己拉起的 AHK 进程（不拖慢关窗）
- 统一设置：`%LOCALAPPDATA%\SekiroTool\SekiroModOrganizer\设置.ini`
  （首次运行只读沿用旧存档管理器的 `存档库路径`、旧启动器的 `ahk路径`，不改旧文件；me3.exe 只自动查找，不设手填路径）
- 只读诊断：`SekiroModOrganizer.exe --probe <输出文件>`（写发现结果，不弹窗）

## 已接入仓库流程

- 台账与部署：`plugins.lock.json`（单元 id `modorganizer`）、`deploy.ps1`、`check-all.ps1`、`land.ps1` 均已接入；改完用 `land.ps1 -Unit modorganizer ...` 本地提交
- 单元交接文档：`docs\handover\SekiroModOrganizer\单元交接文档.md`
- 旧状态目录兼容：只读沿用 `%LOCALAPPDATA%\SekiroTool\存档管理`、`%LOCALAPPDATA%\SekiroTool\模组启动` 里的首次设置，不写旧目录
- 后续可做：界面重设计（当前沿用原启动器的观感）

## 构建

双击 `build.bat`，或 `pwsh -NoProfile -File build.ps1`，产物在本目录。
不自动部署；部署走 `pwsh -NoProfile -File .\deploy.ps1 -Unit modorganizer`（目标路径来自本机 `deploy.local.json`，只复制 exe 到整合包根）。
整合包根目录现在只放 `SekiroModOrganizer.exe`，原 `只狼模组启动器.exe` / `只狼存档管理器.exe` 已移到 `备份\退役旧工具_20261218\`。
之后重新构建，要更新整合包里的版本就重新跑上面的 deploy（动 `mods\` 前先问）。
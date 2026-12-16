# CHANGELOG · SekiroTool 容器

只记容器级变更：目录结构、仓库、门禁。**单个发版单元的版本说明不抄在这里**——联机 DLL 看 `CooP-Sekiro-src\CHANGELOG.md`，其余单元看各自目录的 `CHANGELOG.md`。

## container-2026-12-16 — 各单元独立 CHANGELOG 与半自动发布脚本

- 5 个自有/资源单元补齐 `CHANGELOG.md` 初始节：`SekiroHpNumbers`、`只狼存档管理器`、`只狼模组启动器`、`主线Boss双倍`、`只狼垫步冲刺分离`；`CooP-Sekiro-src` 已有，`FPSUnlock-src`/`me3-src` 保留上游，`只狼残影隐藏` 不单设
- `plugins.lock.json` 给 6 个自有/资源单元补 `version` 与 `changelog` 字段；`check-all` 第 2.3 项改为核对 changelog 路径存在、只对带 `version_file` 的单元（coop）比对源码 `MOD_VERSION`
- 新增根目录 `release.ps1`：写单元 `CHANGELOG.md` 顶部小节、更新 `plugins.lock.json`、跑 `check-all.ps1`、本地提交、刷新变更索引并打本地 tag（coop 用 `v<version>`，其余 `<id>/v<version>`；不推送）
- 新增根目录 `make-recent.ps1`：从 git log 自动生成 `docs\变更索引.md`（支持 `-Check`/`-DryRun`，禁止手改）；根 `CHANGELOG.md` 只记容器级变更
- 初始本地 tag：`SekiroHpNumbers/v0.1.0`、`只狼存档管理器/v0.1.0`、`只狼模组启动器/v0.1.0`、`主线Boss双倍/v0.2.0`、`只狼垫步冲刺分离/v0.1.0`

## container-2026-12-16 — check-all 元数据化并自动生成脚本说明

- `check-all.ps1` 改为 `$checks` 元数据清单（3 组 7 项），保持纯 ASCII；新增 `-WriteDoc`，从同一清单自动生成根目录 `check-all说明.md`（7 项检查生成 7 条说明，禁止手改）
- 删除手写的 `docs/脚本说明.md`（及本地遗留 `docs/脚本说明.txt`）；`.gitignore` 放行 `check-all说明.md`；README、交接文档 §8.5 同步生成命令

## container-2026-12-16 — check-all 精简为 3 组 7 项

- 保留：第 0 组脚本纯 ASCII、第 4 组版本历史（CHANGELOG 含当前 `MOD_VERSION`）、第 10 组容器结构（入口行数 / docs 五件套 / `plugins.lock.json` / 无嵌套 `.git` / 跟踪文件无个人标识）；重新编号为 0/1/2 组
- 删除：根目录白名单、§2 交付物哈希对账、me3 profile、归档对账、流程版本、旧 zip、`MOD_VERSION` 三处一致（含存档管理器文件存在性）等检查
- 交接文档 §8.5、README、`docs\迁移说明.md`、`plugins.lock.json` 说明同步为 3 组 7 项

## container-2026-12-16 — 交接文档 §2 改为「源码路径」

- `交接文档.md` §2 由交付物/大小/SHA256 表改为源码路径索引（全部相对路径）；删除逐文件哈希、第三方资源包清单和归档说明
- 交接文档开头、§0、§7 与 `docs\产物.md`、`CooP-Sekiro-src\VERSIONING.md` 中「同步 §2 DLL 哈希行」的流程说明改为只维护 §10 发布版指针与 `CHANGELOG.md`；`check-all.ps1` 第 2 组本轮未动

## container-2026-12-16 — 交接文档补提交与推送纪律

- `交接文档.md` §8.7：默认只本地 `git commit`、不自动 `push`，推送时机由用户决定；推送前 `git fetch` / `git pull --rebase`，禁止 `--force`；本地 commit 不是备份，并检查 `git status` 防私有文件入库

## container-2026-12-16 — 新增长期目录项目 主线Boss双倍（me3 资源包）

- 根目录 `主线Boss双倍/` 纳入仓库与白名单：主线 Boss 双倍资源包（event/map/param，无构建）
- `deploy.ps1` 新增目录型单元 `bossdouble`（项目名 `主线Boss双倍`），按文件逐项比对 SHA256 后补齐/覆盖到 `packages\主线Boss双倍`；`deploy.local.json` 补对应「项目名 → 打包路径」
- `plugins.lock.json` 登记 `bossdouble`；`README.md`、`docs\迁移说明.md`、`交接文档.md` §8.2 同步

## container-2026-12-16 — 新增 SekiroHpNumbers（重写数字血量 mod）

- 新建根目录 `SekiroHpNumbers/`（不加 `-src`）：从零重写原 `SekiroNumbersMod-src`，自有 MIT；`src/` 重写数据读取/投影/飘字/设置窗口/输入拦截/字体选择，`third_party/` 随附 Dear ImGui 1.75（MIT）、kiero（MIT）、MinHook（BSD-2-Clause）原许可文件
- 输出 `build/SekiroHpNumbers.dll`（静态运行时，`build.bat` 经 vswhere 定位 MSVC，产物不入库）；配置仍为 DLL 同目录 `config.txt`，key 与旧版兼容
- `deploy.ps1` 单元 `numbers` 改为 `hpnumbers`（项目名 `SekiroHpNumbers`，输出 `SekiroHpNumbers.dll` → `natives\血量mod\`）；`.gitignore` 放行新目录；`plugins.lock.json` 登记 hpnumbers
- `只狼整合.me3` / `只狼整合_主线Boss测试.me3`（本机）native 路径改指 `natives/血量mod/SekiroHpNumbers.dll`
- `README.md`、`docs\迁移说明.md`、`docs\界面.md`、`交接文档.md`（§2 数值行、§3、§4、§8.2）同步；旧 `SekiroNumbersMod-src/` 仅本地留档
- 修复首测加载画面卡住：`memory.cpp` 每字段 `VirtualQuery`（每帧数万次内核查询）改为 SEH 保护的 `memcpy` 快速读取；DLL 哈希同步
- 修复战斗内敌人血量/架势与飘字不显示：`memory.cpp` 的 position / camera / lockPoint 三条指针链首偏移漏加模块基址，世界坐标与相机全读成 0，导致投影和目标锁定失效；现已与旧版 `data.h` 的 `MODULE_BASE +` 对齐；DLL 哈希同步

## container-2026-12-16 — deploy.local.json 改为「项目名 → 打包路径」平铺映射

- `deploy.ps1` 去掉 `me3Dir` / `targets` 结构：`deploy.local.json` 直接写 `{"CooP-Sekiro-src": "...\\natives\\联机mod", ...}`，key 是项目名（也认短别名 `coop` / `numbers` / `fpsunlock` / `savemanager` / `launcher`）
- value 是打包路径：填目录按单元标准文件名落盘，填到文件名（`.dll` / `.exe` 结尾）则按该完整路径复制
- `-Unit` 同时接受项目名与短别名；去掉 `-Me3Dir`；保留单单元 `-DeployDir` / `-DryRun` / `-Force`
- `docs\迁移说明.md`、`交接文档.md` §8.2 同步

## container-2026-12-16 — 部署脚本统一到根 deploy.ps1（多单元）

- 上一笔的 `CooP-Sekiro-src/deploy.ps1` 只覆盖联机 DLL；改为仓库根 `deploy.ps1`，按 `-Unit coop|numbers|fpsunlock|savemanager|launcher|all`（默认 `all`）部署 5 个构建单元
- 本机路径进未跟踪 `deploy.local.json`：`me3Dir`（整合包根，各单元按默认相对位置落盘）+ 可选 `targets.<unit>` 按单元覆盖；支持 `-Me3Dir` / 单单元 `-DeployDir` / `-DryRun` / `-Force`
- 删除 `CooP-Sekiro-src/deploy.ps1`；`.gitignore` 放行根 `deploy.ps1`
- `只狼模组启动器/build.ps1` 去掉写死的 `D:\Games\Sekiro\mods\...` 路径与旧部署提示，改为指向根 `deploy.ps1`
- `docs\迁移说明.md` 补「单元 / 构建命令 / 构建产物 / 部署位置」对照表，`交接文档.md` §8.2 同步

## container-2026-12-16 — 部署路径本机化

- 新增 `CooP-Sekiro-src/deploy.ps1`：把构建好的 `sekiro_coop.dll` 复制到本机部署目录；目标取 `-DeployDir` > 环境变量 `SEKIRO_DEPLOY_DIR` > 仓库根 `deploy.local.json`（未跟踪），没配置只提示不复制，游戏运行中拒绝
- 解决各人游戏/me3 目录不同的问题：仓库只认相对路径（产物在 `CooP-Sekiro-src/target/release/sekiro_coop.dll`），本机部署路径不进库
- `docs\迁移说明.md` 补「本机部署路径」一节并修正旧脚本名（`build.ps1` → `build.cmd`）；`交接文档.md` §8.2 同步

## container-2026-12-16 — 公开前清理（历史重写）

- 决定公开仓库（见 `docs\adr\0002-仓库公开.md`）；新增根 `README.md`、`LICENSE`（自有部分 MIT；第三方目录沿用各自 LICENSE）
- 重写全历史（`git filter-repo`）：移除 `工具/`、`经验.md`、`SekiroNumbersMod-src/`（连带删掉它那条 35 个提交的独立历史分支）；真实 SteamID 与 `C:\Users\<user>` 全历史替换脱敏
- `SekiroNumbersMod-src/` 上游无 LICENSE，只留本机磁盘；`plugins.lock.json` 从 8 单元减为 7 个并更新重写后的 hash；`.gitignore` 删除它的白名单改为排除
- `check-all.ps1`：第 6 组规范路径改为相对 `..\跨项目\`（克隆中自动跳过）；第 10 组新增跟踪文件个人标识扫描（SteamID、本机用户路径）；本机 55 项、克隆 10 项
- 历史重写后 `main`、各 tag、`import_commit` 哈希再变一次，协作者需重新 clone

## container-2026-12-16 — 单元扩到 8 个

- 新入库：`只狼存档管理器/`（6 文件）、`只狼模组启动器/`（6 文件）、`只狼垫步冲刺分离/`（2 文件）、`me3-src/`（254 文件，Apache-2.0 快照）、`FPSUnlock-src/`（63 文件，GPL-3.0 快照）、`只狼残影隐藏/`（仅 `标定操作指引.txt`）
- 只提交源码与脚本：两个工具的 `.exe`、`界面.ini`（本机窗口状态）、`只狼残影隐藏\下载\`（第三方 ReShade/ShaderToggler 安装包）全部排除
- `me3-src`、`FPSUnlock-src` 的 `.git` 移到 `备份\_容器迁移_20261216\`，以 depth-1 快照入库，上游提交记在 `plugins.lock.json`
- 暂存 332 文件，gitlink 0；`plugins.lock.json` 由 2 单元扩到 8 个

## container-2026-12-16 — 文档拆成容器级

- `交接文档.md` 从 240 行压到 135 行，只留状态、约束、索引；规则 / 坑 / 数据源 / 产物 / 界面下沉到 `docs\` 五件套
- 新增 `plugins.lock.json`：钉住两个源码单元的导入提交、版本与 CHANGELOG 位置
- `check-all.ps1` 加第 10 组：入口行数 ≤150、`docs` 五件套齐全、锁文件与 `MOD_VERSION` 一致、单元目录没有嵌套 `.git` 且确有被追踪的文件（不看工作树是否干净——编辑中本来就是脏的）
- 根目录白名单放行 `.json`
- 删掉上游遗留的 `CooP-Sekiro-src\.github\`（FUNDING 指向原作者账号，且子目录里的 `.github` GitHub 根本不读）
- 旧开发记录里的真实 SteamID 脱敏为 `7656119********`；上游测试固件里的 `7656119800000000x` 是假号，保留

## container-2026-12-15 — 容器化并上传远端

- 根目录 `git init`，`CooP-Sekiro-src` 与 `SekiroNumbersMod-src` 用 `git subtree` 连历史并入，路径一个没动
- 远端 GitHub 私有库 `SekiroTool`，基线 tag `baseline-20261215`
- 白名单 `.gitignore`：`只狼me3整合\`、`备份\`、`target\`、14 个资产 zip、日志、存档、`界面.ini` 全部排除
- `工具\`、`经验.md` 退出仓库（磁盘保留）
- 原仓库是浅克隆且上游已无边界父提交，把根提交重写为真根（内容树不变，hash 全变），迁移前的完整历史另存 `备份\_容器迁移_20261215\*.bundle`

## v1.3.6.1 — 2026-12-15

联机 DLL 的版本变更（日志按局分文件）见 `CooP-Sekiro-src\CHANGELOG.md`。
# SekiroTool

《只狼：影逝二度》联机 mod **CooP-Sekiro** 的中文整合工程：联机共享 Boss 版本、me3 统一加载、存档管理器、模组启动器、合并工具 SekiroModOrganizer 等自写工具的源码，以及 me3 / FPSUnlock 上游源码的快照。

本仓库是一个容器（monorepo）：各单元保留自己的目录与许可证，根目录只放文档、自检脚本与锁文件。**可发布产物（DLL、exe、整合包）不在仓库里**，由源码重编后拷到本机 `只狼me3整合\` 目录。

## 目录一览

| 目录 | 是什么 | 许可证 |
| --- | --- | --- |
| `CooP-Sekiro-src/` | 联机 mod 源码（Rust），共享 Boss、汉化、门同步等 | MIT |
| `SekiroHpNumbers/` | 数字血量/架势数字 mod 源码（C++/MSVC 单 DLL，2026-12-16 从零重写），构建脚本 `build.bat` | MIT（目录内 `LICENSE`） |
| `全Boss全精英双倍/` | 全Boss全精英双倍 me3 资源包（原名 主线Boss双倍；event/map/msg/param，无构建；v0.3 为 9 图 58 具 Boss/精英复制体，杂兵不复制），由 `deploy.ps1` 的 `bossdouble` 单元同步到 `packages\全Boss全精英双倍` | MIT（仓库根） |
| `只狼存档管理器/` | 存档快照工具（C# WinForms），只放源码与 `build.ps1` | MIT（仓库根） |
| `只狼模组启动器/` | me3 启动器（C#），只放源码与构建脚本 | MIT（仓库根） |
| `SekiroModOrganizer/` | 合并工具（C# WinForms 单 exe）：模组页 + 存档页 + 共用启动游戏 + AHK 联动；只放源码与构建脚本 | MIT（仓库根） |
| `只狼垫步冲刺分离/` | AutoHotkey 脚本 + 使用说明 | MIT（仓库根） |
| `只狼残影隐藏/` | 标定操作指引（第三方安装包不入库） | MIT（仓库根） |
| `me3-src/` | me3 上游源码快照（无上游历史），Apache-2.0 / MIT | 见目录内 `LICENSE-*` |
| `FPSUnlock-src/` | SekiroFPSUnlockAndMoreNative 上游源码快照，GPL-3.0 | 见目录内 `LICENSE` |
| `docs/` | 规则、坑、数据源、产物、迁移说明与决策记录 | MIT（仓库根） |

不在仓库里的：`只狼me3整合/`（本机发布/安装目录，含 DLL、存档库、日志）、`备份/`、`target/`、`工具/`、`经验.md`、`SekiroNumbersMod-src/`（旧版留档，上游无 LICENSE，只在本机）、`SekiroHpNumbers/build/`（构建产物）、根目录 zip 资产包。

## 先读哪份

1. `交接文档.md` —— 容器入口：容器里有什么、约束、索引与自动生成的最近变更
2. `docs/` —— 五件套：`界面.md` / `数据源.md` / `规则.md` / `产物.md` / `坑.md`，外加 `迁移说明.md`、容器级 `变更索引.md`、`adr/` 与 `handover/<单元>/交接文档.md`（同目录还有各单元的 `变更索引.md`）
3. `CooP-Sekiro-src/CHANGELOG.md` 等单元版本史；旧的容器级记录已归档到 `docs/archive/container-changelog.md`
4. `docs/脚本说明.md` —— 根目录 4 个脚本（check-all / deploy / land / make-recent）的简单用法

## 自检

```powershell
pwsh -NoProfile -File .\check-all.ps1
```

退出码 0 = 全绿。当前 3 组共 4 项检查（脚本纯 ASCII、版本历史两项、跟踪文件无个人标识），克隆机与发布机输出一致。

检查项说明见根目录 `check-all说明.md`，由脚本自动生成，不要手改；检查项增减后重新运行：

```powershell
pwsh -NoProfile -File .\check-all.ps1 -WriteDoc
```

## 发布与变更

- 每个自有/资源单元目录下各带一份 `CHANGELOG.md`；`FPSUnlock-src`、`me3-src` 保留上游 changelog，`只狼残影隐藏` 只有说明不单设。
- 改完代码或文档用根目录 `land.ps1` 收尾：一键跑 `check-all.ps1`、本地提交并刷新自动生成的变更记录（不推送）：

```powershell
pwsh -NoProfile -File .\land.ps1 -Unit hpnumbers -Type fix -Summary "修复战斗内不显示" -Why "坐标指针链缺少模块基址" -Verified "游戏内实测正常"
```

- 发一个单元版本用同一个脚本加 `-Release -Version <版本>`（会写该单元 `CHANGELOG.md` 顶部小节、更新 `plugins.lock.json`、自检、本地提交并打本地 tag，不推送）：

```powershell
pwsh -NoProfile -File .\land.ps1 -Unit hpnumbers -Type feat -Summary "这一版改了什么" -Why "原因" -Verified "验证结果" -Release -Version 0.2.0
```

- `make-recent.ps1` 按提交标题里的单元 scope 从 git log 自动生成，不要手改：根 `交接文档.md` 第 8 节的「最近变更」块与 `docs\变更索引.md` 只收容器级提交；各单元 `docs\handover\<单元>\交接文档.md` 的「最近变更」块与同目录 `变更索引.md` 只收本单元提交（两个人改不同单元不会互相冲突）。旧的容器级变更记录冻结在 `docs\archive\container-changelog.md`。
- tag 约定：`CooP-Sekiro-src` 沿用 `v<version>`；其他单元用 `<id>/v<version>`（如 `hpnumbers/v0.2.0`）。

## 许可证

- 仓库自有部分（`docs/`、`check-all.ps1`、自写工具、`SekiroHpNumbers/` 等）采用 **MIT**，见根目录 `LICENSE` 与各目录 LICENSE；`SekiroHpNumbers/third_party/` 随附 Dear ImGui / kiero / MinHook 的 MIT / BSD-2-Clause 许可文件
- `CooP-Sekiro-src/` 沿用上游 **MIT**（Tihvert / xClouD，见目录内 `LICENSE`）；其中 `vendor/sekiro/` 为 fromsoftware-rs 的 **MIT NON-AI / Apache NON-AI**，许可文件已随目录保留（`ship-public/licenses/` 有第三方清单）
- `me3-src/` 为 **Apache-2.0 / MIT** 双许可；`FPSUnlock-src/` 为 **GPL-3.0**（各自目录内附许可证全文）
- 整合包与第三方 DLL/exe 不随仓库分发；`全Boss全精英双倍/`（原名 `主线Boss双倍/`）只保存自改的资源包内容

## 致谢

- CooP-Sekiro（xClouD 维护的 Sekiro Together 分支）与 Sekiro Together（Tihvert）
- [me3](https://github.com/garyttierney/me3)（garyttierney）
- [SekiroFPSUnlockAndMoreNative](https://github.com/rootBrz/SekiroFPSUnlockAndMoreNative)（rootBrz）
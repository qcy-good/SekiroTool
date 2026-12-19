# 版本升级规则（强制）

本仓库的唯一版本源是：

```text
crates/coop-dll/src/ui.rs  ->  pub const MOD_VERSION: &str = "x.y.z-beta";
```

左上角显示的 `只狼联机 v{MOD_VERSION}`、日志开头、doctor 的 `ver` 字段、`build-public.cmd`、`coop-launcher` 的版本资源都读这一个常量。不要在其他文件里另写一份版本号。

## 每次更新必须做

1. **先升版本，再编译**：任何会改变玩家可感知行为的更新（功能、修复、诊断、兼容性、协议不变的行为变更）都必须把 `MOD_VERSION` 升一位；不得用同一个版本号重新发布不同 DLL。
2. **编号规则**：默认 patch +1，例如 `1.3.6-beta` → `1.3.7-beta`；只有成组的新功能才升 minor，修 bug / 加诊断 / 小改动只升 patch。`-beta` 后缀保留。
3. **同步说明首行**：
   - `ship-public/HOW-TO-PLAY.txt` 第 1 行；
   - `ship/OHJE.txt` 第 1 行。
4. **同步交付指针**：只改 `..\docs\handover\CooP-Sekiro-src\单元交接文档.md` 第 1 节的发布版指针（版本/tag/build）。改动摘要、证据、验证只写 `CHANGELOG.md`；不要把版本摘要抄到开头、各单元交接文档根入口的「当前状态」；不再记版本台账；部署目录不留旧版备份，旧版用 git tag 重编。
5. **验证**：在仓库根目录运行 `pwsh -NoProfile -File .\check-version.ps1`，必须输出 `version check OK`；再跑 `cargo test -p sekiro_coop --lib`（允许既有的 6 个语言/默认文本红）和 release 编译。
6. **交付物核对**：部署 DLL 的 SHA256 以构建产物为准，由 `deploy.ps1` 在复制后自动核对。**2026-12-12 起联机更新只交付 `sekiro_coop.dll`，不再生成 `sekiro_coop.zip`，也不再重打 `只狼me3整合_v5.zip`**；旧 zip 只作历史归档，不得继续作为当前包分发。

## 为什么

左上角版本号是玩家判断“双方是否同一版”的第一入口；日志和 doctor 也用它做版本差异提示。只换 DLL 不升版本，会让两边看起来同版、实际行为不同，联机问题无法复现。版本号必须跟交付物一起走。

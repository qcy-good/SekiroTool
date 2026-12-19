# SekiroTool

《只狼：影逝二度》联机 mod **CooP-Sekiro** 的容器工程：包含联机 mod 与若干自写工具的源码、自制资源包，以及 me3 / FPSUnlock 等上游源码快照。

各单元保留自己的目录与许可证；仓库只保存源码、脚本与文档，可发布产物（DLL、exe、整合包）与本机部署目录不入库，由源码重编后使用。

## 阅读入口

- 第一次接手或继续开发：先读 `交接文档.md`，按第 0 节找对应单元交接文档。
- 容器级规则、坑、产物、脚本说明与决策记录在 `docs/`；单元细节在 `docs/handover/<单元>/单元交接文档.md`。
- 根目录脚本的用途与用法见 `docs/脚本说明.md`；检查项说明跑 `check-all.ps1 -WriteDoc` 在本地生成 `check-all说明.md`（不入库）。

## 许可证

- 仓库自有部分（`docs/`、`check-all.ps1`、自写工具、`SekiroHpNumbers/` 等）采用 **MIT**，见根目录 `LICENSE` 与各目录 LICENSE；`SekiroHpNumbers/third_party/` 随附 Dear ImGui / kiero / MinHook 的 MIT / BSD-2-Clause 许可文件
- `CooP-Sekiro-src/` 沿用上游 **MIT**（Tihvert / xClouD，见目录内 `LICENSE`）；其中 `vendor/sekiro/` 为 fromsoftware-rs 的 **MIT NON-AI / Apache NON-AI**，许可文件已随目录保留（`ship-public/licenses/` 有第三方清单）
- `me3-src/` 为 **Apache-2.0 / MIT** 双许可；`FPSUnlock-src/` 为 **GPL-3.0**（各自目录内附许可证全文）
- 整合包与第三方 DLL/exe 不随仓库分发；自制资源包只保存自改内容

## 致谢

- CooP-Sekiro（xClouD 维护的 Sekiro Together 分支）与 Sekiro Together（Tihvert）
- [me3](https://github.com/garyttierney/me3)（garyttierney）
- [SekiroFPSUnlockAndMoreNative](https://github.com/rootBrz/SekiroFPSUnlockAndMoreNative)（rootBrz）
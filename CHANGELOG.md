# CHANGELOG

只狼联机 mod（`sekiro_coop.dll`）的版本变更史。版本身份 = git tag；逐条调试过程另见 `archive\开发记录_第01-101条.md`。

## v1.3.9-beta — 2026-12-12

共享 Boss 的可用版本，双机实测“各自打倒 boss、各自处决，双方都能看到对方的处决动作、boss 被处决和死亡消失”。

- 共享 Boss：房主身体为权威，客机副本走 NetAI 镜像；HP 走 entity id，架势/生命走 PostureState，客机伤害/处决报告回传；谁处决都只扣一条命，只有最后一击方发奖，另一边 `deny_boss_reward` 挡下。
- 客机处决报告独立重发（不依赖 `dealt_hp > 0`），客机架势破防可申领 Boss 体，已拥有的 Boss 补让位条件。
- 换 block 后 native remote / nsession 重连防护（only live Net remote 交给 peers；两边共同 netId 为 0 时不发 Ready）。
- Boss 房门：14 个已知 `OneLoop` 门纳入门同步，`map_flag` 扩到组 1/2/6，单方开门即可回放。
- 胜利过场：`11105999` 改为过场结束后 600 秒持续保持，只在 `9302` 为真时补写。
- Boss 尸体：击败旗标已亮、`lives=0`、自己的过场结束后等 3 秒，冻结并移出场景下方 1000 m（不用 `ForceDead`）。
- 过场隐藏：自己一进过场就移除**所有** peer 的 native remote，ghost 同时 despawn；过场结束后按原规则重建。

已知残留：过场结束同秒就重建 peer remote，重建第一帧无动画会直立 T-pose；客机 `cutscene: start id -1` 进入时 `11105999=true` 仍进过场，门控未定位；Boss 房门是否只按一次未逐条核对。

## v1.3.8-beta — 2026-12-12

- 首次实现：已知 `OneLoop` 门纳入门同步（14 个）、`11105999` 600 秒保持、击败后 Boss 直立尸体冻结移出。
- 未单独提交；代码包含在 `v1.3.9-beta` tag 中。

## v1.3.7-beta — 2026-12-12

- 版本升级规则：唯一版本源 `ui.rs::MOD_VERSION`，每次玩家可感知更新先 patch +1 再编译；新增 `check-version.ps1`。
- 过场 / T-pose 诊断日志（`diag: cutscene` 每秒一行）与 `11105999` 重载后一次性补写。
- 打包规则取消 zip，联机只交付 DLL。
- 未单独提交；代码包含在 `v1.3.9-beta` tag 中。

## v1.3.6-beta — 2026-11-21（上游基线）

- 上游 xClouD `CooP-Sekiro` 的原始提交 `6c6b9df`，本地仓库的历史起点。MIT 许可证。
- 本地在此之上的汉化、菜单/脚本修复、共享 Boss 等改动都从这一版开始累积。

## 实验分支（不进 main）

- `exp/1.3.10-peer-hide-grace`（2026-12-12，提交 `c93b25b`）：过场结束后保持隐藏 2 秒再重建 peer（`cutscene::peer_hide()` / `PEER_HIDE_GRACE`），针对“过场结束同秒重建 remote 的 T-pose”。未双机实测，用户要求主线回 1.3.9 后保留为实验分支。

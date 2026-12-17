# CHANGELOG

## v1.3.7.2（2026-12-17）

- 主机有回生但选直接死亡时先进实时观战、[F9] 可打开原版死亡界面回生（修黑屏）

## v1.3.7.1（2026-12-17）

- 修复主机观战击杀后忍杀忍术未解锁：learn_copies 先观察满血候选，掉血或移动才学成替身，避免休眠备用身体扣住 9303

## v1.3.7.0（2026-12-17）

- 实验版 1.3.7.0：主机放行 Boss 原生命中包 21/28，观察受击反应与仇恨是否恢复

## v1.3.6.9（2026-12-17）

- 诊断版 1.3.6.9：native session 战斗期间也采样 Boss 仇恨目标，并记录双方 HP 与距离

## v1.3.6.8（2026-12-17）

- 诊断版 1.3.6.8：Boss 仇恨目标日志改为全模式覆盖（native session 下也能记录）

## v1.3.6.7（2026-12-17）

- 诊断版：主机记录 Boss 的 NetAI 目标变化与周期快照，用于定位客机攻击不拉仇恨和无受击反馈

## v1.3.6.6（2026-12-17）

- 修复第一场客机最后处决后主机未结束与鬼佛后双 Boss 循环：不学休眠替身、不同步未激活阶段 Boss 状态，升版 1.3.6.6

## v1.3.6.5（2026-12-17）

- 撤回 v1.3.6.4 的 Boss 击败旗标拦截，修复弦一郎打不死循环；保留观战黑屏修复（MenuMan 173）并升版 1.3.6.5

## v1.3.6.3（2026-12-16）

- 共享 Boss 奖励改为两台机器各自本机发奖（不再压制非最后一击方），忍杀忍术等菜单即时解锁；最后一击方仍转发奖励作兜底

## v1.3.6.2（2026-12-16）

- 共享 Boss 奖励改为最后一击方转发给双方；联机状态文字下移到 y=40 避开性能条；主机帧耗时优化（Boss 体列表缓存、native session 直接刷新已知敌人、host_candidates 节流、新增每帧平均耗时拆分日志）并升版 1.3.6.2

只狼联机 mod（`sekiro_coop.dll`）的版本变更史。版本身份 = git tag；逐条调试过程另见 `archive\开发记录_第01-101条.md`。

## v1.3.6.1 — 2026-12-15（日志按局分文件）

- 日志改为每次启动新建一份 `log-<yyyyMMdd-HHmmss>.txt`（本地时间，同秒重名加 `-2`）；旧的 `log.txt` 启动时改名归档为带时间的文件而不是继续追加，不再有 8 MiB 才轮转的 `log.old.txt`。`testsync` 日志流改读本次会话文件 `log::current_path()`；异常退出/崩溃提示改为发送最新的 `log-*.txt`。不改共享 Boss、处决、奖励、flaghold 判定（先前试过的“HP/lives 存活判定”改动已整体回退）。

## v1.3.6-beta — 2026-12-14（本地重建 = 第 96 条部署基线）

按用户实测“这一版问题相对少”回到部署中的第 96 条构建（`5,130,752` / `BED16650…3BC7`），源码从 `v1.3.9-beta` 按各条 `说明.md` 清单逐条反删重建。

- 删掉：第 97 的 `diag: cutscene` 每秒诊断、`11105999` 重载后补写、`RESTORE_MS`/`last_restore_age`、`world::flag_value`/`flags_on`；第 99 的 `ONELOOP_DOORS`+`one_loop_door`、`map_flag` 组 6、`VICTORY_HOLD` 600 s 保持与 `REAPPLY_VICTORY`、`cleanup_defeated_boss_body`；第 100 的 `own_cutscene` 隐藏与 ghost despawn；第 101 只留 `exp` 分支。
- 保留：共享 Boss 主流程（第 92 条）、客机处决申领、最后一击方发奖、第 96 的“peer 快照 cutscene 时隐藏原生 remote”。
- 与部署 DLL 的差异：重建产物 `5,138,432` 字节，比部署 DLL 大 7,680；DLL 字符串双向核对（`diag:`/`cleanup`/`VICTORY_HOLD`/`T-pose`/`one loop` 两版都无，15 条功能串两版都有），差异来自 Rust 内联/布局，非功能代码。部署 DLL 保持不动。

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

## upstream-v1.3.6-beta — 2026-11-21（上游基线）

- 上游 xClouD `CooP-Sekiro` 的起点，本地仓库的历史起点（tag 名为 `upstream-v1.3.6-beta`，与本地重建的 `v1.3.6-beta` 区分）。MIT 许可证。
- 上游原树没有本地的共享 Boss、汉化、菜单修复；这些都在上游基线之后累积到第 96 条。

## 实验分支（不进 main）

- `exp/1.3.10-peer-hide-grace`（2026-12-12）：过场结束后保持隐藏 2 秒再重建 peer（`cutscene::peer_hide()` / `PEER_HIDE_GRACE`），针对“过场结束同秒重建 remote 的 T-pose”。未双机实测，用户要求主线回 1.3.9 后保留为实验分支（只在本地，未推送）。

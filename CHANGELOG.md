# CHANGELOG

只狼联机 mod（`sekiro_coop.dll`）的版本变更史。版本身份 = git tag；逐条调试过程另见 `archive\开发记录_第01-101条.md`。

## v1.3.12-beta — 2026-12-14（第 103 条）

**A/B 基准构建：`crates/` 逐字节回到 `v1.3.6-beta`（1eb8fa6），只改版本串。** 用来实测确认"1.3.6 的 Boss 行为是否真的比 1.3.11 好"。

- 用户指认 `只狼me3整合\natives\联机mod\sekiro_coop.zip`（`5,130,752` / `BED16650…3BC7`）为"上一个版本"——与已留备份 `sekiro_coop.dll.bak-20261214-1.3.6-beta` 逐字节相同，即第 96 条 = 1.3.6-beta；git 侧 `1eb8fa6` 就是 `d34fd04 chore(coop): rebuild the tree to the deployed 1.3.6-beta (5,130,752 / BED16650)`。
- **关键取证**：`enemies.rs` / `nsession.rs` / `ownfill.rs` / `livesync.rs` / `posture.rs` / `puppetguard.rs` 六个 Boss 相关文件在 `v1.3.6-beta`(1eb8fa6) 与 `v1.3.11-beta`(12b70ef) 之间 **diff 全空**（`enemies.rs` 同为 blob `bdd4315…`）。所以回退不会改变 Boss 行为，只会有丢掉 1.3.11 的门同步、我方过场隐藏 + 2 s 宽限和四项只读诊断。
- 1.3.6 那一局（12-13，主机 `log.old.txt` 1797166736 起）没出现尸体卡住的原因在**出手顺序**而非代码：四具身体全部由客机按序处决（全是 `friend 1 …`，主机一次没出手），1797166903 四具全到 0、1797166909 才亮 9302；1.3.11 这一局主机先处决了 1000800 / 1000810 / 1400132，客机 1797241635 亮 9302 时 `stand-in 1400132 hp 1`。
- **本版不含** `cleanup_defeated_boss_body`（第 99 条，87 行，1.3.9/1.3.10 有）——它正是"击败旗标已亮 + lives 0 + 身体仍立着"的兜底。第 102 条以"会污染大字测试"为由删除它的判断是错的。
- 交付：`5,139,968` 字节 / SHA256 `58CF27B6D08686DE9D1C3B5E43DA145CCD2AB391D602C9EC61A8D51589921106`，内嵌 `build 603f28383f`（**与 tag 对得上**——本次先提交再编译，修掉了第 102 条"哈希停在上一提交"的问题）。

## v1.3.11-beta — 2026-12-14（第 102 条）

在 1.3.6 树上只加**日志已证明生效**的两项修复 + 四项只读诊断，用于一次双机实测定位剩余问题。不含第 99/100 条的 `hold_victory_flag`（实测无效）与 Boss 尸体清理（会污染大字测试）。

- **Boss 房门同步**（`doors.rs`，与 `v1.3.9-beta` 字节一致，SHA256 `C43FD481…5C17`）：14 个已知 `OneLoop` 门纳入门同步，`map_flag` 扩到组 1/2/6。证据：1.3.6 的 20 局里 `the friend opened a door` 为 **0 次**，1.3.9 的 2 局里 **6 次**且全部 `0x6BA910 ok = true`。
- **我方过场期间隐藏全部 peer + 结束后 2 秒宽限**（`native.rs` / `puppet.rs` / `cutscene.rs`）：`hide = p.cutscene || cutscene::peer_hide()`，`PEER_HIDE_GRACE = 2 s`。1.3.6 只有 `hide = p.cutscene`，日志显示 `native: CREATED` 比 `cutscene: end` 早 1 秒。宽限部分来自 `exp/1.3.10-peer-hide-grace`，此前未双机实测。
- **诊断 1 · 大字探测器**（`native.rs::watch_remotes` + `log::line_ms`）：peer 的 native remote 创建后 6 秒内每 0.5 秒一行，带毫秒时间戳、remote 年龄/坐标/HP、对方快照动画、我方 `our_cut` / `hide` / `raw` 三态。
- **诊断 2 · 过场旗标时间线**（`cutscene.rs` + `world.rs` + `ownworld.rs`）：过场 start/end/每秒打 `diag: cutscene`，含 `11105999`/`9302` 等关键旗标 live 值、`11105xxx`/`11005xxx` 全段亮灯、每个 peer 的 `cut/native/snap`；own-world 恢复写完打 `diag: own-world restore live after write`。**只读**，不含 `hold_victory_flag`。
- **诊断 3 · Boss 半血**（`bossrules.rs`）：血条出现那一刻打 `diag: boss gauge-on`，含 hp/max、lives、persist 记录、击败/胜利旗标、`boss_persist_on_death`。用来区分"一命已被忍杀"与"血量被重置为未缩放值"。
- **诊断 4 · 崩溃寄存器与栈**（`crash.rs`）：全 16 个寄存器 + 线程号 + 命名栈帧（所有模块，不只 `sekiro.exe`）+ 原始栈字；按 (code, address) 去重，重复每 5 秒最多一行。旧版 `MAX_REPORTS = 10` 让日志在第 10 条后失明——历史日志里"每簇恰好 10 条"是这个上限造成的，不是游戏行为。

已知残留：胜利过场重播的门控旗标未定位（`11105999` 是结果旗标）；大字可能还有第三条路径；KERNEL32 访问违例簇未定性；客机偶发非正常退出。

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

- 上游 xClouD `CooP-Sekiro` 的原始提交 `6c6b9df`，本地仓库的历史起点（tag 名为 `upstream-v1.3.6-beta`，与本地重建的 `v1.3.6-beta` 区分）。MIT 许可证。
- 上游原树没有本地的共享 Boss、汉化、菜单修复；这些都在 6c6b9df 之后累积到第 96 条。

## 实验分支（不进 main）

- `exp/1.3.10-peer-hide-grace`（2026-12-12，提交 `c93b25b`）：过场结束后保持隐藏 2 秒再重建 peer（`cutscene::peer_hide()` / `PEER_HIDE_GRACE`），针对“过场结束同秒重建 remote 的 T-pose”。未双机实测，用户要求主线回 1.3.9 后保留为实验分支。

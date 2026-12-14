# CHANGELOG

只狼联机 mod（`sekiro_coop.dll`）的版本变更史。版本身份 = git tag；逐条调试过程另见 `archive\开发记录_第01-101条.md`。

## v1.3.23-beta — 2026-12-14（第 114 条）

**修 1.3.22 的漏点：客机处决第二阶段的最后一命时，最终 HP 报告根本没发出去，主机仍停在 HP 1，4 秒后被旧清理兜底移走。** 我改成用 `posture` 的处决次数增量判断“我方刚刚处决最后一命”，把主机剩余 HP 放进同一份 `DamageReport`；主机 `host_apply` 清 lives 后，由游戏自己的 HP setter 当帧打到 0，正常死亡。**未双机验证。**

- **1.3.22 实测（客户端 `log (8).txt` / `events (4).txt`，`build 00473e4e4b`）**：
  - `1797263646` 客户端 `boss: gauge now entity 1400132 (was 1000810)`；
  - `1797263648` `posture: own deathblow 1000810: lives 1 -> 0 (total 1)`，**没有** `BOSS_FINAL_HP` / `final deathblow ... carries`；本地 `1000810` 的 HP 仍是 1（`throwprobe ... hp 1/5182 lives 0`），到 `1797263654` 才又命中一次变成 HP 0；
  - 主机 `1797263680` `boss-share: friend 1 took the last life of 1000810 (lives 1 -> 0)` 后面没有 `friend 1 hit ... hp 1 -> 0`，`1797263684` 旧的 `cleanup candidate` / `moved 1000 m below` 把它移走，`1797263686` 才收到迟到的 HP 0。
  - **原因**：1.3.22 的 `final_deathblow_hp_damage` 分支要求外层 `lives_before > 0`；游戏已经先把 `lives` 写成 0，外层读到的是 0，整个分支被跳过（不是方向被证伪）。
- **改法**：在 `posture.client_step` 前后读 `report_hp(id, 0).deathblows`，新增纯函数 `own_final_deathblow(deaths_before, deaths_after, lives_after)`：处决总数增加且 `lives_after <= 0` 才成立；成立时从主机当前 HP 或 `host_hp_seen` 取剩余 HP，加入同一份报告。日志保留 `EVENT BOSS_FINAL_HP entity=... host_hp_left=... local_hp=... added=... host_dead=...`。**不移动、不冻结、不删除身体；HP 0 自然死亡不碰。**
- **保留不动**：1.3.22 的手动清理门回退、1.3.20 的 No23 latch、门同步/诊断、过场 peer 隐藏、`events.txt`、`flaghold`/`body_up`；**双倍敌人与快速归佛和双倍敌人修补保持 `enabled = true`**。
- 验证：`cargo test -p sekiro_coop --lib` **577 passed / 6 failed**（doctor×2 / optmenu / optmenu_model / resync / settings 既有红）；新增 `own_final_deathblow_uses_the_posture_total_not_stale_lives_before` 用例覆盖 `lives_before` 已为 0 的实测状态；release 编译通过。
- 交付：`5,045,248` / SHA256 `6F1F318A1981F94DAAC4860114D2B7560D5D7FA16B901534445BD8294338CC0D`，内嵌 `build 7cfbac8a1a`（对应代码提交 `7cfbac8`），已部署且哈希一致。
- **若这版还卡**：按用户明确要求直接退回第一版 `v1.3.6-beta` 并全部重来，不在 1.3.22/1.3.23 线上继续叠补丁。

## v1.3.22-beta — 2026-12-14（第 113 条）— **实测未解决**

> **2026-12-14 23:54 双机实测：本版没有解决二阶段卡 Boss。** `BOSS_FINAL_HP` 分支要求 `lives_before > 0`，而游戏在检测到我们处决时已把 lives 写成 0，分支从未执行；主机仍停在 HP 1，4 秒后被旧清理移走。由 1.3.23 改为用 `posture` 死亡次数增量检测。

**让 Boss 正常被处决、正常死亡消失，不再靠“移走/隐藏尸体”收尾。** 客机处决最后一命时，把主机副本剩余的 HP 放进**同一份处决伤害报告**；主机 `host_apply` 清 lives 后，由游戏自己的 HP setter 当帧把 HP 降到 0，游戏自己播死亡动画并移除。撤回 1.3.20 的“HP 0 替身也清”和 1.3.21 的“旗标一亮立即移走”；**HP 0 是自然死亡，永不碰**。门、过场、events、flaghold/body_up、No23 latch 全部保留；**双倍敌人保持启用**。

- **依据（1.3.17 实测 `build f22b38d581`，2026-12-14 22:20）**：同一局中，只有 `1400131` 的主机处理同时出现 `friend 1 report 1400131: deathblows +1` 和 `friend 1 hit 1400131: hp 1 -> 0`，随后快照 `1400131=0`、`audit: boss / miniboss 1400131 died here`，走的是正常死亡；`1000800` / `1000810` / `1400132` 只收到 deathblow、没带上同一份最终 HP，主机快照一直停在 HP 1，后续 `friend hit ... hp 1 -> 0` 也仍被游戏钳在 1。第一版（17:45，`build 1eb8fa6366`）同场四具都随最终 HP 归 0 消失；后来的 `persist` 跳过 ForceDead、`pending_death`、清理移尸一层层兜底，只是把“最后 HP 没送到”的症状藏起来。
- **改法**：`BossShared` 增加 `host_hp_seen`，记住主机最近上报的 Boss HP；`shared_boss_client` 检测到**我方处决拿走最后一命**且主机没有同时判死时，计算 `final_deathblow_hp_damage(host_hp_left, local_hp, host_dead)`，把它加进本帧 `dealt_hp`。同一份 `DamageReport` 带 deathblow 和剩余 HP 到主机；主机先清 lives，再用自己的 HP setter 把 HP 打到 0，正常播死亡。**不调用 ForceDead、不冻结、不搬移。**
- **清理门回退**：`defeated_body_cleanup_wanted` 恢复为 `(击败旗标已亮 || pending_death) && HP > 0`，`BOSS_CLEANUP_DELAY` 恢复为 3 秒；只保留“真的还站着不走”的兜底，正常的 HP 0 死亡（正牌与替身一样）一律不碰。1.3.20 的 `is_stand_in` HP 0 放行和 1.3.21 的 `Duration::ZERO` 均撤回。
- **保留不改**：`SOFT_FAILS_LATCH = 1`（No23 latch 防双侧 `0x1fcb4f3` 崩溃）、门同步/诊断、过场 peer 隐藏、`events.txt`、`flaghold` / `body_up`。**双倍敌人与快速归佛和双倍敌人修补保持 `enabled = true`**。
- 验证：`cargo test -p sekiro_coop --lib` **576 passed / 6 failed**（doctor×2 / optmenu / optmenu_model / resync / settings 既有红）；新增 `final_deathblow_report_carries_the_hosts_remaining_hp` 与 HP 0 不清理单测通过；release 编译通过。
- 交付：`5,053,952` / SHA256 `D3C899F58085F878D4966257EFBE4F1D106419728068AA4C0A778F5EAAAB53F4`，内嵌 `build 00473e4e4b`（对应代码提交 `00473e4`），已部署且哈希一致。
- **未双机实测**。**下次看**：客机应出现 `boss-share: final deathblow on {id} carries {n} host HP in the same report` 和 `EVENT BOSS_FINAL_HP`；主机同帧应出现 `friend 1 hit {id}: hp 1 -> 0`，然后正常死亡；不应再出现 `defeated boss body ... frozen and moved 1000 m below` / `cleanup candidate`。若主机仍停 HP 1，请保留同秒的 `friend report`、`posture: friend deathblow`、`friend hit` 和 `BOSS_HP_WRITE` 行。

## v1.3.21-beta — 2026-12-14（第 112 条，**被否决的中间构建**）

> **不要使用或打 tag。** 该构建把“击败旗标已亮的所有 HP 0 Boss 身体立即移到地下”，用户明确否决：要 Boss 正常被处决、正常消失，不是用清理代替。1.3.22 已撤回这一方向。

**（错误方向的记录）修 1.3.20 实测仍存在的“Boss 已结束、血条已消失，但正牌分身/双倍敌人替身还站在场上”**：击败旗标一亮，本场所有仍加载且 `lives = 0` 的 Boss 身体立即清走，不再等 3 秒、不再只清替身；1.3.20 的 No23 latch（防双侧 `0x1fcb4f3` 崩溃）和各版已解决的门、过场、日志、9302 判定全部保留。**双倍敌人保持启用**。

- **1.3.20 双机实测（`build dace533b64`，双倍敌人开）**：`log (7).txt` / `events (3).txt` 显示客户端 `1797262277` 离开并恢复自己世界后正常退出（`SESSION_END`），没再出现 `0x1fcb4f3`，说明 1.3.20 的 latch 修复有效。但 `1797262248` 的 `flag 9302 on` 行是 `ring=1000810 hp Some(0) lives Some(0), stand-in 1400131 hp 0, stand-in 1400132 hp 0`；旧的 `defeated_body_cleanup_wanted` 只放行 `is_stand_in` 的 HP 0 替身，正牌 1000810 被“HP 0 = 自然死亡”跳过，替身又要等 `BOSS_CLEANUP_DELAY = 3 s`，所以血条已经没了、截图里还能看到两只站着的 Lady Butterfly。**对照第一版（17:45，`build 1eb8fa6366`）**：同场同样有 1400131/1400132，但它们都正常从 `hp 1 -> 0` 并消失，9302 在全部死后才亮；后来 `persist` 跳过 ForceDead、`body_up`/`pending_death`/延迟清理一层层兜底，才产生这个残留窗口。
- **改法**：`defeated_body_cleanup_wanted(hp, defeat_flag, pending)`：旗标已亮时，任何仍加载的 `lives == 0` 的 Boss 身体都可清（正牌分身或替身、HP 0 或 HP 1 一视同仁）；旗标未亮时只保留对 `pending_death` 且 HP > 0 的身体的宽限清理。`BOSS_CLEANUP_DELAY = Duration::ZERO`，不再等 3 s。清理动作仍是冻结、`make_puppet`、移到地下 1000 m，不用 ForceDead。
- **保留不动**：`SOFT_FAILS_LATCH = 1`（No23 首次失败即 latch、防双侧崩溃）、门同步/门诊断、过场 peer 隐藏、`events.txt`、`flaghold`/`body_up`。**双倍敌人与快速归佛和双倍敌人修补保持 `enabled = true`**（用户固定配置，不是 bug）。
- 验证：`cargo test -p sekiro_coop --lib` **575 passed / 6 failed**（doctor×2 / optmenu / optmenu_model / resync / settings 为既有红，无新增）；新增/替换的清理单测覆盖“旗标亮时 HP 0 正牌身体也可清、开战期间不清、延迟为 0”。release 编译通过。
- 交付：`5,039,616` 字节 / SHA256 `57734B9F50EC91133C789C5562CA4032A0A33000743F09BCD6A9EC1164BBFCC0`，内嵌 `build d4d14e8b3a`（与代码提交 `d4d14e8` 对得上），已覆盖部署且哈希一致。
- **未双机实测**。**下次看**：旗标亮起同帧应出现 `cleanup candidate 1000810 / 1400131 / 1400132` 并紧接 `moved 1000 m below`（没有 3 秒间隔）；画面里 Boss 血条消失后不应再看到站着的 Lady Butterfly；若仍有残留，记录它是哪个 entity id 以及是否 `lives > 0`（那就不是清理能碰的身体）。

## v1.3.20-beta — 2026-12-14（第 111 条）

**1.3.19 双机实测确认 Boss 旗标链路已通，但留下两个收尾问题：击败旗标亮起时两只 `双倍敌人` 替身仍以 HP 0 留在世界内；以及 Boss 过场后原生会话 No23 失败，双方在离场/恢复自己世界时同时崩在 `sekiro.exe+0x1fcb4f3`。本版各修一处，崩溃修复待双机复测。** 门、过场、3 年前、奖励与共享 Boss 血量判定均未改。

- **实测结论（两端 `build b8f4d7d54a`）**：客机 `log (6).txt` / `events (2).txt`、主机 `natives\联机mod\log.txt` / `events.txt`。
  - Boss 链路正常：客机无 `flaghold`；`1797260922`（客机）/ `1797260954`（主机）双方 `BOSS_DEFEAT_FLAG flag=9302 ... verdict=defeated`，随后胜利过场、奖励与 `9302` 跨端落地均出现。1.3.19 的 `body_up` 修复有效。
  - **问题 1（替身收尾）**：旗标行里 `stand-in 1400131 hp 0, stand-in 1400132 hp 0`，两具替身在 HP 0 时仍在世界内。`cleanup_defeated_boss_body` 的旧门规定所有 HP 0 身体一律跳过（本意是不碰自然死亡的正牌 Boss），于是这两具“额外身体”没人收；截图里两只无血条的蝴蝶夫人即对应此时段。**改法一**：新增纯函数 `defeated_body_cleanup_wanted(hp, stand_in, defeat_flag, pending_death)`：战斗已结束（旗标已亮或有 `pending_death` 标记）时，HP > 0 的老路径照旧；HP 0 只有 `bosses::is_stand_in(id)` 的替身才允许清理。清理仍等 `BOSS_CLEANUP_DELAY = 3 s`、过场中不抢，动作仍是 freeze + make_puppet + 移到地下 1000 m，不用 `ForceDead`。**正牌 Boss 的 HP 0 自然死亡仍一律不碰**。
  - **问题 2（离场/恢复世界时双侧崩溃）**：过场后双方原生会话重新 ENGAGED；`1797260946` 客机报 `nsession: DISENGAGED ... no ownership list (23) within 5 s ... failure 1`，主机 `1797260978` 收 `peer left generation 3 (No23, latch false)`。因 `SOFT_FAILS_LATCH = 3` 且首轮不 latch，主机 `1797260983` 又起第 4 代握手；客机 `1797260948` 用断绝之线离开、`1797260950` 恢复自己世界并传送，`1797260952` 崩在 `sekiro.exe+0x1fcb4f3`（`write of 0x7df300007dfb`，栈含 `sekiro.exe+0x1fcb4f0` 多次）；主机 `1797260988` 停帧，Windows 事件日志 `23:09:48` 记录主机同样 `0xc0000005 @ +0x1fcb4f3`，本机转储 `sekiro.exe.13620.dmp` 的异常地址与栈一致。**改法二**：`SOFT_FAILS_LATCH = 1`（新增纯函数 `no23_latches`）：首次缺失 23 就 latch 本世界 fallback、不再同世界重握手，下一次读档再试原生会话。**未改**任何握手协议/包格式；目标端不会再在客机离场/恢复世界的同时发起第 4 代握手。**是否根治 `0x1fcb4f3` 仍需双机实测**；本机转储的异常线程为渲染线程，调用链中有 `SekiroFPSUnlock.dll` / `me3_mod_host.dll`，游戏侧坏指针的具体来源仍需下一局验证。
- 验证：`cargo test -p sekiro_coop --lib` **575 passed / 6 failed**（doctor×2 / optmenu / optmenu_model / resync / settings 为既有红，新增两条均过）；`check-version.ps1` `version check OK`；release 编译通过（既有 rc.exe / dead_code 警告）；两处新判定均有纯函数单测。
- 交付：`5,040,128` 字节 / SHA256 `4569B74810A2D144480532C9DC86072E837526FC46F119D10B8E897960A9D78D`，内嵌 `build dace533b64`（与代码提交 `dace533` 对得上）。已覆盖部署，部署哈希与构建产物一致。
- **未双机实测**。**下一局看**：①旗标亮起后约 3–4 s，两端应各出现 `boss-share: cleanup candidate 1400131/1400132 ... HP 0` → `defeated boss body ... still in the world at HP 0 ... corpse cleanup`，随后两只替身消失；不应出现对 `1000800/1000810` 的清理行。②客机 No23 失败行应带 `fallback latched: enemies stay local here, our own sync (mode 4) with it for the next world`，主机不应再出现紧接的 `handshake generation 4`；客机离开/回自己世界后两端均应存活。③若 `0x1fcb4f3` 仍复现，下一份转储按“首轮 No23 失败前主机是否已发 23（`types` 的 23 tx 计数）”与“主机是否又起新握手”两列核对。

## v1.3.19-beta — 2026-12-14（第 110 条）

**Boss 死亡路径的根因：`hp > 0` 把「朋友打死的那具」当成还在打，于是客机扣住自己的 9302 不发、主机永远收不到战斗结束的信号。改成「HP > 1 或还有命」才叫活着。** 门、过场、3 年前一律未动。

- **1.3.18 双机实测（决定性）**：两端 `build d1620fc843`，主机 = 客机 + 10.289 秒（`SESSION_START` 1797259653.162 / 1797259642.873）。
  - 主机 `events.txt` session2 **30 次写 HP 0 全部失败**：`1000810` 16 次、`1400132` 14 次，每条都是 `before=1 after=1 lives=0 ok=true`。`ok=true` 只代表 `posture::set_hp` 被调用，读回仍 1——**游戏的 HP setter 把活着的 Boss 身体钳在 1，HP 只有游戏自己跑 HBD 才会到 0**。1.3.18 的「立即写死」与「15 次重试」因此完全无效。
  - 客机 `events (1).txt` 1797259846：`BOSS_DEFEAT_FLAG flag=9302 by=written by the game itself body=1000810 hp=1 verdict=copy_kill`——**客机自己的游戏已判定这场打完**，随后 1797259875 进胜利过场、1797259878 结束。
  - 客机 `log (5).txt` 只有一条 flaghold，但它就是全部答案：`flaghold: our 9302 on (Lady Butterfly defeated) not sent: entity 1000810 is still here at HP 1: a copy's kill (#1)`。
  - 主机整天 session2 **0 条 `flaghold`、0 条 `BOSS_DEFEAT_FLAG`、0 条 `friend set flag 9302`**——旗标根本没发出去。
  - 结局：主机两具尸体被 1.3.18 的兜底清理在 1797259812 / 1797259869 沉到地下 1000 m，战斗永不结算，直到 `1797259941 boss: gauge now entity -1`（回标题）才清空血条。这就是「都卡住了最后」。
- **根因**：`flaghold::alive_body` 与 `bossrules::standing_body` 都用 `hp > 0` 判「这具还在打」。朋友拿走最后一命后身体停在 HP 1，于是**永远算还在打**：`hold_send` 不让自己的旗标出门，`hold_from_peer` 也不让朋友的旗标进门。
- **改法一（根因）**：新增 `bosses::body_up(hp, lives)`——`HP <= 0` 倒、`HP > 1` 活着、`HP == 1` 看 `lives`（还有命才算活着；`lives` 读不到按 1 保守处理）。
- **改法二**：`flaghold::alive_body` / `standing_body` 改成带 `lives` 的三元组，learned stand-ins 一并计入；`bossrules::standing_body` / `last_body_still_up` 同步，且**判定门也把 stand-ins 算进去**（此前只看 `final_entities`，主机那具 `1400132` 本来在门外）。
- **改法三**：`ringout_now` 的 ring 串加 `lives`——以后 `1000810 hp 1 lives 0` 与 `hp 1 lives 1` 一眼可分。
- **改法四（删噪音）**：1.3.18 的 15 次 HP-0 重试与 `BOSS_STUCK` 全部删除（已实测证伪），只留一次写入 + 一条 `BOSS_HP_WRITE` 作证据；`PendingDeath` 缩成 `{ at }`，职责变成「这具已完结」的标记。兜底清理在没有旗标时等 `BOSS_PENDING_GRACE = 4 s`（给旗标一个到达窗口），有旗标仍是 3 s。
- 预期：客机的 9302 立即发往主机 → `hold_from_peer` 不再拦 → `apply_friend_flag` → **游戏自己结束战斗、播胜利过场、给奖励、移除尸体**；主机 `pump_flags` 的判定也从 `copy_kill` 变成 `verdict=defeated`。
- 验证：`cargo check` 干净（仅既有的 rc.exe 警告）；`cargo test -p sekiro_coop --lib` **573 通过 / 6 既有红**（doctor×2 / optmenu / optmenu_model / resync / settings，无新增；新增的两条测试正是 `HP 1 + lives 0`）；`check-version.ps1` `version check OK`；release 编译 16.55 s；DLL 字符串核对 `1.3.19-beta` ×3、`1.3.18-beta` ×0、内嵌 `build b8f4d7d54a` 与 tag `v1.3.19-beta`(b8f4d7d) 对得上（先提交再编译）。不备份 DLL，游戏未运行，直接覆盖部署，部署后哈希与构建产物一致。
- **未双机实测**。**下次看**：①客机应**不再**出现 `flaghold: our 9302 … not sent`；②主机应出现 `boss: defeat flag 9302 on (… written by us …)` + `BOSS_DEFEAT_FLAG … verdict=defeated`，并播胜利过场；③`boss-share: cleanup candidate` 应显著减少或不再出现（游戏自己收尸）；④若主机仍无 9302，就看客机那条 flaghold 是否换了身体 id（说明还有第三处 `hp > 0` 口径）。
## v1.3.18-beta — 2026-12-14（第 109 条）

**Boss 死亡路径：客机拿走最后一命的瞬间，主机立即把自己的副本写死。顺带解开 `flaghold` 死锁、修掉 boss-share 日志预算整局不重置。** 门、过场、3 年前一律未动。

- **1.3.17 双机实测结论**：两端 `build f22b38d581`；主机 = 客机 + 32 秒（用 `CUTSCENE_START` 校准）。四具身体**全部由客机处决**。用户报的两条症状在日志里一一对上：
  - **① 一阶段延迟杀、没看到死亡/消散 = `1000800`**。主机 `1797258033 boss-share: friend 1 took the last life of 1000800 (lives 1 -> 0)` → `posture: friend 1 deathblow 1000800: lives 1 -> 0`，**之后主机全文没有 `friend 1 hit 1000800: hp 1 -> 0`**；`1797258041 ownfill: BOSS 1000800 take why=wanted_boss game_owned=1` → 255 ms 后 `drop why=dead or unloaded pos=None hp=None` → `1797258042 audit: boss / miniboss 1000800 died here`。**卡 9 秒**，而且是被游戏卸载掉的，不是死亡动画。
  - **② 二阶段站着 = `1400132`**。客机 `1797258054 posture: own deathblow 1400132: lives 1 -> 0`；主机 `T host` 快照里 `E=1400132:…,1` 从 `1797258068` 一直保持 HP 1 到 `1797258148`（**约 80 秒**），中间 `1797258059` / `1797258122` 两次 `friend 1 hit 1400132: hp 1 -> 0` 都没生效；`1797258122 flaghold: peer's 9302 on (Lady Butterfly defeated) held: our entity 1400132 is still here at HP 1: a copy's kill (#1)`。从客机处决到主机自己补一刀（`1797258143`）**89 秒**，败北旗标 `1797258149` 才落地（95 秒）。
- **根因（两条同源）**：客机处决的瞬间，它本地那具立刻死掉并离开 `boss_chrs()`，于是**客机再也不会为这具发 HP 报告**——`boss-share: our hit on X: hp 1 -> 0` 只在 `1400131` 那一帧抢到了（恰好在尸体离开列表之前），另外三具一条都没有。主机那具停在 **HP 1 / lives 0**，没有 HP 0 的写入来源；`posture::host_apply` 本身不写 HP 0，只清 lives 并返回 `apply_hp`，调用方要 `apply_hp && delta > 0` 才写，而 `delta` 来自客机累计的 `dealt_hp`——**客机一死这条链就断了**。
- **死锁**：`cleanup_defeated_boss_body` 的门是 `enc.defeat_flag` 为真，而 `flaghold` 正是因为尸体还活着才扣住这个旗标——兜底清理永远等不到。
- **改法一（根因）**：`shared_boss_host` 在 `host_apply` 之后，只要 `lives_before > 0 && lives_after == 0`（且不是我们自己的处决刚拿走这一命），立刻对本地那具写 HP 0。lives 此时已是 0，游戏的 setter 不会把 0 抬回 1（`posture::set_lives` 的注释：`HP 0 with lives left is floored back to 1 by the game's setter, so the death must clear the lives first`）。
- **改法二（重试 + 兜底）**：写完读回，仍 `after > 0` 就进 `pending_death`；之后每 200 ms 重试一次、最多 15 次（3 秒），每次记一条 `BOSS_HP_WRITE`（`why=retryN before= after= lives=0 ok=`）。重试耗尽记一条 `BOSS_STUCK`（`entity= hp= lives=0 for=Ns retries=`），交给兜底清理。身体离开 `boss_chrs()` 时清除标记（同一 entity id 会在下次加载时回来）。
- **改法三（解死锁）**：`cleanup_defeated_boss_body` 的旗标门加一条旁路——**`pending_death` 里的身体不需要败北旗标**，照常走 `BOSS_CLEANUP_DELAY` 后冻结下移。日志行同步区分 `defeat flag N true` 与 `defeat flag N held, the friend took this body's last life`。
- **改法四（日志预算）**：`boss_shared.logs` / `cleanup_logs` 计数到 20 就整局不再涨（8 处共用、从不重置），于是长战斗第一分钟之后 boss-share 全线静默——这正是本轮一开始看不清的直接原因。现在改成 **10 秒一个窗口**，`shared_boss_frame` 开头按时间重置。
- **新增两条 EVENT**：`BOSS_HP_WRITE` 与 `BOSS_STUCK`。`event()` 不受限流，下一局可以直接看出"写了 0 为什么没生效"。
- 验证：`cargo check -p sekiro_coop --release` 干净（仅既有的 rc.exe 警告）；`cargo test -p sekiro_coop --lib` **571 passed / 6 failed**（doctor×2 / optmenu / optmenu_model / resync / settings，与基线同 6 条，**无新增**）；release 编译通过。
- 交付：`5,145,600` 字节 / SHA256 `45222D3C1DC07D98805A37A860F472909E50405426C7E42332E4AB4A57E1123D`，内嵌 `build d1620fc843`（与 tag `v1.3.18-beta` 对得上）。不备份 DLL，游戏未运行，直接覆盖部署，部署后哈希与构建产物一致。
- **未双机实测**。**下次看**：①`events.txt` 里 `BOSS_HP_WRITE` 的 `after=`——`after=0` 说明一次写死成功（问题消失）；`after=1` 说明游戏在抬回，15 次重试后 `BOSS_STUCK` 会给出 `for=` 秒数；②`1000800` 那一具是否还有 9 秒延迟；③客机侧替身最大血量错配（主机 `1400132` max 5182 / 客机 2591，客机报 `host hp 5182 clamped to 2591 (local body max)` 25 次）**本版未动**；④1.3.16 的两项门诊断仍未验证；⑤3 年前过场重播仍未测。

## v1.3.17-beta — 2026-12-14（第 108 条）

**日志改造：新增 `events.txt` 毫秒时间线 + 接上 15 个 `EVENT` 调用点。门与 Boss 行为一字未改。** 用户支持"根上改造"——此前每轮只能看到下一个症状，因为诊断太薄。

- **取证**：`log::event()` 早就存在（`log.rs` 注释写着 `Planned kinds: BOSS_START, BOSS_END, DEATH, WIPE, REST, LOAD, RELEASE. Already used: SESSION_START`），但全仓库**一个外部调用点都没有**，只有 `session_header()` 里的 `SESSION_START`——结构化时间线是个空壳。主日志是 `[<秒>] <文本>`、8 MiB 轮转、诊断行与噪音混在一起。
- **为什么不能直接给主日志加毫秒**：`coop-audit\src\lib.rs` 的 `parse()` 要求方括号内**全是数字**（`n.bytes().all(|b| b.is_ascii_digit())`），带小数点会落到 `_ => (last, raw)` 分支，所有 `starts_with("CRASH?")` 判断全废；`classify_previous` 也读主日志尾部。**所以主日志格式一字未动**，改用旁路文件。
- **改法一**：`log.rs` 新增 `events.txt`（与 `log.txt` 同目录），只收 `EVENT` 行，格式 `[<秒>.<毫秒>] EVENT <kind> <detail>`，独立 32 MiB 轮转（`events.old.txt`）。`event()` 同时写两个文件；`line_nowait` 的退出 / 崩溃行也镜像到 `events.txt`（用独立 handle），所以会话最后写的那行不会随进程消失。
- **改法二**：15 个调用点接上 `log::event()`——`CUTSCENE_START` / `CUTSCENE_END`（`cutscene.rs`）、`NATIVE_CREATED` / `NATIVE_REMOVED`（`native.rs`）、`DOOR_OPENED` / `DOOR_TOGGLED` / `DOOR_REOPEN`（`doors.rs`）、`BOSS_STANDIN` / `BOSS_DEFEAT_FLAG`（`bossrules.rs`，后者分 `verdict=copy_kill` 与 `verdict=defeated`）、`BOSS_LAST_LIFE`（`enemies.rs` 4 处，带 `who=ours|friendN|host` 与 `reward=here|there`）、`BOSS_BODY_SPARED`（`persist.rs`）。`event()` 永不限流，`note_log` 的 `MAX_LOG 20` 不影响它。
- **改法三（顺带修掉的既有 bug）**：`build.rs` 没发 `rerun-if-changed`，Cargo 因此只在**包内文件**变化时重跑它——而 `git commit` 不动 `src/` 下任何文件，于是"先提交再编译"这条约定**失效**：v1.3.17-beta 第一次编译出的 DLL 内嵌的是 `build dbb7b108b7`（提交前的 HEAD），不是 `47bb762`。现在 `build.rs` 监听 `src`、`Cargo.toml` 与 `../../.git`，"提交再编译"名副其实。
- 验证：`cargo check` 干净（仅既有的 rc.exe 警告）；`cargo test -p sekiro_coop --lib` **571 passed / 6 failed**（doctor×2 / optmenu / optmenu_model / resync / settings，与基线同 6 条，**无新增**）；release 编译通过。
- 交付：`5,143,040` 字节 / SHA256 `6F14E6BD971D25414D1BB387CA3F5C200DA75608AC6EA09C9CD2E9F6F416401F`，内嵌 `build f22b38d581`（与 tag `v1.3.17-beta` 对得上）。不备份 DLL，游戏未运行，直接覆盖部署，部署后哈希与构建产物一致。
- **未双机实测**。**下次看**：①`events.txt` 里 `CUTSCENE_END` 与 `NATIVE_CREATED` 的毫秒先后——大字那条线的直接证据；②`BOSS_LAST_LIFE` 的 `who=` 与 `BOSS_DEFEAT_FLAG` 的 `verdict=` 序列，一次看全一整局的出手归属；③**客机要连 `events.txt` 一起发**（与 `log.txt` 同目录）；④1.3.16 的两项门诊断仍未验证；⑤3 年前过场重播仍未测。

## v1.3.16-beta — 2026-12-14（第 107 条）

**两项只读诊断：重开路径每次尝试记一行 + 首个被朋友打开的门做一次性原始字节转储。** 1.3.15 的门行为与 Boss 行为一字未改。

- **1.3.15 双机实测结论（本轮最重要的信息）**：主机 `log.txt` session `1797255976`、客机 `log (3).txt` session `1797255957`，两端都是 `v1.3.15-beta build 88b97eff8d`。
  - **门同步生效**：主机 4 次 `doors: the friend opened a door: door flag {61000402, 61000701, 61000400, 61100610} … opened (0x6BA910 ok = true, N so far)`（@1797256077 / 1797256080 / 1797256090 / 1797256197）。
  - **1.3.14 的 `persist` 门验证通过**（这正是 1.3.13 那个"客机先处决替身"的场景）：主机 `1797256127 boss-share: friend 1 took the last life of 1400131` → `1797256127 dead-set: 1400131 is a boss body still in its fight: no ForceDead, the boss-share mirror kills it`；客机 `1797256095 posture: own deathblow 1400131` → `1797256096 dead-set: 1400131 is a boss body still in its fight: no ForceDead`。**没有** `after our ForceDead`。
  - **Boss 行为干净**：四具（1400131 / 1000800 / 1000810 / 1400132）全部正常死亡，两端 `defeat flag 9302 on` 四具全 `hp 0`，**0 行 `cleanup`**，两端 `EVENT SESSION_END … exiting normally`。
  - 过场：`native: CREATED` 落在 `cutscene: end` 之后 1–2 秒（主机 1797256120→6121、1797256197→6198；客机 1797256088→6089、1797256164→6166）。
  - 3 年前过场重播**仍未测**（客机 1797256200 那段 8.8 秒过场后 34 秒就退出了）。
- **但按 E 那条查不出来**：主机 `1797256110` 确实按了 E（`state: … (anim 700200)`）并触发 `doors: our ObjAct toggled door flag 61000400 off, but the friend had opened it: kept on (1 so far)`，可重开路径**一行日志都没有**。`open_if_closed` 在 `d.running` / 旗标为 off / 已经开着 / 对象找不到时都直接 `return false` 且不记日志，所以从日志分不清"E 其实没关门（问题已消失）"还是"重试 6 次全失败"。
- 改法一（步骤 1b，每次尝试一行）：`doors: reopen try N/6 for door flag F: <verdict>; before: [slot .. idx .. running .. flag_on .. looks_open ..]`，verdict = `opened` / `still closed, retry` / `nothing to do`；`before` 是**尝试前**的状态，这才是"按 E 到底关没关门"的唯一证据。
- 改法二（一次性转储）：首个被朋友打开的门转储 ObjAct info 304 字节 + state 对象 0x80 字节（`doors: dump door flag {id} info @ {addr} (304 bytes): <hex>` / `… state @ {addr} (0x80 bytes): <hex>`）。**原因**：`OBJ_ACT_PARAM_ST` 没有任何字段说明"这是门"，但它的 `sp_qualified_pass_event_flag` / `sp_qualified_type` / `sp_qualified_id` 是控制"E 开启"提示是否出现的资格字段；ObjAct info 只暴露 `INFO_INDEX` / `INFO_HANDLE` / `INFO_RUN_STATE` / `INFO_STATE` / `INFO_SUB`，**没有 param row id**，够不到那一行——转储就是用来在原始字节里找这个 row id 的。
- 验证：`cargo check` 干净；`cargo test -p sekiro_coop --lib` **571 passed / 6 failed**（与基线同 6 条，无新增）。
- 交付：`5,128,704` 字节 / SHA256 `348F66C91E48EB3C96984F267F65304DB97DF2346C2818DB6A4BBC665864EFDD`，内嵌 `build 989d5690cf`（与 tag `v1.3.16-beta` = 提交 `989d569` 对得上，先提交再编译）。按用户要求不备份 DLL，直接覆盖部署。
- **未双机实测**。下次看：①按 E 之后应出现 1–6 行 `doors: reopen try N/6 …`，从 `before:` 的 `running` / `flag_on` / `looks_open` 与 `verdict` 判断 E 到底有没有关门；②`doors: dump door flag … info @ …` 与 `… state @ …` 两行十六进制——在 info 的 304 字节里找一个小整数（`OBJ_ACT_PARAM_ST` 的 row id），找到后就能读 `sp_qualified_*`。

## v1.3.15-beta — 2026-12-14（第 106 条）

**门同步：取回 1.3.9 的 `doors.rs`，并补上"按 E 之后门重新关上"的重开。** Boss 相关六个文件与 `persist.rs` 与 1.3.14 逐字节相同——这一版**不碰 Boss 行为**。

- 现象：1.3.14 实测那局两端 `door 0`、**0 次** `the friend opened a door`，主机和客机都得自己重新开 Boss 房门。
- 取证（1.3.14 日志）：门的同步其实**在跑**——客机播 ObjAct 动画 700300 / 700200 后，主机立刻打出 `doors: flag 11005136 / 11005125 / 11005400 counts as a door flag (the friend set it right after an ObjAct animation)`。但两条通道都被闸死：
  - **入站 `friend_flag`**：`61000400 / 10_000_000 % 10` = **6**，那 14 个门的旗标**全是 group 6**，而 1.3.6 的 `map_flag` 只认 group 1 | 2 → `friend_flag` 一进门就 return。
  - **出站 `EV_OBJACT`**：`should_sync_objact` 只放行 guard door，这一局两端 `door 0`。
  - 而主机识别到的 `11005136`（group 1）只是**进度旗标**，对不上任何一扇门的 `Door.flag`，所以永远开不了门。
- 改法一（取回 1.3.9 / `fb7c790` 的 `doors.rs`，+23 / −6）：`ONELOOP_DOORS` 14 个旗标 `61000400, 61000401, 61000402, 61000670, 61000701, 61100610, 61100690, 61100691, 61110602, 61110603, 61110604, 61110605, 61110703, 61110705` + `one_loop_door()`；`scan()` 把它们归进 `door_flags` 而不是 `non_door_flags`；`map_flag` 放行 group 6。**这 14 个旗标与 1.3.14 那局两端扫到的门旗标完全对得上**（主机 5 个 `6100xxxx`、客机 9 个 `6110xxxx / 6111xxxx`）——两端扫描时站在不同街区，所以集合不重叠，不是数据不一致。1.3.9 的 2 局实测里 `the friend opened a door … ok = true` 出现过 6 次。
- 改法二（新增，+34 行）：`keep_open`（guard 2）原来**只把旗标写回 on，没有任何东西在 ObjAct 动画播完后把门模型重新打开**——`open_if_closed` 只在"朋友的旗标到达"和"休息 / 读档后"两个时机跑。这就是 1.3.11 的"按 E 之后门重新关上"。新增 `State.reopen: Vec<(u32, Instant, u8)>`：`keep_open` 触发时入队，`tick` 的新步骤 1b 在 `REOPEN_FIRST = 400 ms` 后重放开门，之后每 `REOPEN_EVERY = 600 ms` 重试、最多 `REOPEN_MAX = 6` 次（约 3.4 s）；**只在门确实还是关的**（`looks_open == Some(false)`）时重试，门已开或对象找不到就停。`reset()` 与读档时清空。
- **仍未解决**：门开之后 ObjAct 的"E 开启"提示还在（重放只改模型动画与碰撞，没把 ObjAct 交互状态置成已完成）。这条需要 ObjAct 的交互状态字段，**尚未定位到**——1.3.15 只让按 E 之后门自动重新打开，不再需要手动再按一次。
- 验证：`cargo check` 干净（仅既有的 rc.exe 警告）；`cargo test -p sekiro_coop --lib` **571 passed / 6 failed**（与基线同 6 条：doctor×2 / optmenu / optmenu_model / resync / settings，无新增，`doors` 测试全绿）；`git diff HEAD --name-only` 对 `enemies / nsession / ownfill / livesync / posture / puppetguard / persist` 输出为空。
- 交付：`5,120,512` 字节 / SHA256 `A6980B6074AE599EECD6E338534D025D4584F74190FF8817763B5FF97EFCEEDE`，内嵌 `build 88b97eff8d`（与 tag `v1.3.15-beta` = 提交 `88b97ef` 对得上，先提交再编译）。按用户要求**不再备份 DLL**，直接覆盖部署。
- **未双机实测**。下次看：①客机开门后，主机应出现 `doors: the friend opened a door: door flag 6xxxxxxx is on but its door (…) was closed here: opened (0x6BA910 ok = true, N so far)`；②主机按 E 之后，门应在 0.4–3.4 s 内自动重新打开，日志出现 `doors: our own ObjAct toggle closed a door the friend had opened: door flag … opened (… ok = true)`；③**不应**再出现"两端都要重新开 Boss 房门"。

## v1.3.14-beta — 2026-12-14（第 105 条）

**修一条既有 bug：共享 Boss 的替身身体被 `persist` 的 dead-set 用 `ForceDead` 删掉（没有死亡动画）。** 1.3.13 的两项改动都不是成因。

- 现象：1.3.13 实测那局，主机看客机处决时 Boss 没有正常消散。取证：主机 `1797253178 boss-share: friend 1 took the last life of 1400131 (lives 1 -> 0)` → `1797253186 dead-set: 1400131 killed on load (died earlier this session; not paid here yet: our own loot once)` → `1797253188 loot: 1400131 died without our kill, gave drops + sen+xp (bits 0xa0, after our ForceDead)`。`ForceDead` 是直接删除，不播死亡动画。
- 根因：`persist.rs` 的 boss 判据是 `prev.boss || multi_life(lives0) || gauge == Some(id)`。替身 1400131 的 `lives0 = 1`、血条从没在它身上，三条全不成立 → 不算 boss → 掉进 dead-set。二阶段正常是因为 1400132 血条切到过它（`gauge == Some(1400132)`），判据成立 → 跳过 dead-set → 走 HP 镜像正常死亡（`friend 1 hit 1400132: hp 1 -> 0` + `audit: boss / miniboss 1400132 died here`）。
- 改法（`persist.rs`，+16 行）：dead-set 在 `force_dead_one` 之前加一道门——`bosses::encounter_of(id)` 认得它（表内实体或 `learn_stand_in` 学到的替身）**且**这场遭遇战的击败旗标还没亮，就不 ForceDead，交给 boss-share 的 HP 镜像去杀（游戏正常播死亡动画）。旗标亮了之后 dead-set 照旧，所以身体不会永远站着。新增 `State.boss_spared: HashSet<i32>`，每具身体只记一行 `dead-set: {id} is a boss body still in its fight: no ForceDead, the boss-share mirror kills it`。
- **不是 1.3.13 引入的**：`persist.rs` 从 1.3.6 到 1.3.13 一个字没改；上一局没触发只是出手顺序不同（上一局 1400131 是主机自己处决的 `our own deathblow`，自己的身体正常死，压根进不了 dead-set）。1.3.13 的 Boss 尸体兜底两端全文 **0 行 `cleanup`**，一次都没触发。
- 验证：`cargo check` 干净无警告；`cargo test -p sekiro_coop --lib` **571 passed / 6 failed**（与基线同 6 条：doctor×2 / optmenu / optmenu_model / resync / settings，无新增）。
- 交付：`5,112,832` 字节 / SHA256 `CF0179AAA4B31875194907793AF7F6AB6477BF34C399922C12D11772343CD62D`，内嵌 `build 817e9131fe`（与 tag `v1.3.14-beta` = 提交 `817e913` 对得上，先提交再编译）。
- **未双机实测**。下次看：①客机先处决替身时，主机应出现 `dead-set: {id} is a boss body still in its fight: no ForceDead, the boss-share mirror kills it`，且**不应**再出现 `dead-set: {id} killed on load`；②随后应出现 `friend 1 hit {id}: hp 1 -> 0` + `audit: boss / miniboss {id} died here`（走完正常死亡）；③四具在 9302 亮起时仍应全是 `hp 0`。

## v1.3.13-beta — 2026-12-14（第 104 条）

在 1.3.12（= `v1.3.6-beta` 源码基准线）上加两项**行为**改动；1.3.11 的四项只读诊断与门同步**不含**。

- **Boss 尸体兜底，只对"还站着"的身体生效**（`enemies.rs`，移植自第 99 条 / 1.3.9 的 87 行 `cleanup_defeated_boss_body`，**新增 `hp > 0` 的门**）。判据：击败旗标已亮 + lives 0 + **HP > 0** → 等 3 秒（跳过自己的过场）→ `set_freeze_ai(true)` + `make_puppet()` + 移到场景下方 1000 m；不用 `ForceDead`（HP 0 拒绝、HP > 0 只写 HP 0 不跑 HBD）。**HP 0 的身体一律不碰**——它已经正常死亡、播放过死亡动画，搬走会把用户评价为"最正常"的自然死亡变成突兀消失。1.3.9 原版没有这道门，这正是必须改的地方。
- 起因：1.3.12 实测那一局两端都没有留下站着的 Boss（主机 1797248953 / 客机 1797248921 的 `defeat flag 9302 on` 行里三具全是 `hp 0`），但**共享 Boss 的六个文件与 1.3.11 逐字节相同**，差别只在出手顺序——这一局是客机处决两具本体（1000800 / 1000810）、主机处决两具替身（1400131 / 1400132），最后一杀后 11 秒才亮 9302；1.3.11 是主机先处决三具，客机亮 9302 时 `stand-in 1400132 hp 1` 还站着。所以卡尸体是**潜伏 bug、触发条件是出手顺序**，1.3.12 只是没撞上。
- **我方过场期间隐藏全部 peer + 结束后 2 秒宽限**（`cutscene.rs` / `native.rs` / `puppet.rs`，与 1.3.11 同款）：`hide = p.cutscene || cutscene::peer_hide()`，`PEER_HIDE_GRACE = 2 s`。1.3.12 的主机日志里 `native: CREATED` 与 `cutscene: end` 落在同一秒（1797248891 / 1797248969），正是这个窗口。
- **故意不含**：1.3.11 的 `diag: cutscene` / `tpose watch` / `diag: boss gauge-on` / 崩溃命名栈（依赖随基准线回退掉的 `log::line_ms` 与 `ownworld::last_restore_age`，且用户要求日志别再涨）与 `doors.rs` 的 14 个 `OneLoop` 门同步（1.3.11 的"按 E 之后门重新关上"根因——重放只改模型动画与碰撞，没把 ObjAct 交互状态置成已完成——尚未定位到字段，取回等于把问题原样带回）。
- 验证：`cargo test -p sekiro_coop --lib` **571 passed / 6 failed**（与 1.3.6 基线同 6 条：doctor×2 / optmenu / optmenu_model / resync / settings，无新增）；`cargo check` 干净无警告；`check-version.ps1` OK；`check-all.ps1` 全绿。
- 交付：`5,121,536` 字节 / SHA256 `1AB61AF330EF2E04E778DA63A273A13C638A8E5A81C15C73EFEB600171792571`，内嵌 `build 352a83987a`（与 tag `v1.3.13-beta` = 提交 `352a839` 对得上，先提交再编译）。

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

全Boss全精英双倍（原名 主线Boss双倍） v0.3.0

这是什么
- me3 资源包：只复制 Boss / 精英 / 小Boss，普通杂兵一律单只、不复制。
- 覆盖 9 张地图共 58 具复制体（主线 Boss 20 具 + 精英/小Boss 38 具）：
  m10 7、m11_00 7、m11_01 13、m11_02 7、m13 1、m15 5、m17 7、m20 3、m25 8
- 复制体名字统一加后缀“（替）”，只做简体中文（msg\zhocn）。
- 复制体沿用原版模型、NPCParam / ThinkParam 与 AI；param 以纯净 1.06 为底，
  仅替换 11 行 Boss 相关 NpcParam，不引入原包对杂兵数值的改动。
- 附带用户自制的标题菜单汉化 msg\zhocn\menu.msgbnd.dcx；已知 401001 版权行
  “©2019,2020”前缀重复一次，原样保留。
- 不带 script / talk / 其他语言 msg：复制体全部复用游戏本体资源，不影响功能。

文件构成（23 个）
- event\         11 个：common / common_func + 9 张地图
- map\mapstudio\  9 个：m10 / m11_00 / m11_01 / m11_02 / m13 / m15 / m17 / m20 / m25
- msg\zhocn\      2 个：item.msgbnd.dcx（复制体名“（替）”）、menu.msgbnd.dcx（标题菜单汉化）
- param\gameparam\gameparam.parambnd.dcx 1 个

使用前提
- 必须用 me3 启动；启用本包。
- 不要同时开启旧「双倍敌人」「主线Boss双倍」及旧修补包：它们与本包写同一套
  event / map / param 路径，会互相覆盖。
- 联机设置保持 boss_shared = 1；本包只负责生成复制体，同步仍由 co-op 的逻辑处理。
- 想同时要「快速归佛」：不要开原「快速归佛」包（同 param 路径会被覆盖）。
  用合并补丁包「快速归佛与全Boss全精英双倍补丁」（不入库，只含合并后的
  gameparam.parambnd.dcx），合并内容只有一处：EquipParamGoods 行 3980 偏移 +0x3e
  87 → 1（1 秒归佛）。该补丁包必须排在「全Boss全精英双倍」之后，原「快速归佛」保持关闭。

已知说明
- 旧「主线Boss双倍」的掉帧问题已修：EMEVD 清理时保留全部条件/控制流指令（条件对不存在
  的复制体求值为 false，安全），只删 bank≥2000 且引用被删复制体的动作/初始化指令；
  经过与踩坑见 docs\handover\全Boss全精英双倍\单元交接文档.md。
- 不带 script / talk / 其他语言 msg 不影响功能（旧「主线Boss双倍」同样不带 script）。
- 若某场 Boss 卡住、血条不显示或复制体不动，记录地图 + 实体 ID 再排查。
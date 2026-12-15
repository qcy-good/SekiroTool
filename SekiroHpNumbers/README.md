# SekiroHpNumbers

只狼：影逝二度（Sekiro 1.06 / Steam PC）的独立血量/架势/异常状态数字显示 mod，单 DLL 注入，基于 D3D11 Present hook + Dear ImGui 叠加层。

这是从零重写的新实现（原名 `SekiroNumbersMod-src` 本地留档不再维护），功能与现有配置兼容。

## 功能

- 显示锁定目标的血量 / 架势 / 燃烧 / 中毒，以及玩家自身血量 / 架势
- 受到伤害、回复、异常状态变化时显示飘字
- 7 种显示格式：简单数值、数值/上限、倍数（以玩家伤害为基准）、倍数/上限倍数、百分比、精确百分比、不显示
- 8 种颜色、游戏内字号、配置窗口字号、6 个 HUD 位置均可在设置窗口调整并持久化
- 设置窗口：游戏内按 **F9** 打开/关闭（打开时独占键鼠并释放光标，F9 或「保存」写回配置）
- HUD 位置可直接用鼠标拖动画面上的青色圆圈
- 字体：把 `.ttf` / `.otf` 放在 DLL 同目录即可自动识别（优先 `SekiroHpNumbers.ttf/.otf`，其次 `NumbersMod.ttf/.otf`，其次目录内唯一字体、`中文黑体.ttf`、排序第一个）；也可放 `font.txt` 覆盖
- 配置与字体都基于 DLL 自身目录（绿色便携）

## 文件

- `config.txt`：DLL 同级目录，首次加载自动生成/补全（兼容原 `NumbersMod` 的 key=value 格式）
- `font.txt`（可选）：第 1 行主字体文件名，第 2 行中文字体文件名（`-` 表示不合并）
- `input_block.log`：输入拦截安装结果，正常应为 `dinput state=2 data=2  user32 hooks=7/7`

## 构建

需要 Visual Studio 2022 + C++ 桌面工作负载（x64）：

```bat
build.bat
```

产物：`build\SekiroHpNumbers.dll`（静态运行时，只依赖系统库）。构建脚本通过 `vswhere` 定位 `vcvars64.bat`，不写死机器路径。

## 许可

本目录自有源码为 MIT，见 `LICENSE`。随附的第三方组件见 `THIRD_PARTY_NOTICES.md` 以及各自目录内许可文件。
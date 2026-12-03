# TextBoost · 文本字号放大

在游戏 **设置 → 游戏** 里，**「UI 布局像素比率」的下方**新增一条 **「文本字号放大」** 滑块：`0 / +2 / +4 / +6 / +8 / +10 / +12`。

滑块按当前画布比例换算，给每个可放大的文本增加固定数量的**屏幕像素**，所以换分辨率或改 UI 布局高度之后不需要重新调。滑块右侧固定显示一条提示：字号放大仅对部分可放大文本有效，放大后可能出现文本重叠。

- `0` 保留原版；拖动立即生效并重绘，不需要重启游戏。
- 只作用于已核对过、有独立文本槽的控件。输入框、滚动列表、自动缩字控件、以及由游戏在运行时改写字号的部分保持原版。
- 空间不足时按可用空间退让，不会强行撑出文本框。
- 本 MOD 只加入这一个滑块，不修改字体、图标、存档或其他设置。它**不注册任何 BepInEx 配置项**，配置管理器里不会出现这个 MOD；当前档位只记在一个私有小文件 `BepInEx/config/TTenYX.TextBoost.txt` 里。

## 安装

1. 安装 BepInEx 5（`xiaoye97-BepInEx-5.4.17`）。
2. 把压缩包解压到游戏目录，或通过 r2modman 安装。
3. 启动游戏，进入 设置 → 游戏。

## 限制

- 字号放大是**屏幕像素增量**，正文和标题加的量相同，所以层级差异会比原版略平；这一点由滑块档位本身决定。
- 部分控件在空间不足时会保持原版，属预期行为，不是失效。
- 与其它修改 `UnityEngine.UI.Text` 生成的 MOD 可能互相影响；发生冲突时以原版显示优先。

## 构建

```bash
dotnet build TextBoost.csproj -c Release
```

离线 ABI 检查（不需要启动游戏）：

```bash
dotnet build tests/Abi/Abi.csproj -c Release
dotnet tests/Abi/bin/Release/net8.0/Abi.dll \
  bin/Release/netstandard2.1/TextBoost.dll \
  "<DSPGAME_Data>/Managed" "<profile>/BepInEx/core" catalog/controls.tsv
```

---

## English

Adds a **Text size boost** slider under **Options → Game → UI layout pixel height**: `0 / +2 / +4 / +6 / +8 / +10 / +12`.

Each step adds that many on-screen pixels, converted to UI units with the live canvas scale, so it stays visually equal across resolutions and UI layout heights. A hint under the row states that only some scalable text is affected and that enlarged text may overlap.

`0` keeps native text; changes apply and redraw immediately. Inputs, scrolling areas, auto-fit text and values the game rewrites at runtime keep their native size. Controls with too little room fall back to native. Nothing else is modified: no fonts, icons, saves or other settings.

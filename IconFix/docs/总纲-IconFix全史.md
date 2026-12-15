# 总纲：IconFix 全史

> 一句话：给《戴森球计划》的「图标选取」面板加一个「图标附带名称」勾选框，并配套两组 Shift 快捷操作——选取时临时取反、文本框内原地补名。
> 逐轮实施细节与全部哈希见 `..\..\0.MOD设计目标\IconFix\实施记录.md`；本文只保留判断、根因与被放弃的方案。

## 需求与最终形态（2026-10-31 发布 1.0.0）

1. 勾选框「图标附带名称」（默认关闭）：开启时点选图标插入「图标+名称」码（`\meik-;`）。
2. Shift+左键点图标：临时取反勾选状态。
3. Shift+左键点文本框里已有的纯图标：原地补名（`\meik;` → `\meik-;`）；Ctrl+点击保留原版查看详情。
4. 生效范围：蓝图介绍/名称/缩略图文字/作者、物流塔标题、星球与恒星备注、行星标记备注等所有图标选取入口。

## 七轮迭代与四个根因

| 轮次 | 触发 | 根因 | 修复 |
|---|---|---|---|
| R2 | 用户要改文案、默认值，加 Shift 取反 | — | 文案/默认值/`IconFixState.ApplyShift` |
| R3 | 勾选框与标签重叠 | 克隆 Text 是右缘锚+160 宽，设左对齐后从按钮外起排 | `FixLabelRect` 改左缘锚、固定起点 |
| R4 | 新增文本框内原地补名 | — | `IconTextUpgrader` + 三个 postfix |
| R5 | 用户实测替换无效 | `TextEventTrigger.enableIconHover` 默认 false 且**无任何代码开启**，图标点击事件链整体不触发 | `IconHoverEnabler` 周期扫描置 true |
| R6 | 物流塔标题/蓝图说明/作者无效 | 游戏订阅链有断点（包装类订阅了仍不触发） | MOD 直订 `Text.onTriggerClick` 兜底 + 同帧门控 |
| R7 | 仍无效，日志实证 | `TextTriggerBounds.index/iconId` 实测恒 0，**不可信** | 重写为 caretPosition 定位 + 回溯验证 |

### 被放弃的方案（勿重走）

- **按 `bounds.index`/`bounds.iconId` 定位**：实测恒 0，一切依赖它的算法必然 miss。定位改用 `InputField.caretPosition`（游戏在 PointerDown 阶段已更新到点击字符处，Click 回调读到即本次点击位置）。
- **自动 popup + 定时截图**：选取器会被原版「点击面板外即关闭」逻辑关掉（尤其用户在操作时），截图拿到的是关闭后的画面。UI 视觉确认只能人工。
- **把旧音轨从有损 MP4 里相减出来当音效**：必须有采样级同相位的无损分轨才能做差；本例有 `.work` 里的 `mix.wav` 预混与旧旁白分轨才成立。

## 修复原版缺陷（超出本 MOD 需求的部分）

`enableIconHover` 无代码开启意味着**原版 Ctrl+点击文本内图标查看详情**在多数输入框一直是坏的。IconFix 的周期扫描 + 直订 `onTriggerClick` 把它一并修好了——宣传与 README 里已如实提及。

## 发布（2026-10-31）

- Thunderstore `TTenYX-IconFix 1.0.0`（quality-of-life）。首次提交被拒：manifest description 超 256 字符，精简中英短描述后成功。
- 图标 v2（蓝图网格卡片 + 标题 + 勾选角标）经用户确认后发布。
- GitHub Release `IconFix-v1.0.0` 附同一 zip。
- 视频：普通话原版 / 舰载终端版（本地 WinRT 康康 + 电子层）/ 云逸版（text-to-speech.cn 真实云逸音色）三版，48 秒 1080p；封面迭代两版后定稿双比例通用版。制作方法沉淀在 DSH skill `mod-demo-video`。

## 并发与遗留

- `src/PickerToggleUI.cs` 存在一处未提交改动（git 状态 M），归属待确认；接手时先 `git diff` 核对内容再决定取舍。
- 配置 `UI/DebugLog` 默认 true（每次 Shift+点击写一行日志），是为排障而设；转正式维护可考虑收敛为 false。

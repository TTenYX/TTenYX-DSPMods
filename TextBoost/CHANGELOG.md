# Changelog · 更新日志

## 0.0.3

- 发布版本：包含下方 0.0.2 的全部修复；本版本无额外代码改动。

## 0.0.2

- 修复：Best Fit / 自动缩字控件不再被强制关掉自动缩字，保持原版拟合（与 README 的「自动缩字控件保持原版」一致）。
- 修复：游戏内切换语言后，「文本字号放大」行的标题、右侧提示与滑块文字会同步刷新。
- 诊断：控件目录记录的是哪一版游戏导出的（表头 0.10.35.29151）；启动时与当前游戏版本比对，失配时在日志里警告「路径可能已漂移、部分控件会回退原版字号」。
- 修复：补丁安装中途失败时会回滚已装钩子并让本会话保持原版字号，不再留下「半套钩子 + 插件已报错」的状态。
- Fix: Best Fit controls keep their native auto-shrink instead of being forced to the nominal size.
- Fix: the text-size row now refreshes its label, notice and value text when the game language changes.
- Diagnostics: the catalog baseline build is compared with the running game at startup and a warning is logged when they differ.
- Fix: a failed patch installation now rolls back the hooks it already applied and leaves vanilla text sizes for the session.

## 0.0.1

- 设置中添加放大字号的功能：在 设置 → 游戏 → 「UI 布局像素比率」下方新增「文本字号放大」滑块，档位 0 / +2 / +4 / +6 / +8 / +10 / +12，按屏幕像素换算，切换分辨率或 UI 布局高度无需重调。
- Add a text size boost slider to the game's own options, right under the UI layout pixel height row (0 / +2 … +12 screen pixels).

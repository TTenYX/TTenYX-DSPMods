# 更新日志 / Changelog

## 0.1.2

- 发布版本：包含下方 0.1.1 的全部修复；本版本无额外代码改动。

## 0.1.1

- 修复：属性行右侧现在有可见握把（半透明底板 + 三道横杠，悬停/拖动时变亮），不再只有一块看不见的拖拽区；命中范围与拖动行为不变。
- 修复：蓝图库 UI 重建后，已销毁的行/拖拽手柄会从内部表里清理，不再逐次累积。
- 修复：配置里的 `General/Enabled` 现在运行期生效（关闭会卸载补丁并清理手柄，重新打开会重新安装）。
- 修复：松手落位前校验面板、蓝图与行仍然有效，避免窗口已关闭/换蓝图时按旧行集合重写 `externalFields`。
- Fix: destroyed rows/handles are pruned from the internal map after the blueprint UI is rebuilt.
- Fix: `General/Enabled` now takes effect at runtime (unpatch and clear handles when off, reinstall when on).
- Fix: drop is validated against the live panel, blueprint and rows before rewriting `externalFields`.

## 0.1.0

- 首个发布版 / First release.

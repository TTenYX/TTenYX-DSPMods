# 分拣器反向 · SorterReverser

在单人游戏中，打开一台**已建成**分拣器的详情面板，点击名称右侧的「反转」标签按钮（环形箭头图标），在弹窗里确认。取货与放货互换，仍使用原来的建筑槽口、传送带落点和筛选条件；不拆除分拣器，也不反转传送带。

- 按钮常态为亮蓝色，鼠标移上去变暗；点击弹出确认框，按 Esc 或「取消」不会改变任何连接。
- 默认等待当前这批货送完再反转；等待期间按钮文字变为「取消」，图标转琥珀色，可随时取消。
- 反转作为一次原子事务执行：连接、姿态、供电、碰撞与渲染状态一起更新，失败会回滚；不会丢货。

配置项 `[General] DiscardHeldCargoOnReverse` 默认关闭。开启后，确认反转成功时直接丢弃这台分拣器手里的货物和增产点数，保留筛选条件；失败或回滚不会丢货。

需要 BepInEx 5.4.17（Thunderstore 依赖 `xiaoye97-BepInEx-5.4.17`）。支持游戏 0.10.35.29151；游戏更新后如提示版本不符，请等待适配更新。

已知限制（v1.0.0）：

- 只处理单个分拣器的方向，不支持批量反转整条产线。
- 物流站、研究站等特殊端点上的分拣器组合，以及跨星球蓝图粘贴后的自动改写，尚未覆盖。
- 未覆盖与其他 MOD 的全部组合；如遇冲突请附 `BepInEx\LogOutput.log` 中 `SorterReverser` 相关行反馈。

许可证：MIT。

---

### English

In single-player, open a built sorter's details panel and click the **Flip** tag button (circular-arrow icon) next to its name, then confirm. Pickup and drop-off swap while the original building ports, belt positions and filter stay unchanged. The sorter is not dismantled and belts are not reversed.

- The button is vivid blue and darkens on hover. Cancelling or pressing Esc changes nothing.
- By default the sorter waits for the current transfer to finish; while waiting the caption becomes **Cancel** and the icon turns amber.
- The reversal is atomic: connections, poses, power, collision and rendering update together and roll back on failure. Held cargo is never lost by a rollback.

The `[General] DiscardHeldCargoOnReverse` setting is off by default. When enabled, a successful confirmed reversal immediately discards the items held by that sorter and their proliferation points. Its filter is preserved. A failed reversal keeps the held cargo.

Requires BepInEx 5.4.17 (Thunderstore dependency `xiaoye97-BepInEx-5.4.17`). Built for game 0.10.35.29151.

Known limitations (v1.0.0): one sorter at a time, no batch mode; special endpoints (stations/labs) and blueprint-driven rewrites are not covered; not exhaustively tested against every other mod.

License: MIT.

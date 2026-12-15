# 分拣器反向 · SorterReverser

在单人游戏中，打开一台**已建成**分拣器的详情面板，点击名称右侧的「反转」标签按钮（环形箭头图标），在弹窗里确认。取货与放货互换，仍使用原来的建筑槽口、传送带落点和筛选条件；不拆除分拣器，也不反转传送带。

- 按钮底色与「设置过滤器」相同，鼠标移上去变亮、按下略深；点击弹出确认框，按 Esc 或「取消」不会改变任何连接。
- 确认后立即反转：分拣器手里已抓取的货物与增产点数会被**直接清空删除**（不会退回背包或任何容器），筛选条件、等级与其他设置保留；不再等待搬运。
- 反转作为一次原子事务执行：连接、姿态、供电、碰撞与渲染状态一起更新，失败会回滚；只有确认成功的一笔才清空手持货，失败或回滚会原样恢复。

确认框会在分拣器有手持货时显示即将丢弃的件数；空手时不显示丢弃警告。v1.0.2 起这是唯一行为，旧的 `[General] DiscardHeldCargoOnReverse` 配置已移除（旧 cfg 中的残留键会被忽略）。

需要 BepInEx 5.4.17（Thunderstore 依赖 `xiaoye97-BepInEx-5.4.17`）。支持游戏 0.10.35.29659；游戏更新后如提示版本不符，请等待适配更新。

已知限制（v1.0.2）：

- 只处理单个分拣器的方向，不支持批量反转整条产线。
- 物流站、研究站等特殊端点上的分拣器组合，以及跨星球蓝图粘贴后的自动改写，尚未覆盖。
- 未覆盖与其他 MOD 的全部组合；如遇冲突请附 `BepInEx\LogOutput.log` 中 `SorterReverser` 相关行反馈。

许可证：MIT。

---

### English

In single-player, open a built sorter's details panel and click the **Flip** tag button (circular-arrow icon) next to its name, then confirm. Pickup and drop-off swap while the original building ports, belt positions and filter stay unchanged. The sorter is not dismantled and belts are not reversed.

- The button uses the same tint as the stock filter tag, brightens on hover and darkens slightly when pressed. Cancelling or pressing Esc changes nothing.
- Confirming now reverses immediately: cargo and proliferation points already held by the sorter are permanently deleted (not returned to the mech or any container). The filter, grade and other settings stay unchanged; there is no wait anymore.
- The reversal is atomic: connections, poses, power, collision and rendering update together and roll back on failure. Only a successful confirmation clears the hand; a failure or rollback restores it exactly.

The confirmation shows how many held items will be discarded; a sorter with an empty hand gets no discard warning. This is the only behaviour since v1.0.2; the old `[General] DiscardHeldCargoOnReverse` setting was removed (a stale key in an old cfg is ignored).

Requires BepInEx 5.4.17 (Thunderstore dependency `xiaoye97-BepInEx-5.4.17`). Built for game 0.10.35.29659.

Known limitations (v1.0.2): one sorter at a time, no batch mode; special endpoints (stations/labs) and blueprint-driven rewrites are not covered; not exhaustively tested against every other mod.

License: MIT.

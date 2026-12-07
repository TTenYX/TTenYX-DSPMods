# Changelog

## 0.3.0

### 中文

- 气巨面板可按资源查看基础丰富度、已建采集器、满仓台数、库存／容量和每分钟理论产量；待建采集器单独计数。资源筛选只改变列表，不影响采集或「铺满赤道」。
- 面板的小矿机密铺只由「取消密铺」按钮取消，按键和关窗不再打断。`Alt+Q` 单点铺设的取消规则不变。
- 矿种汇总行加上深色细分隔线。README 开头新增面板和设置的实机截图。

### English

- The gas giant panel shows each resource's base rate, built and full collectors, storage and capacity, and theoretical output per minute. Pending collectors are counted separately. Resource filters do not change collection or **Fill equator**.
- Panel-started dense placement can only be cancelled with the **Cancel dense placement** button. Keys and closing the panel no longer cancel it. Single-site `Alt+Q` behaviour is unchanged.
- Mineral summaries have subtle separators. The README opens with an in-game screenshot of the panel and settings.

## 0.2.0

### 中文

- 批量采矿面板改为固定高度，矿簇列表可按矿种展开、折叠和排序。新增汇总、矿簇编号、矿机数量和理论产量；可从明细行启动行星蓝标导航。
- 新增「密铺当前采矿机」，空手即可给最近的固体矿簇补铺小矿机。单点密铺可选恢复符合条件的掩埋矿脉；自动地基沿用原版当前样式和颜色。
- 批量铺设可在建造模式和行星视图切换期间使用，轨道采集器可在气巨附近的飞行视图补铺。主窗和配置窗不随视图切换自动关闭。
- 默认 `Ctrl+Q` 打开面板，`Alt+Q` 单点铺设，`Alt+R` 旋转未接线的油站（含预建）。设置窗支持重绑和恢复默认；对同一矿簇重复触发不会重启正在进行的搜索。

### English

- The batch window now uses a fixed height. Fold or sort deposits by mineral and see totals, deposit numbers, miner counts, and theoretical output. Start local blue-marker navigation from a deposit row.
- **Dense-place miners** fills the nearest solid deposit with small miners without needing a held item. Single-site dense placement can restore eligible buried veins. Automatic foundation follows the current vanilla style and color.
- Start batches in build mode or while switching to globe view. Fill orbital collector gaps from the flight view near a gas giant. Changing views keeps the main and settings windows open.
- Defaults are `Ctrl+Q` for the panel, `Alt+Q` for single-site placement, and `Alt+R` for disconnected Oil Extractors, including prebuilds. Rebind or restore shortcuts in settings. Repeating placement on the same deposit no longer restarts a running search.

## 0.1.0

首个发布版 / Initial release.

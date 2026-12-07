# AutoMiner

![AutoMiner 实机截图：行星批量采矿面板与设置 / In-game screenshot: planet-wide mining panel and settings](https://raw.githubusercontent.com/TTenYX/TTenYX-DSPMods/b03ac2c864aad439b908f842ecd15fe052ab816f/AutoMiner/assets/autominer-ui.png)

## 中文

手持采矿机、大型采矿机或原油萃取站，将光标移到矿脉或油井上，按 `Alt+Q` 自动铺设。无需手持设备：将光标移到未接线的原油萃取站上（已建、绿模或白模均可），按 `Alt+R` 原地旋转 90°。旋转不会改变预建的供料状态。

### 单点铺设

- 小矿机一次按键为目标矿簇规划并逐台校验可用位置。搜索中对同一矿簇重复按键，不会取消或重新计算；按 `Esc` 可取消。每台默认至少覆盖本群 4 个矿点；新旧矿机可以共享矿点。大矿机一次放置一台。
- 默认可在机甲建造范围外放置已供料的绿模。放置消耗设备，检查原版碰撞和地形；待建设无人机可到达时才完工。启用自动地基时，可为缺少地面支撑的候选位置铺地基，不主动掩埋矿脉。
- 默认保留已有矿机、待建矿机及接线。可选拆除目标群的已建大小矿机并重铺；拆除仍受原版范围及单点连带规则限制，可能回收邻接带段，不会连锁拆整线或自动接回传送带。
- 已有萃取站或待建绿模的油井不会重复铺设。旋转不改变位置和油井，不额外消耗设备；已接传送带、分拣器或有待建接线时不能旋转。

### 行星批量铺设

在本地星球按 `Ctrl+Q` 打开批量采矿面板。星球名称下方的一行显示大矿机、萃取站、轨道采集器和一个操作按钮。先点设备图标，再点「批量铺设」（采集器显示「铺满赤道」）。建造模式和切入行星视图的过程中都可操作；全屏界面会阻止批量铺设。不必手持设备。面板显示全部矿种；本星球没有的矿种置灰且不可选。「ALL」只切换本星球可用的矿种。大型采矿机铺设已选固体矿脉，原油萃取站铺设已选油井。齿轮打开设置。进入建造等界面不会关闭窗口。按 `Esc` 优先关设置；未置顶的主窗可用 `Esc` 或开启快捷键关闭。右上角的叉随时可关闭主窗。

矿物筛选下方按矿种列出本地星球的全部匹配矿簇。每种矿物始终保留独立汇总行，显示矿种和矿簇总数。点击汇总行任意位置或矿物图标前的三角可收展：`▼` 已展开，`▶` 已收起。展开时，独立矿簇明细缩进显示在汇总行下方；表头可全部折叠或展开。点击数量列旁的按钮可按矿脉数量、已覆盖矿脉数或等效开采矿脉数排序，再点同列反转顺序；矿种之间的顺序不变。「已覆盖矿脉数」按矿点去重，「等效开采矿脉数」重复计算多台已建设备绑定的同一矿点，预建不计。汇总和明细都显示矿机图标及每分钟理论产量；单台只显示图标，多个才显示数量角标。同种矿物的汇总中，跨簇矿机只计一次。理论产量按设备当前倍率和采矿科技计算，不因缺电或堵料降低。行末沿用 PF 同款原版定位按钮，启动原版蓝标和机甲移动，再点同一行取消。「矿簇列表固定行数」默认 20，可在 4–32 之间调整，保留已有设置。筛选或收展只改变列表内容，窗口高度不变；内容不足时留空，超出则滚动，小屏幕会限制可见行数。矿种汇总显示三列数量合计。覆盖齐全时矿脉数和已覆盖数为绿色，等效数大于已覆盖数时为橙色。明细图标左侧的 `#01` 等序号按该矿种默认顺序编号，不随排序变化。

「密铺当前采矿机」无需手持设备，选择机甲最近的固体矿簇，以 AM 的密铺算法补铺小矿机，不拆已有设备。运行中只能用鼠标点击「取消密铺」来取消。按 `Esc` 或关闭面板不会取消；暂停或打开全屏界面时先等待，恢复可建造后继续同一任务。

每处仍检查地形与碰撞。矿簇无法完整覆盖时，面板会报告漏点。库存充足时排已供料的绿模，不足时排白模。默认只补铺。

批量拆旧须单独开启并在面板中确认。只重铺满足条件的已建设备，不拆接线或在途物流设备、不取消待建绿模、不连带拆传送带。旧大矿机的物流设置不会迁移。可以取消尚未处理的目标，已完成的操作不会撤销。

### 气态巨星采集器

飞到气态巨星附近，等星球加载后按 `Ctrl+Q` 打开批量面板，选择「轨道采集器 · 铺满赤道」。飞行视图可直接操作，不必切到行星视图。采集器沿赤道环等距排布（y≈0），站间距遵循原版规则。可保留的已有采集器不重铺，库存不足时排白模。气巨无可用气体或能量不足时不铺设。

气巨面板按资源显示星球基础丰富度、已建采集器数量、满仓台数、库存与容量，以及每分钟理论产量。理论产量计入采集耗能和采矿科技，不因满仓降低；待建采集器不计入产量。点击资源图标可筛选列表，`ALL` 切换全选或清空。筛选不改变采集器产出，也不限制「铺满赤道」。

### 配置

- `Keys.OpenPanel = Q + LeftControl`：打开或关闭批量采矿面板，左右 Ctrl 都有效。置顶时快捷键不关闭。`Keys.Place = Q + LeftAlt`：自动铺设。旧版默认的鼠标中键会迁移到 `Alt+Q`，自定义和禁用状态保留。`Keys.RotateExtractor = R + LeftAlt`：旋转萃取站，左右 Alt 都有效。齿轮设置的录入框显示当前键位；点它录入新组合，按 `Esc` 取消，或点「设为默认」。支持鼠标中键和侧键（可配合 Ctrl、Alt、Shift）；左右键保留给原版。点击设置项的方框或文字都能切换，悬停时文字高亮。改键会立即保存。
- `Placement.SmallMinerMinimumVeins = 4`：小矿机自动铺设的最低覆盖数，可用滑块调整为 1–15。`Placement.AllowOutsideBuildRange = true`：单点允许范围外绿模。`Placement.ReplaceExistingMiners = false`：单点默认不拆旧。
- `Placement.LayFoundationForBuried = true`：矿点被水或地基掩埋时，先自动铺地基再正常铺设；消耗真实地基物品和沙土，矿脉保持可开采。自动地基沿用原版地形改造工具当前的样式和颜色，不再读取旧的 `Placement.FoundationBrushType`。无贴花也会平整地面并扣料；关闭「自动铺地基」才会停用自动地基。
- `Placement.DenseSmallMiners = false`：「启用更密小矿机覆盖」为单点小矿机增加网格采样和局部重排，尝试提高总绑定点次。计算更久，不改变原版碰撞、最低覆盖和扣料检查。
- `Placement.RestoreBuriedVeins = true`：「允许恢复掩埋矿物」只检查单点所选固体矿簇，跳过受建筑、预建或黑雾基地保护的矿点。通过布局校验后才恢复地表显示；搜索取消或找不到方案不恢复。此路径不同时自动铺地基，也不主动掩埋矿脉。
- `PlanetBatch.ReplaceExisting = false`：全星批量默认不拆旧，独立于单点开关。
- 库存不足时不再拒绝铺设：背包里有设备就排绿色已供料绿模，不够就排白色未供料绿模（白模），由建设无人机后续补料。

## English

Hold a Mining Machine, Advanced Mining Machine, or Oil Extractor, aim at a deposit or seep, and press `Alt+Q` to place it. With or without an item in hand, aim at a disconnected Oil Extractor (built, green prebuild, or white prebuild) and press `Alt+R` to rotate it 90° in place. A prebuild keeps its funding state.

### Single-site placement

- One activation plans the target deposit and validates each ordinary miner against the current world before placement. Repeating the request for the same deposit does not restart the search. Press `Esc` to cancel. Each ordinary miner needs at least four nodes from the deposit by default. Existing and new miners may share nodes. Advanced miners are placed one at a time.
- Funded green prebuilds can be queued beyond mecha build range by default. Equipment, collision, and terrain checks still apply. Construction drones finish them when they can reach them. Automatic foundation can support otherwise ungrounded sites without intentionally burying veins.
- Built and pending miners and their connections are kept by default. Optional replacement can dismantle ordinary and advanced miners on the selected deposit. Normal dismantle range and single-object rules apply: attached belts may be dismantled, but entire lines are not removed or reconnected.
- Existing and pending extractors prevent duplicate placement. Rotation preserves the target well and position and does not require a spare machine. It is blocked by built or pending belt and sorter connections.

### Planet-wide placement

Press `Ctrl+Q` on the local planet to open the batch mining window. Choose an equipment icon below the planet name, then click **Place batch** (or **Fill equator** for collectors). Build mode and the transition to globe view do not block placement. Fullscreen interfaces do. You do not have to hold the equipment. The panel shows all minerals, but those absent from this planet are dimmed and cannot be selected. **ALL** toggles only available minerals. Choose **Advanced Mining Machines** for selected solid deposits or **Oil Extractors** for selected seeps. The gear opens settings. Switching to build mode or another view does not close either window. Esc closes settings first, then the main window if unpinned. The X closes the main window even when pinned.

The local deposit list groups matching deposits by mineral. Each mineral keeps a separate summary with its deposit count. Click anywhere on the summary row, including the triangle before its icon, to fold or expand the indented deposit rows, or use the header to toggle all groups. Each of the three numeric columns sorts within mineral groups; click the same column again to reverse it. **Effective mined veins** counts all miner–vein bindings from finished equipment, including overlaps; **Covered veins** counts each covered vein once. Both summaries and details show equipment icons and theoretical output per minute. A single machine shows no count badge. Mineral summaries count a machine that spans multiple deposits once. Theoretical output uses the machine's current speed setting and mining upgrades, without power or output-buffer penalties. The PF-style arrow starts vanilla blue-marker navigation and a move order; click it again to cancel. The fixed row capacity defaults to 20 (range: 4–32). Folding and filtering do not resize the window; unused space stays blank and excess rows scroll. Existing values are kept, and smaller screens may fit fewer rows. Summaries show all three mineral totals. Full coverage marks the total and covered counts in green; overlapping coverage marks the effective count in orange. Detail rows retain their original per-mineral numbers when sorted.

**Dense-place miners** picks the solid deposit nearest the mecha and fills it with small miners using AutoMiner's dense-placement planner. There is no need to hold an item, and existing equipment is not removed. While it is running, click **Cancel dense placement** to cancel. Escape or closing the panel does not cancel the job. Pausing or opening a fullscreen interface defers placement until the game is ready again.

Terrain and collision checks still apply. The window reports deposits it could not fully cover. Available equipment is queued as funded prebuilds; missing equipment becomes unfunded prebuilds. Fill-only mode is the default.

Planet-wide replacement is a separate setting and requires confirmation. It preserves connected equipment, active logistics and pending construction. It does not remove belts or transfer old advanced-miner logistics settings. Cancelling stops the remaining work; it does not undo changes already made.

### Gas giant collectors

Approach a gas giant and wait for it to load. Press `Ctrl+Q` and select **Orbital Collectors · Fill the equator** directly from the flight view; globe view is optional. The batch spaces collectors along the equator using the game's stellar-station spacing, keeps eligible existing collectors, and queues unfunded prebuilds when stock runs out. A gas giant without usable gas or sufficient energy cannot be used.

The panel shows each resource's planetary base rate, built collectors, full collectors, storage and capacity, and theoretical output per minute. The theoretical rate includes collection energy and mining upgrades but ignores full storage; pending collectors do not contribute. Click a resource icon to filter the list, or use **ALL** to select or clear all resources. This does not change what collectors produce or how **Fill equator** places them.

### Configuration

- `Keys.OpenPanel = Q + LeftControl` toggles the batch window and accepts either Ctrl key. It does not close a pinned window. `Keys.Place = Q + LeftAlt` places equipment. The old middle-mouse default migrates; custom and disabled bindings are preserved. `Keys.RotateExtractor = R + LeftAlt` rotates an extractor and accepts either Alt key. The input box in the gear window shows the current binding. Click it to record a shortcut. Press `Esc` to cancel or use **Reset** to restore the default. Middle mouse and side buttons can be bound with or without Ctrl, Alt, or Shift. Left and right click keep their vanilla behavior. Click the box or the label to toggle an option. Changes are saved immediately.
- `Placement.SmallMinerMinimumVeins = 4` sets the minimum for ordinary miners, adjustable from 1 to 15 with a slider. `Placement.AllowOutsideBuildRange = true` allows distant single-site prebuilds. `Placement.ReplaceExistingMiners = false` keeps existing solid miners during single-site placement.
- `Placement.LayFoundationForBuried = true` lays foundation over water-buried or foundation-covered deposits before placing. It consumes real foundation items and soil, and keeps veins minable. Automatic foundation follows the vanilla terrain tool’s current style and color. The old `Placement.FoundationBrushType` is no longer read. No-decal foundation still levels terrain and consumes foundation and soil. Turn off automatic foundation to prevent automatic terrain reform.
- `Placement.DenseSmallMiners = false` adds grid sampling and local repacking for single-deposit ordinary miners. It takes longer and still checks vanilla collision, minimum coverage, and inventory.
- `Placement.RestoreBuriedVeins = true` restores eligible buried veins in the selected solid deposit after the layout passes validation. Buildings, prebuilds, and Dark Fog bases protect their sites. Cancelling or finding no layout does not restore veins. This path does not lay automatic foundation at the same time or bury veins.
- `PlanetBatch.ReplaceExisting = false` preserves existing equipment during planet-wide placement, independently of the single-site setting.
- Insufficient inventory no longer blocks placement: funded green prebuilds are used while equipment is available, and the remainder becomes white unfunded prebuilds that construction drones fund later.

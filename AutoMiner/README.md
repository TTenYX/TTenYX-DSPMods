# AutoMiner

![AutoMiner 实机截图：行星批量采矿面板与设置 / In-game screenshot: planet-wide mining panel and settings](https://raw.githubusercontent.com/TTenYX/TTenYX-DSPMods/b03ac2c864aad439b908f842ecd15fe052ab816f/AutoMiner/assets/autominer-ui.png)

按 `Alt+Q` 单点铺设采矿设备，按 `Ctrl+Q` 打开行星批量面板。

## 中文

### 快速开始

| 想做什么 | 怎么做 |
|---|---|
| 铺一台/一组矿机 | 手持采矿机或大矿机，把光标对准矿脉，按 `Alt+Q` |
| 旋转原油萃取站 | 无需手持，对准未接线的萃取站，按 `Alt+R` |
| 全星批量铺设 | 按 `Ctrl+Q`，选设备，点「批量铺设」（采集器为「铺满赤道」） |
| 让机甲自己把未建成的矿机建完 | 主面板设备行最右侧「自动前往待建造矿机」开关 |

### Nebula 联机

- 单机无需安装 Nebula。联机时，手持小矿机或大矿机，按 `Alt+Q` 补铺机甲范围内的一簇矿。按 `Ctrl+Q` 可按矿种批量补铺当前星球的大矿机。
- 矿机仅从本人手中和背包扣取。范围外的批量预建已供料，仍需建设机到达。每簇等待服务器回播，库存用完即停。停止批量不会撤回已经发出的请求。
- 等待时请勿转移矿机。若超过 15 秒未能核对回播，或实际扣料与请求不符，自动铺矿会暂停。先检查现场和背包，再重新连接。不会自动重发或补偿物品。
- 联机停用拆旧、双机复用、自动地基、恢复掩埋、自动补料、调速、面板密铺、油井和轨道采集器操作。保留单机设置。以下完整功能说明适用于单机。

### 单点铺设

#### 小矿机

- 一次按键为所选矿簇规划并逐台铺设；重复按键不会重启搜索，`Esc` 取消。
- 每台最低覆盖数可调，范围 1–15，默认 4。
- 库存充足排绿模，不足排白模，由建设无人机补料。

#### 大矿机与双机复用

- 开启「启用大矿机矿点复用」后，单点与批量按每簇两台大矿机铺设，光标只用来选矿簇。
- 搜索可能较久，可随时 `Esc` 取消；找不到方案时不铺单台。

#### 拆旧与保护

- 默认保留已有矿机、待建矿机及接线；勾选复用本身不会拆除设备。
- 开启「允许单点铺设拆除已有矿机」后可重铺所选矿簇；接线、有在途物流、跨簇和待建的单台只原位补铺。
- 旧大矿机的物流设置不会迁移到新设备。

#### 范围、地基与掩埋

- 默认可在机甲建造范围外排已供料的绿模（「允许全球范围单点铺设」）。
- 「自动铺地基」：矿点被水或地基掩埋时先铺地基再铺设，消耗地基物品与沙土。
- 「允许恢复掩埋矿物」：只恢复单点所选矿簇中可安全恢复的矿点。

#### 原油萃取站

- 已有萃取站或待建绿模的油井不会重复铺设。
- 旋转不消耗设备；已接传送带、分拣器或有待建接线时不能旋转。

### 自动前往待建造矿机

主面板设备行最右侧开关（默认关）把补料和赶路合成一个循环：

1. 给当前星球未供料的采矿虚影补料，补到的变成已供料。
2. 走向最近的已供料虚影，由建设机完工；没有已供料虚影时回头再查未供料虚影。
3. 取料顺序：机甲背包 → 储物箱 → 制造台产物 → 传送带 → 行星物流塔。
4. 连续 3 秒无法补料时弹窗列出缺少的矿机与数量，确认后自动关闭该开关。

- 任何铺设计划运行期间暂停。
- 未供料虚影不计入「已有几台矿机」。
- 从传送带取料可能让下游短暂缺料。

### 行星批量铺设

#### 打开与选择设备

- 本地星球按 `Ctrl+Q` 打开；不必手持设备，全屏界面会阻止铺设。
- 设备行依次为大矿机、萃取站、轨道采集器与操作按钮；先点设备，再点「批量铺设」。
- 点萃取站自动勾选原油，点原油切回萃取站；点大矿机时自动全选固体矿，点固体矿切回大矿机。
- 「ALL」只切换本星球可用矿种；齿轮打开设置；`Esc` 先关设置，未置顶时再按关闭主窗。

#### 矿簇列表

- 按矿种分组，每种矿物有独立汇总行与矿簇数；点汇总行或三角收展，表头可全部折叠/展开。
- 三列数量可排序（矿脉数量、已覆盖矿脉数、等效开采矿脉数），再点同列反向。
- 「复用矿脉数」= 等效开采矿脉数 − 已覆盖矿脉数，大于 0 表示该簇有两台机器共享矿点。
- 汇总与明细显示矿机图标和每分钟理论产量；单台只显示图标，多台才带数量角标。
- 行末定位按钮启动原版蓝标与机甲移动，再点同一行取消。
- 「列表行数」默认 20，可调 4–32。
- 覆盖齐全时相关数字为绿色，等效数大于已覆盖数时为橙色。

#### 密铺当前采矿机

- 无需手持，选取机甲最近的固体矿簇补铺小矿机，不拆已有设备。
- 运行中只能点「取消密铺」取消；暂停或全屏时等恢复后继续。
- 无法完整覆盖时面板会报告漏点。

#### 批量拆旧与确认

- 双机批量有独立确认；关闭复用时，普通批量拆旧须开启「允许批量铺设拆除已有矿机」并确认。
- 只重铺符合条件的已建设备，不拆接线或在途物流设备，不取消待建绿模，不连带拆传送带。
- 可以取消尚未处理的目标，已完成的操作不会撤销。

### 气态巨星采集器

- 飞到气态巨星附近，等星球加载后按 `Ctrl+Q`，选「轨道采集器 · 铺满赤道」；飞行视图可直接操作。
- 采集器沿赤道等距排布；已有采集器不重铺，库存不足时排白模。
- 气巨无可用气体或能量不足时不铺设。
- 面板按资源显示已建采集器、满仓台数、库存与容量、每分钟理论产量；点资源图标筛选，「ALL」全选或清空。

### 设置项说明

#### 快捷键

- 「打开面板」（`Q + LeftControl`）：开关批量面板，左右 Ctrl 都有效；置顶时快捷键不关闭。
- 「自动铺设」（`Q + LeftAlt`）：单点铺设。
- 「旋转萃取站」（`R + LeftAlt`）：旋转萃取站，左右 Alt 都有效。
- 齿轮里的录入框显示当前键位，点它录入新组合，`Esc` 取消，或点「设为默认」；支持鼠标中键和侧键。

#### 铺设

- 「小矿机最低覆盖数」：1–15。
- 「允许全球范围单点铺设」：允许范围外绿模。
- 「允许单点铺设拆除已有矿机」：单点默认不拆旧。
- 「允许批量铺设拆除已有矿机」：批量默认不拆旧，独立于单点开关。
- 铺设会先认星球存货：储物箱与行星物流塔里的建筑物品会计入并搬进机甲背包。

#### 地基与掩埋

- 「自动铺地基」：埋藏矿点先铺地基再铺设，消耗地基物品与沙土。
- 「允许恢复掩埋矿物」：只恢复单点所选矿簇中可安全恢复的矿点。

#### 复用与速度

- 「启用大矿机矿点复用」：每簇两台大矿机，关闭后恢复普通铺设；有限资源下会加快共享矿点消耗。
- 「大矿机自动调整至300%」：星球范围内的大矿机按 300% 运行（含手动摆放与以前版本摆放的），耗电变为 9 倍；关闭后恢复原版速度。
- 「启用更密小矿机覆盖」：为单点小矿机多采样并局部重排，耗时更长。

#### 显示与日志

- 「理论产量显示格式切换」：默认 K/M/G 缩写，勾选后显示完整数字。
- 「列表行数」：4–32。
- 「诊断日志」：默认开启，关闭请在 cfg 的 `Diagnostics.Log` 里改。

#### 已知副作用

- 「自动前往待建造矿机」首次开启时会顺带打开游戏的「全银河绿模预警」玩家偏好（用于显示未供料虚影，随存档保存）；关闭本模组不会自动还原该偏好。
- 装了 CheatEnabler 且开启「建筑师模式」时，铺设不扣设备材料、也不认星球存货（跟随 CE 的免费建造语义）；关掉 CE 后已铺设备保留。
- 0.4.1 起科技树/统计面板/机甲面板不再阻止**批量施工**，但 `Ctrl+Q` 打开面板与单点铺设仍受原版全屏界面限制：先开面板再研究可以，研究时打不开面板。

## English

### Quick start

| Goal | Action |
|---|---|
| Place a miner or a pair | Hold a miner, aim at a deposit, press `Alt+Q` |
| Rotate an oil extractor | Aim at an unconnected extractor, press `Alt+R` |
| Place across the planet | Press `Ctrl+Q`, pick equipment, click **Place batch** (**Fill equator** for collectors) |
| Let the mecha finish unfinished miners | Toggle **Go to unfinished miners** on the equipment row |

### Nebula multiplayer

- Single player requires no Nebula installation. Hold either miner and press `Alt+Q` to fill gaps at one deposit within mecha reach. Use `Ctrl+Q` to place advanced miners by resource type on the current planet.
- Placement draws only from your hand and inventory. Distant batch prebuilds are funded but still need construction drones. Each deposit waits for server replay. Running out of miners stops the batch. Cancelling does not recall a request already sent.
- Keep your stock unchanged while waiting. If replay cannot be verified within 15 seconds or the inventory change differs from the request, placement pauses. Check the site and inventory before reconnecting. AutoMiner never resends the request or issues a refund.
- Multiplayer disables removal, pair reuse, automatic foundations, vein restoration, auto-supply, speed changes, the dense placement button, oil operations and orbital collectors. Your saved preferences are preserved. The full feature descriptions below apply to single player.

### Single-site placement

#### Small miners

- One activation plans and places on the selected deposit; pressing again does not restart the search, and `Esc` cancels.
- Minimum coverage per miner is adjustable from 1 to 15, default 4.
- Funded ghosts are used while stock lasts, then white ghosts wait for drones.

#### Advanced miners and reuse

- With **Enable advanced-miner vein reuse**, single-site and planet-wide placement target two advanced miners per deposit; the cursor only picks the deposit.
- Long searches can be cancelled with `Esc`; no pair means no placement.

#### Replacement and protection

- Built and pending miners and their connections are kept by default; enabling reuse alone removes nothing.
- **Allow single placement to remove existing miners** allows rebuilding the selected deposit; connected, busy, cross-deposit and pending machines are only supplemented in place.
- Logistics settings of old advanced miners are not migrated.

#### Range, foundation and buried veins

- Funded ghosts can be queued beyond mecha build range by default.
- **Automatic foundation** levels water-buried or foundation-covered sites first, consuming foundation and soil.
- **Restore buried veins** restores only eligible veins in the selected deposit.

#### Oil extractors

- Existing and pending extractors prevent duplicate placement.
- Rotation keeps the well and needs no spare machine; built or pending belt and sorter connections block it.

### Go to unfinished miners

The rightmost toggle on the equipment row (off by default) merges funding and walking:

1. Fund this planet's unfunded mining ghosts, turning them into funded ones.
2. Walk to the nearest funded ghost so construction drones finish it, then check unfunded ghosts again when none is left.
3. Sources in order: mecha → storage boxes → assembler products → belts → planet logistics stations.
4. If nothing can be funded for three seconds, a dialog lists the missing machines and switches the option off after confirmation.

- It pauses while any placement plan runs.
- White ghosts never count as placed miners.
- Taking from belts can starve downstream lines for a moment.

### Planet-wide placement

#### Opening and equipment

- Press `Ctrl+Q` on the local planet; no item is needed and fullscreen interfaces block placement.
- Pick an equipment icon below the planet name, then click **Place batch**.
- Picking an Oil Extractor selects crude oil and vice versa; picking an Advanced Mining Machine selects all solid ores and vice versa.
- **ALL** toggles available minerals only; the gear opens settings; `Esc` closes settings first, then the unpinned main window.

#### Deposit list

- Deposits are grouped by mineral, each with its own summary row and deposit count; click a summary row or triangle to fold, the header toggles all.
- Three numeric columns sort within mineral groups and reverse on a second click.
- **Reused veins** = effective mined veins − covered veins; positive means two machines share nodes in that deposit.
- Summaries and details show equipment icons and theoretical output per minute; a single machine has no count badge.
- The arrow starts vanilla blue-marker navigation and a move order; click it again to cancel.
- **List rows** defaults to 20 (4–32).
- Counts turn green with full coverage; the effective count turns orange when it exceeds the covered count.

#### Dense-place miners

- Fills the solid deposit nearest the mecha with small miners without removing existing equipment; no item is needed.
- While running, only **Cancel dense placement** cancels it; pausing or fullscreen defers the job.
- The panel reports uncovered nodes.

#### Batch replacement

- Reuse batches have their own confirmation; with reuse off, batch replacement needs **Allow batch placement to remove existing miners** plus confirmation.
- Only eligible built equipment is replaced: connections and busy logistics are kept, pending funded ghosts are not cancelled, and belts are not removed as a chain.
- Unprocessed targets can be cancelled; finished operations are not undone.

### Gas giant collectors

- Fly near a gas giant, wait for it to load, press `Ctrl+Q`, and choose **Orbital Collector · Fill equator**; the flight view works directly.
- Collectors are spaced evenly along the equator; existing collectors are kept and white ghosts are queued when stock runs out.
- Nothing is placed without usable gas or energy.
- The panel shows built and full collectors, storage and capacity, and theoretical output per minute; click a resource icon to filter and **ALL** to toggle everything.

### Settings

#### Shortcuts

- **Open panel** (`Q + LeftControl`) toggles the batch window; a pinned window stays open.
- **Automatic placement** (`Q + LeftAlt`) places equipment.
- **Rotate extractor** (`R + LeftAlt`) rotates extractors.
- The gear input shows the current binding; click to record a combination, `Esc` to cancel, or **Reset**. Middle mouse and side buttons are supported.

#### Placement

- **Minimum coverage per small miner**: 1–15.
- **Allow planet-wide single placement**: distant funded ghosts.
- **Allow single placement to remove existing miners**: off by default.
- **Allow batch placement to remove existing miners**: off by default, independent of the single-site switch.
- Placement counts planet stock first: items in storage boxes and planet logistics stations are moved into the mecha.

#### Foundation and buried veins

- **Automatic foundation**: lays foundation over buried sites first, consuming foundation and soil.
- **Restore buried veins**: restores only eligible veins in the selected deposit.

#### Reuse and speed

- **Enable advanced-miner vein reuse**: two advanced miners per deposit; turning it off restores ordinary placement, and finite resources deplete the shared veins faster.
- **Boost advanced miners to 300%**: planet-wide, including hand-built and previously placed miners, nine times the energy; turning it off restores vanilla speed.
- **Denser small-miner coverage**: more sampling and local repacking, slower.

#### Display and logging

- **Switch the theoretical rate format**: K/M/G by default, full numbers when enabled.
- **List rows**: 4–32.
- **Diagnostic logging**: on by default; disable it in the cfg at `Diagnostics.Log`.

#### Known side effects

- Enabling "go to unfinished miners" also turns on the game's galaxy-wide green prebuild warning preference (used to show unfunded ghosts; it is saved with the game). Disabling this mod does not revert that preference.
- With CheatEnabler's Architect Mode on, placement does not consume items or planet stock (CE's free-build semantics); the placed buildings stay after CE is turned off.
- Since 0.4.1 the tech tree/dashboard/mecha lab no longer block **batch execution**, but `Ctrl+Q` and single-site placement still respect the vanilla fullscreen guard: open the panel first, then research.

## 适用版本 / Compatibility

- 戴森球计划 0.10.35.29659（Steam build 27202173）。
- 需要 BepInEx 5（x64）。

# AutoMiner

![AutoMiner 实机截图：矿簇列表、采矿范围与覆盖详情 / In-game screenshot: deposit list, mining ranges and coverage](https://raw.githubusercontent.com/TTenYX/TTenYX-DSPMods/65deb8d067b4c4366b6bb556f9b332aa9a465d8c/AutoMiner/assets/autominer-ui.png)

按 `Alt+Q` 单点铺设采矿设备，按 `Ctrl+Q` 打开行星批量面板。

## 中文

### 快速开始

| 想做什么 | 怎么做 |
|---|---|
| 铺一台/一组矿机 | 手持采矿机或大矿机，把光标对准矿脉，按 `Alt+Q` |
| 旋转原油萃取站 | 无需手持，对准未接线的萃取站，按 `Alt+R` |
| 全星批量铺设 | 按 `Ctrl+Q`，选设备，点「批量铺设」（采集器为「铺满赤道」） |
| 让机甲自己把未建成的矿机建完 | 左表上方、对齐表格右缘的「自动前往待建造矿机」开关 |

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

左表右上方的开关默认关闭，展开矿簇详情时位置不变。开启后，补料和前往施工按以下规则循环：

1. 给当前星球符合条件的采矿设备及地面电力节点白模补料，补到的变成绿模。
2. 前往最近的符合条件的绿模，由建设无人机完工；没有绿模时再查白模。
3. 取料顺序：机甲背包 → 储物箱 → 制造台产物 → 传送带 → 行星物流塔。
4. 连续 3 秒无法补料时弹窗列出缺少的矿机与数量，确认后自动关闭该开关。

- 铺设或补电计划运行时让路。手持物品、使用建造工具或执行玩家指令时不会强行接管移动。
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
- 矿脉数量、已覆盖矿脉数、未覆盖、等效开采矿脉数可在同矿种内排序，再点同列反向。「未覆盖」首次点击时漏点多的矿簇排在前面，不改变矿簇编号或铺设顺序。
- 列表上方按已选矿种汇总已建矿机的覆盖情况。未覆盖数 = 矿脉数量 − 已覆盖矿脉数，待建矿机不计入已覆盖。折叠不改变统计。
- 「复用矿脉数」= 等效开采矿脉数 − 已覆盖矿脉数，这是超出首次覆盖的重复绑定次数，不是共享矿点的去重数量。
- 汇总与明细显示矿机图标和每分钟理论产量；单台只显示图标，多台才带数量角标。
- 行末定位按钮启动原版蓝标与机甲移动，再点同一行取消。
- 「列表行数」默认 20，可调 4–32。
- 覆盖齐全时相关数字为绿色，等效数大于已覆盖数时为橙色。

#### 矿簇形状与覆盖详情

- 主窗首次打开只显示紧凑矿簇表，保留全部列和原有操作。点击行星名称同排的「展开详情」查看右栏；「收起详情」让窗体一起缩窄。会记住最后一次手动选择，窄屏与气态巨星的临时回退不改变它。
- 单击矿簇明细切换右栏；默认选中首个可见矿簇，汇总行仍只折叠分组。图按米制向北投影，矿机图标在真实位置，小矿机显示扇形，大矿机显示偏移采矿窗口，均随原生朝向旋转；已建实线、待建虚线。原油萃取站只显示图标。
- **轮廓是采矿判定范围，矿点标记是实际绑定。** 绿实点为已建覆盖，蓝空心点为仅待建覆盖，橙菱形为无矿机覆盖。左表未覆盖 = 仅待建覆盖 + 无矿机覆盖；待建不计入已建理论产量。悬停矿点或矿机可看绑定、供料等明细。

#### 密铺当前采矿机

- 无需手持，选取机甲最近的固体矿簇补铺小矿机，不拆已有设备。
- 运行中只能点「取消密铺」取消；暂停或全屏时等恢复后继续。
- 无法完整覆盖时面板会报告漏点。

#### 批量拆旧与确认

- 双机批量有独立确认；关闭复用时，普通批量拆旧须开启「允许批量铺设拆除已有矿机」并确认。
- 只重铺符合条件的已建设备，不拆接线或在途物流设备，不取消待建绿模，不连带拆传送带。
- 底部进度按已处理的目标统计。「停止批量」保留已排建筑，不再为本批次自动补电；正常结束时按设置补电。独立的自动前往和补料开关不变。

### 气态巨星采集器

- 飞到气态巨星附近，等星球加载后按 `Ctrl+Q`，选「轨道采集器 · 铺满赤道」；飞行视图可直接操作。
- 采集器沿赤道等距排布；已有采集器不重铺，库存不足时排白模。
- 气巨无可用气体或能量不足时不铺设。
- 面板按资源显示已建采集器、满仓台数、库存与容量、每分钟理论产量；点资源图标筛选，「ALL」全选或清空。

### 矿簇自动电网覆盖

- 默认开启：单点、批量或密铺正常完成后，尝试为本轮矿簇的地面采矿设备（大矿机、小矿机、原油萃取站）补电，并接入最近可达的现有电网。轨道采集器不参与。
- 供电模式：A 电力感应塔（默认，覆盖 10.5 m／连接 22.5 m）或 B 卫星配电站（26.5 m／53.5 m）。覆盖与桥接都用同一种节点。
- 补电方案以矿机落在供电节点的半径内、这些节点连到同一张网为目标。只看配电，不检查发电容量；本模组不建发电机。
- 自动补电尽量复用已有节点，把本轮矿簇接入可达的最近现有电网，不主动合并无关电网。全星并网只由「补齐电网」按钮触发。
- 「补齐电网」尝试给全星矿机补电并合并独立电网。先预估待补矿簇、待并电网、新增节点和耗材；需要建新节点时须确认才施工，也可中途停止。
- 规划覆盖与桥接时，已排的电力感应塔和卫星配电站（绿模、白模）都计入预估，避免重复排塔。预估不是实际供电结果：白模要先补料，节点建成后才能接通。
- 面板显示预估和施工进度。点击「停止补电」保留已排节点，不再继续施工。新节点必须通过原版可建校验。
- 缺料沿用矿机规则：够料排绿模并扣料，不足排白模；「自动前往待建造矿机」也会给白模电力节点补料并前往建造。节点落位沿用「自动铺地基」开关。
- 找不到合法全覆盖方案时，保留已铺矿机并显示预计缺口。若有节点在施工时被拒绝，面板会提示重新预估。
- 不改、不拆已有电力节点和接线，也不直接改写电网连接；新节点建成后按原版规则联网。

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
- 「自动给矿簇补电」：默认开启。单点、批量或密铺正常完成后，尝试为本轮矿簇补电并接入附近电网。
- 「供电模式」：默认 A 电力感应塔；可改 B 卫星配电站。覆盖与桥接都用同一种节点。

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

- 「自动前往待建造矿机」首次开启时会顺带打开游戏的「全银河绿模预警」玩家偏好（额外提示已供料绿模，随存档保存）；关闭本模组不会自动还原该偏好。
- 装了 CheatEnabler 且开启「建筑师模式」时，铺设不扣设备材料、也不认星球存货（跟随 CE 的免费建造语义）；关掉 CE 后已铺设备保留。
- 0.4.1 起科技树/统计面板/机甲面板不再阻止**批量施工**，但 `Ctrl+Q` 打开面板与单点铺设仍受原版全屏界面限制：先开面板再研究可以，研究时打不开面板。

## English

### Quick start

| Goal | Action |
|---|---|
| Place a miner or a pair | Hold a miner, aim at a deposit, press `Alt+Q` |
| Rotate an oil extractor | Aim at an unconnected extractor, press `Alt+R` |
| Place across the planet | Press `Ctrl+Q`, pick equipment, click **Place batch** (**Fill equator** for collectors) |
| Let the mecha finish unfinished miners | Toggle **Go to unfinished miners** above the list, aligned to its right edge |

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

The toggle above the list is off by default and stays in place when details open. When enabled, it supplies ghosts and sends the mecha to build them:

1. Fund eligible mining and ground power-node ghosts on this planet, turning them green.
2. Go to the nearest eligible funded ghost so construction drones can finish it. If none are left, check unfunded ghosts again.
3. Sources in order: mecha → storage boxes → assembler products → belts → planet logistics stations.
4. If nothing can be funded for three seconds, a dialog lists the missing machines and switches the option off after confirmation.

- It yields during placement and grid work. It does not take over movement while you hold an item, use construction tools, or give your own orders.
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
- Sort nodes, covered veins, uncovered veins or effective mined veins within each mineral group. Click again to reverse. Uncovered sorts largest gaps first without changing deposit numbers or placement order.
- The summary above the list counts coverage by built miners for the selected minerals. Uncovered = total minus covered. Pending miners do not count, and collapsing groups does not affect the totals.
- **Reused veins** = effective mined veins − covered veins; this counts repeat bindings, not the number of distinct shared veins.
- Summaries and details show equipment icons and theoretical output per minute; a single machine has no count badge.
- The arrow starts vanilla blue-marker navigation and a move order; click it again to cancel.
- **List rows** defaults to 20 (4–32).
- Counts turn green with full coverage; the effective count turns orange when it exceeds the covered count.

#### Deposit shape and coverage

- The window first opens as a compact deposit table with all columns and controls intact. Use **Show details** or **Hide details** beside the planet name to resize it. Your last choice is remembered; a narrow screen or gas giant hides the pane without changing that choice.
- Click a deposit row to select it. The north-up map places miner icons at their actual positions: small miners have a fan-shaped range, advanced miners an offset window, both rotated with the placed machine. Solid outlines are built; dashed outlines are pending. Oil extractors have icons but no area outline.
- **Outlines are geometric mining ranges. Node symbols show existing bindings.** Solid green means built coverage, hollow blue means pending only, and an orange diamond means no miner. Missing in the table equals pending only plus no miner; pending miners do not contribute to built output. Hover a node or machine for details.

#### Dense-place miners

- Fills the solid deposit nearest the mecha with small miners without removing existing equipment; no item is needed.
- While running, only **Cancel dense placement** cancels it; pausing or fullscreen defers the job.
- The panel reports uncovered nodes.

#### Batch replacement

- Reuse batches have their own confirmation; with reuse off, batch replacement needs **Allow batch placement to remove existing miners** plus confirmation.
- Only eligible built equipment is replaced: connections and busy logistics are kept, pending funded ghosts are not cancelled, and belts are not removed as a chain.
- Progress counts processed targets. **Stop batch** keeps queued buildings and skips automatic grid work for this batch. Normal completion follows the grid setting. This does not change the independent supply and travel toggle.

### Gas giant collectors

- Fly near a gas giant, wait for it to load, press `Ctrl+Q`, and choose **Orbital Collector · Fill equator**; the flight view works directly.
- Collectors are spaced evenly along the equator; existing collectors are kept and white ghosts are queued when stock runs out.
- Nothing is placed without usable gas or energy.
- The panel shows built and full collectors, storage and capacity, and theoretical output per minute; click a resource icon to filter and **ALL** to toggle everything.

### Automatic grid coverage for deposits

- On by default: after normal completion of single-site, batch or dense placement, the mod tries to cover ground-level mining buildings in the affected deposits and connect them to the nearest reachable grid. Orbital collectors are not included.
- Supply mode: **Tesla Tower** (A, default: 10.5 m coverage / 22.5 m connection) or **Satellite Substation** (B: 26.5 m / 53.5 m). Coverage and bridging use the same node type.
- The plan aims to put each miner within a power node's coverage radius and connect those nodes to one network. It does not check generation capacity or build generators.
- Automatic coverage reuses available nodes to connect the touched deposits to the nearest reachable grid. It does not actively merge unrelated grids. Only **Complete grid** requests a planet-wide merge.
- **Complete grid** tries to cover miners across the planet and merge separate grids. It estimates the deposits, grids, new nodes and materials first. If new nodes are needed, confirm before building. You can stop the job once it starts.
- Coverage and bridging estimates include pending Tesla Towers and Satellite Substations, funded or not, to avoid queuing duplicates. Estimates are not live power: white ghosts need materials, and connections take effect only after construction.
- The panel shows planning and construction progress. **Stop grid** keeps nodes already queued and stops further work. Every new node must pass the vanilla placement check.
- Missing materials follow the miner rule: funded green ghosts when stock lasts, white ghosts otherwise; **Go to unfinished miners** also funds and walks to white power-node ghosts. Power nodes follow the **Automatic foundation** switch.
- When full coverage has no legal solution, existing miners stay in place and the panel reports the estimated shortfall. If construction rejects a node, the panel prompts you to estimate again.
- Existing power nodes and connections are never removed or changed, and new nodes connect through the normal game rules after construction.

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
- **Automatic deposit grid coverage**: on by default. After single-site, batch or dense placement finishes normally, it tries to cover the affected deposits and connect them to a nearby grid.
- **Supply mode**: A Tesla Tower by default; B Satellite Substation is the alternative. Coverage and bridging use the same node type.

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

- Enabling "go to unfinished miners" also turns on the game's galaxy-wide green prebuild warning preference (adds alerts for funded green ghosts; it is saved with the game). Disabling this mod does not revert that preference.
- With CheatEnabler's Architect Mode on, placement does not consume items or planet stock (CE's free-build semantics); the placed buildings stay after CE is turned off.
- Since 0.4.1 the tech tree/dashboard/mecha lab no longer block **batch execution**, but `Ctrl+Q` and single-site placement still respect the vanilla fullscreen guard: open the panel first, then research.

## 适用版本 / Compatibility

- 戴森球计划 0.10.35.29659（Steam build 27202173）。
- 需要 BepInEx 5（x64）。

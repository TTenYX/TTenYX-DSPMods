# AutoMiner

![AutoMiner 实机截图：矿簇列表、采矿范围与覆盖详情 / In-game screenshot: deposit list, mining ranges and coverage](https://raw.githubusercontent.com/TTenYX/TTenYX-DSPMods/65deb8d067b4c4366b6bb556f9b332aa9a465d8c/AutoMiner/assets/autominer-ui.png)

在光标处或全星批量铺设采矿设备、查看矿簇覆盖并补齐局部电网的模组；需要 BepInEx 5.4.17（x64）。

## 功能

### Nebula 联机

- 安装 Nebula 并进入联机会话时自动启用联机适配；单机与未安装 Nebula 时保持原有行为。
- 联机支持 `Alt+Q` 单簇小矿机/大矿机（含多目标队列）、整星批量大矿机、自动补电、补齐电网与自动铺地基。矿机、电塔与地基只从本人手持和背包扣料，不排白模；每簇矿机、每批电塔等待服务器回播核对，超过 15 秒或核对不符会暂停并提示重新连接，不会自动重发或退款。
- 「拆旧替换」「大矿机复用」「恢复掩埋矿物」「大矿机自动调整至300%」「自动前往待建造矿机」「密铺当前采矿机」「油井放置/旋转」「轨道采集器」「允许全球范围单点铺设」在联机中默认不生效；点击或启用时会先弹出联机兼容性确认，确认后仅本次联机按单机方式执行，保存的设置值回到单机后继续生效。界面中带 `*` 的入口即这些功能。
- 联机中一次只处理一簇矿机或一批电塔；等待回播时停止队列不会撤回已发出的请求，等待期间不能发起新铺设。切换存档/星球或断线会清空当前队列与批量任务。

### 单点铺设

- **小矿机铺设**：手持采矿机或大矿机，对准矿脉按 `Alt+Q`，按所选矿簇规划并逐台铺设；对同一矿簇重复按键不会重启搜索或重复排队。每台最低覆盖数可调（1–15，默认 4）；库存充足排绿模，不足排白模，由建设无人机补料。
- **大矿机双机复用**：开启「启用大矿机矿点复用」后，单点与批量按每个矿簇两台大矿机铺设，光标只用于选矿簇；仅在找到通过原版检查的双机方案时铺设，找不到不铺单台。已有或待建两台大矿机的矿簇跳过。有限资源下会加快共享矿点消耗。
- **拆旧与保护**：默认保留已有矿机、待建矿机与接线；勾选复用本身不会拆除设备。开启「允许单点铺设拆除已有矿机」后可重铺所选矿簇，符合条件的孤立设备会被替换（可能连带拆除近端传送带），接线、在途物流、跨簇与待建设备只原位补铺；旧大矿机物流设置不会迁移。
- **范围、地基与掩埋**：默认允许在机甲建造范围外排已供料绿模（「允许全球范围单点铺设」）。「自动铺地基」会在水域或被地基掩埋的矿点先铺地基再铺设，消耗地基物品与沙土；「允许恢复掩埋矿物」只恢复单点所选矿簇中可安全恢复的矿点。
- **原油萃取站**：已有萃取站或待建绿模的油井不会重复铺设。无需手持，对准未接线的萃取站按 `Alt+R` 原地旋转，不消耗设备；已接传送带、分拣器或有待建接线时不能旋转。
- **星球存货**：铺设前会先使用储物箱与行星物流塔中的建筑物品，并将其搬入机甲背包。

### 多任务队列与自动补料

- **Alt+Q 多任务队列**：小矿机与大矿机单点共用按先后顺序的队列；手持设备对准多个矿簇连续按 `Alt+Q` 即可排入，后台逐个规划并铺设，最多保留 16 个未完成目标；原油萃取站仍立即执行。同一矿簇正在搜索或已在队列中时不会重复排队。每个目标从开始搜索起最长约 10 秒，超时会提示并跳过，继续下一个目标。打开面板、移动镜头或切换手持物品不会打断；暂停、全屏菜单或窗口失焦时暂停，恢复后继续；切换星球、读档或退出会清空队列。主面板底部显示进度、「已处理 x/N」与跳过数；点「停止队列」会取消当前目标及其后续补电并清空剩余目标，已排建筑保留。队列运行期间，「批量铺设」「密铺当前采矿机」「补齐电网」暂不可用。
- **自动前往待建造矿机**：主面板开关默认关闭；开启后循环为当前星球符合条件的采矿设备与地面电力节点白模补料（依次取机甲背包、储物箱、制造台产物、传送带、行星物流塔），补到的变为绿模，再前往最近的绿模由建设无人机完工；没有绿模时再查白模。连续 3 秒无法补料时弹窗列出缺少的设备与数量，确认后自动关闭开关。铺设或补电计划运行时会让路；手持物品、使用建造工具或执行玩家指令时不会强行接管移动；未供料虚影不计入已铺矿机；从传送带取料可能让下游短暂缺料。

### 行星批量铺设

- **打开与设备选择**：本地星球按 `Ctrl+Q` 打开面板，不必手持设备；全屏界面会阻止铺设。设备行依次为大矿机、萃取站、轨道采集器与操作按钮；先点设备，再点「批量铺设」（采集器为「铺满赤道」）。点萃取站会自动勾选原油，点原油切回萃取站；点大矿机自动全选固体矿，点固体矿切回大矿机。「ALL」只切换本星球可用矿种；齿轮打开设置；`Esc` 先关设置，未置顶时再关主窗。
- **矿簇列表与汇总**：按矿种分组，每种矿物有独立汇总行与矿簇数；点汇总行或三角收展，表头可全部折叠/展开。矿脉数量、已覆盖矿脉数、未覆盖、等效开采矿脉数可在同矿种内排序，再点同列反向；「未覆盖」首次点击时漏点多的矿簇在前，不改变矿簇编号或铺设顺序。列表上方按已选矿种汇总已建矿机覆盖情况：未覆盖 = 矿脉数量 − 已覆盖矿脉数，待建不计入，折叠不改变统计。「复用矿脉数」= 等效开采矿脉数 − 已覆盖矿脉数，表示重复绑定次数。汇总与明细显示矿机图标和每分钟理论产量，单台仅图标、多台带数量角标；行末定位按钮启动原版蓝标与机甲移动，再点同一行取消。「列表行数」默认 20（4–32）。覆盖齐全时相关数字为绿色，等效数大于已覆盖时为橙色。
- **矿簇形状与覆盖详情**：主窗首次打开只显示紧凑矿簇表；点行星名称同排的「展开详情」查看右栏，「收起详情」让窗体一起缩窄，并记住最后一次手动选择（窄屏与气态巨星的临时回退不改变选择）。单击矿簇明细切换右栏；默认选中首个可见矿簇，汇总行仍只折叠分组。图按米制向北投影，矿机图标在真实位置：小矿机显示扇形范围，大矿机显示偏移采矿窗口，均随原生朝向旋转；已建轮廓为实线，待建为虚线；原油萃取站只显示图标。轮廓是采矿判定范围，矿点标记是实际绑定：绿实心圆为已建覆盖，蓝空心圆为仅待建覆盖，橙实心圆为无矿机覆盖；左表未覆盖 = 仅待建 + 无矿机，待建不计入已建理论产量。悬停矿点或矿机可查看绑定、供料等明细。
- **密铺当前采矿机**：无需手持，选取机甲最近的固体矿簇补铺小矿机，不拆已有设备；运行中只能点「取消密铺」取消，暂停或全屏时等恢复后继续；无法完整覆盖时会报告漏点。
- **批量拆旧与停止**：双机批量有独立确认；关闭复用时，普通批量拆旧须先开启「允许批量铺设拆除已有矿机」并确认。只重铺符合条件的已建设备，不拆接线或在途物流设备，不取消待建绿模，不连带拆传送带。底部进度按已处理目标统计；「停止批量」保留已排建筑，不再为本批次自动补电；正常结束时按设置补电；独立的自动前往与补料开关不变。

### 气态巨星采集器

- **铺满赤道**：飞到气态巨星附近，等星球加载后按 `Ctrl+Q`，选「轨道采集器 · 铺满赤道」；飞行视图可直接操作。采集器沿赤道按格点等距铺满 40 台；已在格点上的采集器保留，库存不足排白模；已有采集器不在格点上时会先确认是否拆除并重铺到赤道格点。气巨无可用气体或能量不足时不铺设；已有超过 40 台或星球太小放不下 40 台时提示且不改动。
- **资源面板**：按资源显示基础丰富度、已建采集器、满仓台数、库存与容量、每分钟理论产量；待建采集器单独计数。点资源图标筛选，「ALL」全选或清空；筛选只改变列表，不影响采集或铺满赤道。

### 矿簇自动电网覆盖

- **自动补电**：默认开启；单点、批量或密铺正常完成后，尝试为本轮矿簇的地面采矿设备（大矿机、小矿机、原油萃取站）补电并接入最近可达的现有电网，轨道采集器不参与。供电模式可选 A 电力感应塔（默认，覆盖 10.5 m / 连接 22.5 m）或 B 卫星配电站（26.5 m / 53.5 m），覆盖与桥接使用同一种节点。只看配电，不检查发电容量，也不建发电机；尽量复用已有节点，不主动合并无关电网。
- **补齐电网**：在本地固体星球地表使用「补齐电网」，尝试为全星矿机补电并合并星球上的独立电网。先预估待补矿簇、待并电网、新增节点与耗材；需要建新节点时须确认后施工，也可中途停止。规划覆盖与桥接时，已排的电力感应塔和卫星配电站（绿模、白模）都计入预估，避免重复排塔；预估不是实际供电结果，白模需补料，节点建成后按原版规则联网。面板显示预估与施工进度；点「停止补电」保留已排节点，不再继续施工；新节点必须通过原版可建校验。缺料沿用矿机规则：够料排绿模并扣料，不足排白模；自动前往也会给白模电力节点补料并前往建造；节点落位沿用「自动铺地基」。找不到合法全覆盖方案时保留已铺矿机并显示预计缺口；节点在施工时被拒绝会提示重新预估。不改、不拆已有电力节点与接线，也不直接改写电网连接。

### 热键

| 操作 | 默认按键 | 配置文件项 |
|---|---|---|
| 打开/关闭批量采矿面板 | `Q + LeftControl` | `Keys/OpenPanel` |
| 单点铺设（手持采矿设备） | `Q + LeftAlt` | `Keys/Place` |
| 旋转未接线萃取站 | `R + LeftAlt` | `Keys/RotateExtractor` |

- 左右 Ctrl/Alt 均可；可在面板齿轮中点击录入框重新录制，`Esc` 取消，或点「设为默认」；支持鼠标中键与侧键。置顶时 `Ctrl+Q` 不关闭面板。旧版默认键首次启动会自动迁移。

### 设置

- 共 18 项用户配置（3 个快捷键 + 15 个功能/显示设置），保存在 `BepInEx/config/TTenYX.dsp.AutoMiner.cfg`；绝大多数可在主面板齿轮中调整，诊断日志需在 cfg 中关闭。
- **铺设与复用**：`小矿机最低覆盖数`（1–15，默认 4）、`允许全球范围单点铺设`（默认开）、`允许单点铺设拆除已有矿机`（默认关）、`允许批量铺设拆除已有矿机`（默认关）、`自动铺地基`（默认开）、`允许恢复掩埋矿物`（默认开）、`启用大矿机矿点复用`（默认开）、`大矿机自动调整至300%`（默认开，星球范围内大矿机按 300% 运行，耗电变为 9 倍；关闭后本模组调整过的设备恢复原版 100%）、`启用更密小矿机覆盖`（默认关，搜索更久）。
- **补电与电网**：`自动给矿簇补电`（默认开）、`供电模式`（默认 A 电力感应塔，可改 B 卫星配电站）。
- **自动补料**：`自动前往待建造矿机`（默认关，与主面板开关同步）。
- **显示与诊断**：`理论产量显示格式切换`（默认关，K/M/G 缩写；开启显示完整数字，矿簇与采集器列表同时生效）、`列表行数`（默认 20，可调 4–32）、`诊断日志`（默认开，面板不显示该行，需在 cfg 的 `Diagnostics.Log` 关闭）。
- 修改后即时生效；旧版默认热键在首次启动时自动迁移。

### 依赖与兼容

- BepInEx 5.4.17（必需，x64）。
- 适用游戏版本：戴森球计划 0.10.35.29659（Steam build 27202173）。
- Nebula（可选）：安装并加入联机会话时启用联机适配；单机不需要。
- CheatEnabler（可选）：开启建筑师模式时，铺设不扣设备材料、也不认星球存货；关闭 CE 后已铺设备保留。
- 开启「自动前往待建造矿机」时会同时打开游戏的全银河绿模预警玩家偏好（随存档保存），关闭本模组不会自动还原该偏好。
- 科技树、统计面板、机甲面板打开时不影响批量施工；但不能在这些原版全屏界面中打开面板或进行单点铺设，请先打开面板再研究。

## 鸣谢

感谢 PlanetFinder 与 UXAssist 在界面布局与交互上的参考，以及 BepInEx、HarmonyX 与《戴森球计划》MOD 社区。

---

# AutoMiner

A mod that places mining equipment at the cursor or across the planet, inspects deposit coverage, and extends the local power grid; requires BepInEx 5.4.17 (x64).

## Features

### Nebula multiplayer

- Auto-detects a Nebula session when Nebula is installed; single-player and setups without Nebula keep the original behavior.
- Multiplayer supports `Alt+Q` single-deposit small/advanced miners (including the multi-target queue), planet-wide advanced-miner batches, automatic deposit grid coverage, Complete grid and automatic foundation. Miners, power nodes and foundation come only from your own hand and inventory; white ghosts are not queued. Each miner cluster and each power-node batch waits for the server replay; after 15 seconds or on a mismatch, placement pauses and asks you to reconnect, without resending or refunding.
- **Replacement**, **advanced-miner reuse**, **restore buried veins**, **Boost new advanced miners to 300%**, **Go to unfinished miners**, **Dense-place miners**, **oil placement/rotation**, **orbital collectors** and **Allow planet-wide single placement** are off by default in multiplayer. Clicking or enabling one first shows the multiplayer compatibility confirmation; confirming applies it to this multiplayer session only, and the saved setting applies again in single player. Entries marked `*` in the UI are these features.
- One miner cluster or one power-node batch is processed at a time per player. Stopping the queue while a reply is pending does not recall the request already sent, and no new placement can start until it resolves. Changing saves/planets or disconnecting clears the current queue and batch task.

### Single-site placement

- **Small miners**: Hold a mining machine or advanced mining machine, aim at a deposit and press `Alt+Q` to plan and place miners on that deposit. Pressing again on the same deposit does not restart the search or queue duplicates. Minimum coverage per miner is adjustable (1–15, default 4); funded ghosts are placed while stock lasts and white ghosts wait for construction drones.
- **Advanced-miner reuse**: With **Enable advanced-miner vein reuse** on, single-site and planet-wide placement target two advanced miners per deposit, and the cursor only picks the deposit. Placement happens only when a buildable pair passes vanilla checks; if no pair exists, nothing is placed. Deposits that already have two built or pending advanced miners are skipped. Shared veins deplete faster on finite resources.
- **Replacement and protection**: Built and pending miners and their connections are kept by default; enabling reuse alone removes nothing. **Allow single placement to remove existing miners** lets you rebuild the selected deposit: eligible isolated machines are replaced (nearby belts may be removed with them), while connected, busy, cross-deposit and pending machines are only supplemented in place. Logistics settings of old advanced miners are not migrated.
- **Range, foundation and buried veins**: Funded ghosts can be placed beyond mecha build range by default (**Allow planet-wide single placement**). **Automatic foundation** lays foundation over water-buried or foundation-covered sites first, consuming foundation and soil. **Restore buried veins** restores only eligible veins in the selected deposit.
- **Oil extractors**: Existing extractors and pending green ghosts prevent duplicate placement. With no item in hand, aim at a disconnected extractor and press `Alt+R` to rotate it in place without consuming a machine; attached belts, sorters or pending connections block rotation.
- **Planet stock**: Placement first uses building items from storage boxes and planet logistics stations and moves them into the mecha.

### Multi-target queue and auto-supply

- **Alt+Q multi-target queue**: Small and advanced miners share a first-in, first-out queue. With a miner in hand, press `Alt+Q` on several deposits to plan and place them one after another in the background, keeping up to 16 unfinished targets; oil extractors still run immediately. A deposit already being searched or waiting in the queue is not queued twice. Each target gets up to about 10 seconds from the start of its search; on timeout, the mod notifies you, skips it and continues with the next target. Opening the panel, moving the camera or changing the held item does not interrupt the queue. Pausing, opening fullscreen menus or unfocusing the window pauses it until you return; changing planets, loading a save or exiting clears it. The panel bottom shows progress, processed count and skipped count. **Stop queue** cancels the current target and its pending grid work, clears the remaining targets and keeps buildings already queued. While the queue is active, **Place batch**, **Dense-place miners** and **Complete grid** are unavailable.
- **Go to unfinished miners**: The panel toggle is off by default. When enabled, it repeatedly funds eligible mining and ground power-node ghosts on the current planet (from mecha, storage boxes, assembler products, belts and planet logistics stations), turns them green, and walks to the nearest green ghost so construction drones can finish it; when no green ghost is left it checks white ghosts again. If nothing can be funded for three seconds, a dialog lists the missing machines and counts and switches the option off after confirmation. It yields during placement and grid work, and does not take over movement while you hold an item, use construction tools or issue your own orders. White ghosts never count as placed miners, and taking from belts can briefly starve downstream lines.

### Planet-wide placement

- **Opening and equipment**: Press `Ctrl+Q` on the local planet; no item is needed, and fullscreen interfaces block placement. The equipment row holds Advanced Mining Machine, Oil Extractor, Orbital Collector and the action buttons. Pick an equipment icon, then click **Place batch** (**Fill equator** for collectors). Picking an Oil Extractor selects crude oil and vice versa; picking an Advanced Mining Machine selects all solid ores and vice versa. **ALL** toggles available minerals only; the gear opens settings; `Esc` closes settings first, then the unpinned main window.
- **Deposit list and summaries**: Deposits are grouped by mineral, each with its own summary row and deposit count; click a summary row or triangle to fold, and the header toggles all. Nodes, covered veins, missing veins and effective mined veins can be sorted within each mineral group; click again to reverse. Missing sorts largest gaps first without changing deposit numbers or placement order. The summary above the list counts coverage by built miners for the selected minerals: missing = total nodes − covered veins; pending miners do not count, and collapsing groups does not change totals. **Reused veins** = effective mined veins − covered veins and counts repeat bindings. Summaries and details show miner icons and theoretical output per minute; a single machine has only an icon, multiple machines show a count badge. The arrow at the end of a row starts vanilla blue-marker navigation and a move order; click it again to cancel. **List rows** defaults to 20 (4–32). Counts turn green with full coverage, and the effective count turns orange when it exceeds covered veins.
- **Deposit shape and coverage details**: The window first opens as a compact deposit table. Use **Show details** beside the planet name to open the right pane and **Hide details** to shrink the window again; your last manual choice is remembered (temporary narrow-screen or gas-giant fallbacks do not change it). Click a deposit row to select it; the first visible deposit is selected by default, and summary rows still only fold groups. The north-up map projects in metres and places miner icons at their real positions: small miners show a fan-shaped range and advanced miners an offset mining window, both rotated with the native orientation. Built outlines are solid and pending outlines are dashed; oil extractors show an icon only. Outlines are mining ranges and node markers are actual bindings: a solid green disc is built coverage, a hollow blue ring is pending only, and a solid orange disc means no miner. Missing in the table equals pending only plus no miner; pending miners do not contribute to built output. Hover a node or machine for bindings, supply and other details.
- **Dense-place miners**: With no item in hand, fill the solid deposit nearest the mecha with small miners without removing existing equipment. While running, only **Cancel dense placement** cancels it; pausing or fullscreen defers it until resuming. The panel reports missing nodes when full coverage cannot be reached.
- **Batch replacement and stopping**: Pair batches have their own confirmation. With reuse off, ordinary batch replacement requires **Allow batch placement to remove existing miners** plus confirmation. Only eligible built equipment is replaced: connections and busy logistics are kept, pending green ghosts are not cancelled, and belts are not removed as a chain. Progress counts processed targets. **Stop batch** keeps queued buildings and skips automatic grid work for this batch; normal completion follows the grid setting. The independent auto-travel and supply toggle is unchanged.

### Gas giant collectors

- **Fill the equator**: Fly near a gas giant, wait for it to load, press `Ctrl+Q` and choose **Orbital Collector · Fill equator**; the flight view works directly. Collectors are spaced evenly across 40 equatorial grid points; collectors already on grid points are kept, and white ghosts are queued when stock runs out. If existing collectors are off-grid, the mod asks before dismantling and rebuilding them onto the equator. Nothing is placed without usable gas or enough power; existing counts over 40 or a planet too small for 40 report a notice without changes.
- **Resource panel**: Shows each resource's base richness, built collectors, full collectors, stored and capacity totals, theoretical output per minute, and separate pending collector counts. Click a resource icon to filter and **ALL** to select or clear all; the filter only changes the list and never collection or **Fill equator**.

### Automatic grid coverage for deposits

- **Automatic coverage**: On by default. After normal completion of single-site, batch or dense placement, the mod tries to power ground-level mining buildings in the affected deposits (advanced miners, small miners, oil extractors) and connect them to the nearest reachable existing grid; orbital collectors are not included. Supply mode is A Tesla Tower (default, 10.5 m coverage / 22.5 m connection) or B Satellite Substation (26.5 m / 53.5 m), using the same node type for coverage and bridging. It checks distribution only, not generation capacity, and builds no generators; automatic coverage reuses existing nodes where possible and does not merge unrelated grids on its own.
- **Complete grid**: On the surface of the local solid planet, **Complete grid** tries to power miners across the planet and merge its separate grids. It first estimates deposits, grids, new nodes and materials; if new nodes are required, confirm before building, and you can stop midway. Pending Tesla Towers and Satellite Substations, funded or not, count toward the estimate to avoid duplicate nodes. Estimates are not live power: white ghosts need materials and connections take effect after construction. The panel shows estimates and construction progress. **Stop grid** keeps nodes already queued and stops further work; every new node must pass the vanilla placement check. Missing materials follow the miner rule: funded green ghosts consume stock, otherwise white ghosts are queued; **Go to unfinished miners** also funds and walks to white power-node ghosts, and nodes follow **Automatic foundation**. If no legal full-coverage plan exists, existing miners stay and the panel reports the estimated shortfall; if construction rejects a node, the panel asks you to estimate again. Existing nodes and connections are never removed or changed, and new nodes connect by vanilla rules after construction.

### Hotkeys

| Action | Default key | Config entry |
|---|---|---|
| Toggle batch mining panel | `Q + LeftControl` | `Keys/OpenPanel` |
| Single-site placement (with mining equipment in hand) | `Q + LeftAlt` | `Keys/Place` |
| Rotate disconnected oil extractor | `R + LeftAlt` | `Keys/RotateExtractor` |

- Left or right Ctrl/Alt work. Click the input in the panel gear to record a new combination, press `Esc` to cancel, or click **Reset**; middle mouse and side buttons are supported. While pinned, `Ctrl+Q` does not close the panel. Old default keys are migrated automatically on first launch.

### Settings

- 18 user config entries (3 hotkeys + 15 feature/display settings) live in `BepInEx/config/TTenYX.dsp.AutoMiner.cfg`. Most are in the panel gear; diagnostic logging is changed in the cfg.
- **Placement and reuse**: `Minimum coverage per small miner` (1–15, default 4), `Allow planet-wide single placement` (on), `Allow single placement to remove existing miners` (off), `Allow batch placement to remove existing miners` (off), `Automatic foundation` (on), `Restore buried veins` (on), `Enable advanced-miner vein reuse` (on), `Boost advanced miners to 300%` (on; all advanced miners on the planet run at 300% with 9× energy, and turning it off restores the machines this mod raised to vanilla 100%), `Denser small-miner coverage` (off, slower search).
- **Grid**: `Auto-cover deposit grid` (on), `Supply mode` (A Tesla Tower by default, B Satellite Substation optional).
- **Auto-supply**: `Go to unfinished miners` (off, synced with the panel toggle).
- **Display and diagnostics**: `Switch the theoretical rate format` (off: K/M/G abbreviations; on: full numbers, applied to both deposit and collector lists), `List rows` (default 20, range 4–32), `Diagnostic logging` (on, no panel row; disable it with `Diagnostics.Log` in the cfg).
- Changes apply immediately; old default hotkeys migrate automatically on first launch.

### Dependencies and compatibility

- BepInEx 5.4.17 (required, x64).
- Game version: Dyson Sphere Program 0.10.35.29659 (Steam build 27202173).
- Nebula (optional): enables the multiplayer adaptation when installed and in a Nebula session; not needed in single-player.
- CheatEnabler (optional): with Architect Mode on, placement consumes no building items and ignores planet stock; buildings stay after CE is turned off.
- Enabling **Go to unfinished miners** also turns on the game's galaxy-wide green prebuild warning preference (saved with the game); disabling this mod does not revert that preference.
- The tech tree, dashboard and mecha lab do not block batch placement, but you cannot open the panel or start single-site placement while those vanilla fullscreen interfaces are open; open the panel first, then research.

## Acknowledgements

Thanks to PlanetFinder and UXAssist for layout and interaction references, and to BepInEx, HarmonyX and the Dyson Sphere Program modding community.

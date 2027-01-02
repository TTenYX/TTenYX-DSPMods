# Changelog

## 0.5.1

### 中文

新增与改进
- 新增 Nebula 联机适配：联机中支持单簇小矿机/大矿机、Alt+Q 多目标队列、整星批量大矿机、自动补电、补齐电网与自动铺地基。矿机、电塔与地基只从本人手持和背包扣料，不排白模；每簇矿机、每批电塔等待服务器回播核对位置、参数与库存，超过 15 秒或核对不符会暂停并提示重新连接，不自动重发或退款。
- 联机中「拆旧替换」「大矿机复用」「恢复掩埋矿物」「大矿机自动调整至300%」「自动前往待建造矿机」「密铺当前采矿机」「油井放置/旋转」「轨道采集器」「允许全球范围单点铺设」默认不生效；点击或启用时弹出联机兼容性确认，确认后仅本次联机按单机方式执行，保存的设置值回到单机后继续生效。
- 新增 Alt+Q 多任务队列：连续对准多个矿簇按 Alt+Q 可排入最多 16 个目标，依次规划并铺设；每个目标最长约 10 秒，超时自动跳过；主面板显示处理进度与跳过数，可随时停止队列，已排建筑保留。
- 矿簇图矿点标记改为圆形：绿色实心为已建覆盖、蓝色空心为仅待建覆盖、橙色实心为无矿机覆盖，图例与点击命中同步更新。
- 矿机铺设等多条提示改为逐条显示，不再堆叠；等待服务器回播与联机未启用功能在界面中有对应标注。
- 修复联机铺设时客户端已扣料但服务器没有预建记录的问题：联机提交改走原版建造请求，由服务器处理并回播确认后继续。

### English

Added and improved
- Added Nebula multiplayer support: in a Nebula session, AutoMiner can place single small/advanced miners, run the Alt+Q multi-target queue, batch-place advanced miners across the planet, add automatic power coverage, complete the grid and lay foundations automatically. Miners, power nodes and foundations are paid only from your own hand and inventory; no unfunded ghosts are queued. Each deposit or power batch waits for the server replay to confirm positions, parameters and stock before continuing; a 15-second timeout or stock mismatch pauses and asks you to reconnect, without automatic retries or refunds.
- In multiplayer, replacement, advanced-miner reuse, buried-vein restoration, 300% advanced-miner speed, go-to/auto-supply, dense placement, oil extractor rotation, orbital collectors and planet-wide single placement are off by default. Clicking or enabling one shows a multiplayer compatibility confirmation; once confirmed, it runs with the single-player behavior for this session only, and your saved settings return on single-player.
- Added the Alt+Q multi-target queue: press Alt+Q on multiple deposits to queue up to 16 targets, planned and placed one by one. Each target has about 10 seconds; a timeout skips to the next. The main panel shows progress and skipped count, and you can stop the queue at any time while keeping queued buildings.
- Deposit map vein markers are now circular: solid green for built coverage, hollow blue for pending-only coverage and solid orange for no miner coverage, with matching legend and hit testing.
- Multiple placement notices now appear one at a time instead of stacking; waiting for server replay and multiplayer-disabled features are labelled in the UI.
- Fixed multiplayer placement taking items on the client while no prebuilds appeared on the server: multiplayer placement now goes through the vanilla build request, and continues only after the server replays and confirms it.

## 0.5.0

### 中文

- 新增矿簇详情。主窗默认显示紧凑列表，右栏可展开并记住上次选择；收展时，「自动前往」和覆盖汇总始终对齐左表右缘。
- 矿簇图标出矿点、矿机与采矿范围。已建范围为实线，待建为虚线；矿点按实际绑定区分已建覆盖、仅待建覆盖和无矿机覆盖。左表可按未覆盖矿点数排序，不改变施工顺序。
- 新增矿簇补电及「补齐电网」。默认在铺矿完成后为本轮矿簇尝试补电；可选电力感应塔或卫星配电站。全星补电和并网可先预估、再确认施工；接入电网不代表有足够发电量。
- 批量施工显示进度并可停止。停止会保留已排建筑，不再为该批次启动自动补电。大量矿簇的处理分摊到多帧。

### English

- Added deposit details. A compact list is the default, and the optional details pane remembers its last setting. The auto-travel toggle and coverage summary stay aligned to the list when the pane opens or closes.
- The deposit map shows veins, miners, and mining ranges. Built outlines are solid and pending outlines are dashed; vein markers distinguish built coverage, pending-only coverage, and no miner by actual bindings. Sort by uncovered veins without changing placement order.
- Added automatic deposit grid coverage and **Complete grid**. By default, finished placements try to cover the affected deposits with Tesla Towers or Satellite Substations. Preview proposed planet-wide coverage and grid connections before building. Grid connection does not guarantee sufficient generation.
- Batch placement shows progress and can be stopped. Stopping keeps queued buildings and skips automatic grid work for that batch. Large deposit scans are spread over multiple frames.

## 0.4.3

- 发布版本：包含下方 0.4.2 的全部修复；本版本无额外代码改动。

## 0.4.2

### 中文

- 修复：关闭「大矿机自动调整至300%」后，本模组调整过的大矿机（含手摆、以前版本排的、旧存档里的）会恢复原版 100% 速度；此前只停止写入，速度会永久停在 300%、耗电 9 倍。
- 配置说明与 README 改为与行为一致：该选项是星球范围规则，关闭即恢复原版；不再写「只影响新排设备」。
- 文档：补充已知副作用——自动补料会打开全银河绿模预警偏好、CE 建筑师模式下免费铺、科技树放行只针对批量施工。
- 修复：自动补料把白模标记为已供料后，按原版无人机补料流程刷新警告、通知与模型状态（`DeterminePrebuildWarning` → `NotifyPrebuildChange` → `AlterPrebuildModelState`），绿模立即更新，不再需要重进星球或重建。
- 修复：自动飞向已供料绿模时不再覆盖玩家自己下达的移动/采集/建造指令；检测到玩家指令时只暂停飞行，不会触发「自动建造暂停」弹窗。飞往同一目标途中也不再每秒重发移动指令。
- 修复：轨道采集器的赤道目标间距改用原版采集器分支的阈值（225 = 15 m），不再误用恒星站的 14297（119.6 m），小气巨不再被误判「放不下 40 台」。
- 修复：断料暂停弹窗只弹一次（恢复补料、换星球或重新开启选项前不再每 3 秒重弹），文案跟随游戏语言；补料后注册建造目标失败时会把虚影退回未供料状态，材料不会白花。

### English

- Fixed: turning off "Boost advanced miners to 300%" now restores every advanced miner this mod raised (hand-built, previously placed, or carried in old saves) to vanilla 100% speed. Before, it only stopped writing and the 300% speed (9x power) persisted forever.
- The config description and README now match the planet-wide rule and the revert behaviour.

## 0.4.1

### 中文

- 修复研究科技时被判成「全屏界面」而无法批量铺设：科技树、统计面板、机甲面板不再阻止铺设；星空图、戴森球编辑器、截图模式、暂停与退出菜单仍然阻止。
- 铺设被拒时日志会写明具体是哪种界面，便于定位。

### English

- Fixed batch placement being refused while the tech tree was open: the tech tree, dashboard and mecha lab no longer count as fullscreen blockers; the star map, Dyson editor, screenshot mode, pause and escape menu still do.
- The refusal log now names the exact overlay.

## 0.4.0

### 中文

- 铺设会识别星球存货：储物箱与行星物流塔里的建筑物品计入可用量，并在立项前搬进机甲；物流预留槽与制造台内容不动。此前只认背包与手持，仓库有货也会被判成不足。
- 主面板开关改名为「自动前往待建造矿机」，并改成完整循环：先给未供料虚影补料，补到的变成已供料虚影，随后走向最近的已供料虚影由建设机完工；没有已供料虚影时回头再查未供料虚影。
- 连续 3 秒补不上未供料虚影时弹窗列出缺少的矿机与数量，确认后自动关闭该开关，不再无声空转。
- 「矿机数量」列间距收紧：每格 32→26、列宽 76→52，两枚图标挨得更近；按钮文案按宽度自适应，长文案不再被截断。

### English

- Placement now counts planet stock: items in storage boxes and planet logistics stations are available and moved into the mecha before a prebuild is created. Reserved logistics slots and assembler contents stay untouched; before this, a stocked tower was treated as an empty inventory.
- The equipment-row toggle becomes **Go to unfinished miners** and runs the whole loop: fund white ghosts, turn them green, walk to the nearest green one so drones finish it, then check white ghosts again when no green is left.
- If nothing can be funded for three seconds, a dialog lists the missing machines and counts, and switches the option off after confirmation instead of idling silently.
- The miner-count column is tighter (32→26 per slot, 76→52 wide), and button captions shrink to fit instead of clipping.


## 未发布 / Unreleased

> 2026-12-13 注：本节内容实际随 0.3.0 包一起发布，保留原文不改编号。

### 中文

- 新增「启用大矿机矿点复用」（默认开）：单点和批量仅在有合法双机方案时铺设。先比总绑定点次，同分比共享矿点；没有最低共享门槛。矿簇已有或待建大矿机达到两台时跳过。
- 单点复用时，光标只用来选矿簇；两台位置和朝向独立搜索。允许等待更久，也可以取消。
- 本次目标里可安全替换的孤立单台先预验双机再重排，保住原覆盖；受保护的单台只补不拆。第二台施工复验失败时，撤回本轮可撤销的预建，不把单台记为成功。
- 复用模式下不再补铺小矿机；批量进度新增「成对 / 单台 / 重排」计数。
- 新增「大矿机自动调整至300%」（默认开）：本模组新铺设的大矿机按 300% 速度运行。耗电沿用原版平方公式，300% 即 9 倍；只写本模组新排的设备，手摆的和以前排的不动；库存不足排的未供料虚影在建设无人机完工时补写。
- 面板设备与矿种联动：点萃取站自动勾选原油，点原油切回萃取站；点大矿机时若无固体矿勾选则全选固体矿，点任一固体矿切回大矿机。
- 诊断日志改为默认开启，设置面板不再显示该行；需要关闭时在 cfg 里改。
- 新增「自动前往待建造矿机」（默认关，主面板设备行最右侧开关）：开启后每 5 秒扫描当前星球未供料的采矿虚影，从机甲背包、储物箱、制造台产物、传送带任意位置、行星物流塔依次取料补足；只补料不秒建，完工交给原版无人机。补料后每秒飞向最近的已供料矿机虚影；批量铺设或单点搜索运行期间自动暂停。未供料虚影不计入铺设算法。
- 大矿机 300% 改为星球范围规则：手动摆放的大矿机也会被调整到 300%，未供料虚影与已拆除对象不受影响。
- 修复单点大矿机搜索中途被丢弃：手持为空（如打开面板后）不再中止任务，只有切换到别的物品才取消。
- 「自动前往待建造矿机」不再在手持建筑或建造工具激活时给机甲下移动指令，避免打断正在进行的铺设。
- 设置窗行序按功能重排：地基 → 掩埋 → 全球单点 → 更密小矿机 → 最低覆盖数 → 300% → 矿点复用 → 单点拆旧 → 批量拆旧 → 产量格式 → 列表行数。
- 设置窗文案：自动地基说明移入「自动铺地基」问号；「启用更密小矿机覆盖」「启用大矿机矿点复用」补问号说明；复用项改名；移除「大矿机自动调整至300%」的问号。
- 改名：「允许全球范围单点铺设」「大矿机自动调整至300%」「允许单点铺设拆除已有矿机」「允许批量铺设拆除已有矿机」「理论产量显示格式切换」「列表行数」「小矿机最低覆盖数」。
- 双机搜索增加进度、被拒落点与任务丢弃日志，长时间搜索会提示「仍在进行」，不再是无声等待。
- 新增「理论产量显示格式切换」（默认关）：理论产量默认按 K/M/G 缩写保留两位小数，勾选后显示完整数字；矿簇列表与采集器列表同时生效。
- 矿簇列表新增「复用矿脉数」列（= 等效开采矿脉数 − 已覆盖矿脉数），大于 0 用蓝色显示，作为两台共享矿点的直接读数；主窗宽度相应加宽，气巨列表列宽同步拉开。
- 两台逐台通过原版建造检查；第二台校验时第一台已经有真实预建碰撞体。完整配对后再触发秒建。
- 适配 0.10.35.29659（Steam build 27202173）：地形改造去掉了 planter 计数参数，自动铺地基恢复可用。

### English

- New `Placement.LargeMinerReuse` (default on): only a buildable pair is placed. It maximizes total bindings, then shared veins, without a minimum shared count. Deposits with two built or pending machines are skipped.
- Single-site placement uses the cursor to select the deposit. The search checks the two sites and rotations independently and can be cancelled.
- Only isolated single miners at selected deposits are replaced, after both replacement sites pass preflight and preserve the old veins. Protected miners are only supplemented. If staging fails, the mod rolls back prebuilds it can still identify as its own.
- Small miners are no longer queued by reuse; the batch progress line reports paired, single, and repaired counts.
- New `Placement.LargeMinerSpeed300` (default on): advanced miners placed by this mod run at 300% (`MinerComponent.speed = 30000`). Power follows the vanilla squared formula, so 300% costs nine times the energy. Only new placements are written; hand-built machines and earlier runs stay at vanilla speed; unfunded ghosts are boosted when construction drones finish them.
- Equipment and mineral rows stay in sync: choosing the Oil Extractor selects crude oil, choosing crude oil switches back to the extractor, and choosing an Advanced Mining Machine selects all solid ores while none is selected.
- New `Display.FullTheoreticalRate` (default off): theoretical output stays abbreviated as K/M/G with two decimals until enabled, then shows the complete number in both the deposit and collector lists.
- The deposit table gains a "reused veins" column (effective mined minus covered), shown in blue when positive, so the shared-vein count is readable at a glance; the main window and the gas table widen to fit it.
- The second miner is checked against the first miner's real prebuild colliders. Instant construction runs only after the complete pair has passed staging.
- Supports 0.10.35.29659 (Steam build 27202173), where `FlattenTerrainReform` dropped the planter counter, so automatic foundation works again.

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

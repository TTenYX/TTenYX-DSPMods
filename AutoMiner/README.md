# AutoMiner

## 中文

手持采矿机、大型采矿机或原油萃取站，将光标移到矿脉或油井上，按**鼠标中键**自动铺设。将光标移到已建造、未接线的原油萃取站上，按 `Alt+R` 原地旋转 90°；无需手持萃取站。

### 单点铺设

- 小矿机默认每台至少覆盖本群 4 个矿点；新旧矿机可以共享矿点。大矿机一次放置一台。
- 默认可在机甲建造范围外放置已供料的绿模。放置消耗设备，检查原版碰撞和地形；待建设无人机可到达时才完工。启用自动地基时，可为缺少地面支撑的候选位置铺地基，不主动掩埋矿脉。
- 默认保留已有矿机、待建矿机及接线。可选拆除目标群的已建大小矿机并重铺；拆除仍受原版范围及单点连带规则限制，可能回收邻接带段，不会连锁拆整线或自动接回传送带。
- 已有萃取站或待建绿模的油井不会重复铺设。旋转不改变位置和油井，不额外消耗设备；已接传送带、分拣器或有待建接线时不能旋转。

### 行星批量铺设

在本地星球按 `Ctrl+S` 打开批量采矿面板。普通地面视图和行星视图都能启动矿机和油站批量，不必手持设备。点击矿物图标切换矿种，点击「ALL」切换全选和全不选。大型采矿机铺设已选固体矿脉，原油萃取站铺设已选油井。齿轮打开设置，图钉可置顶主窗；取消图钉后才能关闭主窗。

每处仍检查地形与碰撞。矿簇无法完整覆盖时，面板会报告漏点。库存充足时排已供料的绿模，不足时排白模。默认只补铺。

批量拆旧须单独开启并在面板中确认。只重铺满足条件的已建设备，不拆接线或在途物流设备、不取消待建绿模、不连带拆传送带。旧大矿机的物流设置不会迁移。可以取消尚未处理的目标，已完成的操作不会撤销。

### 气态巨星采集器

飞到气态巨星并打开行星视图，面板会显示「轨道采集器 · 铺满赤道」（没有采集器物品也会排白模）。点击后按原版规则沿赤道环等距排布采集器：只在赤道（y≈0）、站间距不小于原版恒星站规则、自动跳过已有站点和待建，绿模优先、物品不足的部分改排白模。气巨无可用气体或能量不足时提示并不铺设。

### 配置

- `Keys.OpenPanel = S + LeftControl`：打开或关闭批量采矿面板，左右 Ctrl 都有效。`Keys.Place = Mouse2`：自动铺设。`Keys.RotateExtractor = R + LeftAlt`：旋转萃取站，左右 Alt 都有效。在齿轮设置里点「改键」录入新组合，按 `Esc` 取消；可恢复默认，铺设和旋转也可禁用。使用设置窗改键会立即保存。
- `Placement.SmallMinerMinimumVeins = 4`：小矿机自动铺设的最低覆盖数，可用滑块调整为 1–15。`Placement.AllowOutsideBuildRange = true`：单点允许范围外绿模。`Placement.ReplaceExistingMiners = false`：单点默认不拆旧。
- `Placement.LayFoundationForBuried = true`：矿点被水或地基掩埋时，先自动铺地基再正常铺设；消耗真实地基物品和沙土，矿脉保持可开采。`Placement.FoundationBrushType = 7`：自动铺设时的原版地基外观（1–6 有贴花，7 无贴花）。7 仍会平整地面并消耗地基与沙土；关闭「自动铺地基」才会停用自动地基。
- `PlanetBatch.ReplaceExisting = false`：全星批量默认不拆旧，独立于单点开关。
- 库存不足时不再拒绝铺设：背包里有设备就排绿色已供料绿模，不够就排白色未供料绿模（白模），由建设无人机后续补料。

## English

Hold a Mining Machine, Advanced Mining Machine, or Oil Extractor, aim at a deposit or seep, and press **middle mouse** to place it. Aim at a built, disconnected Oil Extractor and press `Alt+R` to rotate it 90° in place. You do not have to hold an extractor.

### Single-site placement

- Each ordinary miner needs at least four nodes from the target deposit by default. Existing and new miners may share nodes. Advanced miners are placed one at a time.
- Funded green prebuilds can be queued beyond mecha build range by default. Equipment, collision, and terrain checks still apply. Construction drones finish them when they can reach them. Automatic foundation can support otherwise ungrounded sites without intentionally burying veins.
- Built and pending miners and their connections are kept by default. Optional replacement can dismantle ordinary and advanced miners on the selected deposit. Normal dismantle range and single-object rules apply: attached belts may be dismantled, but entire lines are not removed or reconnected.
- Existing and pending extractors prevent duplicate placement. Rotation preserves the target well and position and does not require a spare machine. It is blocked by built or pending belt and sorter connections.

### Planet-wide placement

Press `Ctrl+S` on the local planet to open the batch mining window. Start miner and extractor batches from either normal ground view or globe view; you do not have to hold the equipment. Click an icon to toggle that resource, or **ALL** to select or clear every resource. Choose **Advanced Mining Machines** for selected solid deposits or **Oil Extractors** for selected seeps. The gear opens settings. Use the pushpin to keep the main window on top; unpin it before closing.

Terrain and collision checks still apply. The window reports deposits it could not fully cover. Available equipment is queued as funded prebuilds; missing equipment becomes unfunded prebuilds. Fill-only mode is the default.

Planet-wide replacement is a separate setting and requires confirmation. It preserves connected equipment, active logistics and pending construction. It does not remove belts or transfer old advanced-miner logistics settings. Cancelling stops the remaining work; it does not undo changes already made.

### Gas giant collectors

Fly to a gas giant and open the planet view; the panel then offers **Orbital Collectors · Fill the equator**. It spaces collectors evenly on the equator ring using the game's stellar-station spacing, skips existing stations and prebuilds, and uses funded green prebuilds first with white unfunded ones for the remainder. A gas giant without usable gas or with insufficient energy is refused with a message.

### Configuration

- `Keys.OpenPanel = S + LeftControl` toggles the batch window and accepts either Ctrl key. `Keys.Place = Mouse2` places equipment. `Keys.RotateExtractor = R + LeftAlt` rotates an extractor and accepts either Alt key. Click **Rebind** in the gear window to record a new shortcut; press `Esc` to cancel. You can restore defaults and disable placement or rotation. In-game changes take effect and are saved immediately.
- `Placement.SmallMinerMinimumVeins = 4` sets the minimum for ordinary miners, adjustable from 1 to 15 with a slider. `Placement.AllowOutsideBuildRange = true` allows distant single-site prebuilds. `Placement.ReplaceExistingMiners = false` keeps existing solid miners during single-site placement.
- `Placement.LayFoundationForBuried = true` lays foundation over water-buried or foundation-covered deposits before placing. It consumes real foundation items and soil, and keeps veins minable. `Placement.FoundationBrushType = 7` selects the vanilla appearance (1–6 apply decals; 7 has no decal). Style 7 still levels terrain and consumes foundation and soil. Turn off automatic foundation to prevent automatic terrain reform.
- `PlanetBatch.ReplaceExisting = false` preserves existing equipment during planet-wide placement, independently of the single-site setting.
- Insufficient inventory no longer blocks placement: funded green prebuilds are used while equipment is available, and the remainder becomes white unfunded prebuilds that construction drones fund later.

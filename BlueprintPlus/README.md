# BlueprintPlus

基于 BepInEx 的戴森球计划蓝图增强模组：提供蓝图检查器折叠与编辑、快速蓝图库、装饰蓝图、批量设置和单机快捷工具。DSPCore 为可选集成，不安装也可使用全部功能。

## 功能

### 快速蓝图库

- 按 `Ctrl+O` 开关；可拖动标题栏、点图钉置顶。`Esc` 优先执行原版操作，再关闭布局设置或未置顶的浮窗。
- 齿轮可调行数、列数与显示行数（1～10，新档默认 2 行、5 列、显示 2 行）；改变列数时按原顺序重排，超出容量的绑定只隐藏、不删除。
- 原版蓝图库右键选择「添加到快速蓝图库」；点空格「＋」或右键「重新绑定」后，直接点击原版蓝图库中的蓝图即可绑定，也可把蓝图拖到具体格位。格间拖动可换位，拖到已占用格会先确认替换；满格时最多自动增加一行。
- 双击格位读取最新蓝图并进入粘贴预览；当前粘贴预览使用的蓝图会在快速库中高亮「使用中」。
- 布局与绑定通过 DSPCore 随存档保存；另存为时继承当前布局，之后各自独立。未接入 DSPCore 时仅当前游戏会话有效；窗口显示/隐藏、位置与置顶状态保存在本机。

### 蓝图检查器与蓝图库

- **分区折叠**：蓝图介绍、包含设施、配方、传送带标记、物流、蓝图大小与锚点、快捷键说明可分别折叠，状态在各入口共享并记住滚动位置。
- **检查器编辑**：可修改配方、物流物品、传送带标记、建筑等级、蓝图宽高与锚点，保存蓝图后生效。
- **悬停提示**：配方、物流物品、传送带标记显示原版风格信息浮窗；物流区按供应 / 需求 / 仓储使用原版底色，并在行右侧显示货槽上限。
- **蓝图库**：记住上次打开的目录；在已有蓝图中粘贴蓝图字符串时按住 `Shift` 保留原介绍、图标与布局；文件和文件夹可拖到目标文件夹或路径面包屑移动；编辑面板中可拖动属性行调整属性顺序。

### 蓝图放置与建造工具

- **第三人称视角**：蓝图模式下按 `J`（可在原版按键页重绑）在第三人称与上帝视角间切换。
- **轴锁与网格偏移**：`Ctrl+T` 锁定经度，`Ctrl+G` 锁定纬度，`Ctrl+B` 在鼠标处设置网格捕捉偏移；退出蓝图粘贴时自动重置（可配置）。
- **蓝图镜像**：`Shift+T` / `Shift+G` 对当前蓝图预览做经向 / 纬向镜像。
- **气态巨星蓝图**：可在气态 / 冰巨星上放置由气态巨星可建建筑组成的蓝图。
- **未解锁配方**：蓝图中的装配机和研究站可保留尚未解锁的配方，解锁前停机，解锁后恢复工作。
- **装饰蓝图（默认开启）**：可复制、预览和粘贴装饰物与天然植被，不消耗沙土。检查器以只读「装饰物与植被」统计展示数量，悬停可查看名称、来源与说明；未含地基时，装饰物与植被也参与蓝图选区范围。
- **批量设置**：蓝图复制模式下按 `Ctrl+H`，按型号图标选择建筑，勾选字段并预览后应用。支持已建建筑、白模与绿模，可设置配方、增产、物流、防御、仓储、能源、监测及原版沙盒专用参数；研究站联动字段作用于整叠。
- **物流塔安全退料换货**：默认跳过有在途订单或无法全部退回货物的槽位；批量修改支持撤销 / 重做设备参数。
- **蓝图复制全选**：`Alt+A` 选中当前星球的建筑与可复制装饰/植被；可配置是否包含未建造的白模、绿模和残骸重建预建。启用 UXAssist 的蓝图全选时保持其原键位并同步这些选项。
- **复制保留原样**：沙盒下 `Shift+左键` 复制装饰物 / 植被时保留原大小与初始朝向。
- **手植 90° 步进**：手植植被 / 矿脉时按 `Alt+R` 切换到下一个 90° 网格，普通 `R` 与 `Shift+R` 保持原版行为。
- **建筑完工保护装饰**：建筑从绿模完工并整平地形时，只清除天然植被与石头，保留玩家放置的装饰物与植被。
- **粘贴时序修复**：含地基改造的蓝图先完成地形改造，再放置蓝图自带的装饰与植被，避免被清杂循环误删。
- **自动补地基掩埋矿物**：按空格自动补地基时（含建筑与矿脉碰撞触发的补地基），若粘贴面板已开启「矿物掩埋」，会同时掩埋受影响格及碰撞矿脉；只处理建筑-矿脉碰撞，其它碰撞按原版规则处理。
- **选区删除与框选拆除**：蓝图复制工具中 `Ctrl+X` 删除已选建筑与植被；`F3` 拖框保留物流连带并补全固定点。两者共用容量 / 占用预检与确认。
- **F1 / F2 拆除装饰与植被**：原生单点 / 框选拆除同样支持装饰物与天然植被，跟随「建筑设施」勾选并计入拆除数量。
- **统一撤销与重做**：`Ctrl+Z` / `Shift+Z` 撤销、重做建造、拆除、升级、粘贴以及装饰物与植被操作；部分成功只记录实际变化。

### 热键

| 操作 | 默认按键 | 配置文件项（`[Hotkeys]`） |
|---|---|---|
| 切换蓝图上帝视角 | `J` | `Camera` |
| 经度锁 | `Ctrl+T` | `LockLongitude` |
| 纬度锁 | `Ctrl+G` | `LockLatitude` |
| 网格捕捉偏移 | `Ctrl+B` | `GridOffset` |
| 经向镜像 | `Shift+T` | `MirrorLongitude` |
| 纬向镜像 | `Shift+G` | `MirrorLatitude` |
| 撤销 | `Ctrl+Z` | `Undo` |
| 重做 | `Shift+Z` | `Redo` |
| 框选拆除 | `F3` | `DragRemove` |
| 删除蓝图选区 | `Ctrl+X` | `DismantleSelected` |
| 蓝图复制全选 | `Alt+A` | `SelectAll` |
| 手植 90° 步进 | `Alt+R` | `PlantRotate90` |
| 建筑批量设置 | `Ctrl+H` | `BatchSettings` |
| 快速蓝图库 | `Ctrl+O` | `QuickBlueprints` |

- 安装 DSPCore 时可在其按键页实时改键；未安装 DSPCore 或某个键未能由 DSPCore 接管时，该键自动使用本地回退，可在配置文件 `TTenYX.DSP.BlueprintPlus.cfg` 的 `[Hotkeys]` 节填写，例如 `"Ctrl+H"`、`"Alt+R"`、`"F3"`。支持左右修饰键混写，精确匹配修饰键。
- 使用本地回退时，`Ctrl+T` 默认与原版「开关建设无人机」同键，可把 `LockLongitude` 改成其它组合避开。

### 设置

- 42 项功能配置保存在 `BepInEx/config/TTenYX.DSP.BlueprintPlus.cfg`，也可用 Configuration Manager 修改；安装 DSPCore 后在「模组设置」页中管理。
- 折叠、面板等轻量选项即时生效；重型功能开关在启动时决定是否启用，修改后重进游戏生效。
- 从 BpToolOpt 升级时，首次启动会自动迁移旧配置、快速蓝图库窗口设置与存档内的快速蓝图库布局和绑定。
- 检测到 BlueprintTweaks 时，BlueprintPlus 接管其蓝图功能并停用其插件组件；检测到 Nebula 联机模组时进入只读安全模式。

### 依赖

- BepInEx 5.4.17（必需）
- DSPCore 0.3.0+（可选；用于设置页、按键重绑与快速蓝图库按存档保存）

## 鸣谢

感谢 kremnev8 与 BlueprintTweaks 贡献者；本模组的蓝图功能参考了 BlueprintTweaks 的行为与实现思路。感谢 DecorationBlueprint 作者 cat_yummi 与 UXAssist 作者 soarqin。

---

# BlueprintPlus

A BepInEx blueprint toolkit for Dyson Sphere Program: collapsible and editable blueprint inspector, quick blueprint library, decoration blueprints, batch settings and single-player shortcut tools. DSPCore is an optional integration; all features work without it.

## Features

### Quick Blueprint Library

- Press `Ctrl+O` to toggle; drag the title bar to move it and click the pin to keep it on top. `Esc` handles vanilla actions first, then closes the layout settings or the unpinned shelf.
- The gear changes Rows, Columns and Visible rows (1–10; defaults are 2 rows, 5 columns and 2 visible rows). Changing Columns wraps the same slots in order; slots beyond capacity are hidden, not deleted.
- Right-click a blueprint in the original library and choose **Add to Quick Blueprint Library**. Click `+` on an empty slot or **Rebind** from its context menu, then click a blueprint in the original library to bind it directly; you can also drag a blueprint onto a slot. Drag between slots to swap; dropping onto an occupied slot asks before replacing. When full, at most one row is added automatically.
- Double-click a slot to load the latest saved blueprint into paste preview. The blueprint currently in paste preview is highlighted as **IN USE** in the shelf.
- Layout and bindings are saved per save through DSPCore; Save As inherits the layout and then evolves independently. Without DSPCore they last for the current session only. Window visibility, position and pinning are stored locally.

### Blueprint Inspector and Library

- **Collapsible sections**: blueprint description, included facilities, recipes, belt markers, logistics, blueprint size and anchor, and shortcut guide fold independently, share their state across views and keep the scroll position.
- **Inspector editing**: edit recipes, logistics items, belt markers, building tiers, blueprint width/height and anchor; changes take effect when the blueprint is saved.
- **Hover tips**: recipe, logistics item and belt-marker tiles show native-style tooltips; logistics rows use the original supply / demand / storage colours and show the slot limit on the right.
- **Blueprint library**: remembers the last folder; hold `Shift` while pasting a blueprint string into an existing blueprint to keep its description, icons and layout; drag files and folders onto a folder or breadcrumb to move them; drag property rows in the inspector to reorder properties.

### Blueprint Placement and Build Tools

- **Third-person camera**: press `J` in blueprint mode (rebindable on the vanilla Keys page) to toggle between third-person and god view.
- **Axis lock and grid offset**: `Ctrl+T` locks longitude, `Ctrl+G` locks latitude and `Ctrl+B` sets a grid snap offset at the cursor; resets when blueprint paste closes (configurable).
- **Blueprint mirroring**: `Shift+T` / `Shift+G` mirrors the current blueprint preview along longitude / latitude.
- **Blueprints on gas giants**: place blueprints made only of gas-giant-buildable buildings on gas and ice giants.
- **Locked recipes**: assemblers and labs keep not-yet-unlocked recipes; they stay idle until unlocked and resume afterwards.
- **Decoration blueprints (on by default)**: copy, preview and paste decorations and natural vegetation without consuming sand. The inspector shows a read-only "Decor & plants" count, with names, sources and descriptions on hover. Without foundations, selected decorations and vegetation also define the blueprint selection area.
- **Batch settings**: in blueprint copy mode press `Ctrl+H`, pick a model by icon, select fields, preview the effects and apply. Supports built buildings, white and green prebuilds; edit recipes, proliferation, logistics, defense, storage, power, monitoring and vanilla sandbox-only settings. Linked lab fields apply to the whole stack.
- **Safe station item replacement**: by default skips slots with orders in flight or stock that cannot be fully returned; batch changes support undo / redo of settings.
- **Select all in blueprint copy mode**: `Alt+A` selects buildings and copyable decorations/plants on the planet; optionally includes unbuilt white prebuilds, green prebuilds and destroyed-ruin rebuild prebuilds. When UXAssist select-all is enabled, its own key is kept and these options are honoured.
- **Keep transforms on copy**: `Shift+left-click` copying decorations/plants in sandbox keeps their source scale and initial yaw.
- **90-degree planting step**: while hand-planting vegetation or veins, `Alt+R` advances to the next 90-degree grid point; plain `R` and `Shift+R` keep vanilla behaviour.
- **Building completion keeps player decorations**: when a building finishes from its green prebuild and flattens terrain, only natural vegetation and rocks are removed; player-placed decorations and vegetation survive.
- **Paste ordering fix**: blueprints that reform terrain finish the native reform before planting their own decorations and vegetation, so they are not removed by the native clearing loop.
- **Bury veins during auto-foundation**: when Space auto-fills foundations (including foundations triggered by building-vein collisions) and the paste panel's Bury veins option is on, affected cells and colliding veins are buried too; other collision types keep vanilla handling.
- **Selection dismantle and drag remove**: press `Ctrl+X` in blueprint copy mode to remove selected buildings and vegetation; `F3` drag selection keeps its logistics closure and expands to a fixed point. Both share capacity/occupancy prechecks and confirmations.
- **F1 / F2 dismantle decorations and vegetation**: vanilla single and area dismantle also remove decorations and natural vegetation, following the Facilities filter and counting toward the dismantle total.
- **Unified undo and redo**: `Ctrl+Z` / `Shift+Z` undo and redo building, dismantling, upgrading, pasting and decoration/vegetation actions; partial success records only actual changes.

### Hotkeys

| Action | Default key | Config entry (`[Hotkeys]`) |
|---|---|---|
| Toggle blueprint god view | `J` | `Camera` |
| Longitude lock | `Ctrl+T` | `LockLongitude` |
| Latitude lock | `Ctrl+G` | `LockLatitude` |
| Grid snap offset | `Ctrl+B` | `GridOffset` |
| Mirror longitude | `Shift+T` | `MirrorLongitude` |
| Mirror latitude | `Shift+G` | `MirrorLatitude` |
| Undo | `Ctrl+Z` | `Undo` |
| Redo | `Shift+Z` | `Redo` |
| Drag remove tool | `F3` | `DragRemove` |
| Dismantle blueprint selection | `Ctrl+X` | `DismantleSelected` |
| Select all for blueprint copy | `Alt+A` | `SelectAll` |
| Hand-plant 90° step | `Alt+R` | `PlantRotate90` |
| Batch building settings | `Ctrl+H` | `BatchSettings` |
| Quick blueprint library | `Ctrl+O` | `QuickBlueprints` |

- With DSPCore, rebind keys live on its Keys page. Without DSPCore, or for any key DSPCore does not register, that key falls back to local polling and can be edited in the `[Hotkeys]` section of `TTenYX.DSP.BlueprintPlus.cfg`, for example `"Ctrl+H"`, `"Alt+R"` or `"F3"`. Left/right modifier tokens are accepted and modifiers are matched exactly.
- Under local fallback, `Ctrl+T` shares its default with vanilla "Toggle construction drone"; change `LockLongitude` to another combination to avoid the overlap.

### Settings

- 42 feature options live in `BepInEx/config/TTenYX.DSP.BlueprintPlus.cfg` and can also be edited with Configuration Manager; with DSPCore they are also available on its Mod Settings page.
- Light options such as folds and panels apply immediately; heavy feature toggles decide at startup whether to install their behaviour, so restart the game after changing them.
- Upgrading from BpToolOpt automatically migrates the old settings, quick blueprint library window preferences and the per-save quick library layout and bindings on first launch.
- When BlueprintTweaks is loaded, BlueprintPlus takes over its blueprint features and disables its plugin component; when the Nebula multiplayer mod is loaded, it enters a read-only safe mode.

### Dependencies

- BepInEx 5.4.17 (required)
- DSPCore 0.3.0+ (optional; enables the settings page, key rebinding and per-save quick blueprint library storage)

## Acknowledgements

Thanks to kremnev8 and the BlueprintTweaks contributors; BlueprintPlus builds on the behaviour and implementation ideas of BlueprintTweaks. Thanks to cat_yummi (DecorationBlueprint) and soarqin (UXAssist).

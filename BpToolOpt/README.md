# BpToolOpt

基于 BepInEx 的蓝图工具，可选接入 DSPCore；0.1.1 提供五区折叠、蓝图检查器编辑、蓝图库便捷操作、蓝图数据兼容，并接入 BlueprintTweaks 1.6.13 的主要单机重型功能。

## 功能说明

- **分区折叠**：蓝图介绍、蓝图大小和锚点、包含设施、物流、腰带提示，以及配方、按键绑定提示都有 `▼ / ▶` 折叠标题。默认展开（按键绑定提示默认收起），各自记住状态；蓝图库、复制、粘贴三处共用。折叠只隐藏该区正文，不隐藏名称、路径、保存、复制等全局按钮。箭头在标题文字左侧且文字与「蓝图存放路径」等标签对齐；「包含设施」的标题与设施计数同一行；切换折叠时保留当前滚动位置。
- **蓝图检查器编辑**：配方、物流物品、腰带提示、建筑等级、蓝图宽高与锚点可编辑；修改在保存蓝图后生效。包含设施仍使用游戏原版图标，物品、配方和信号使用游戏原始图标。
- **蓝图库便捷操作**：记住上次打开的目录；在已有蓝图中粘贴蓝图字符串时按住 Shift，可保留原介绍与图标与布局；蓝图文件/文件夹可拖动移动（见下）。
- **拖拽移动蓝图**：在蓝图库把蓝图文件或文件夹拖到目标文件夹，或拖到上方路径面包屑后松手，即可移动；目标同名时拒绝覆盖，不能把文件夹拖进自身子目录。
- **属性拖动排序**：在蓝图库右侧编辑面板悬停属性行，按住行右端拖动区上下拖动即可调整属性顺序（其余行实时让位，靠视口边缘自动滚动）；仅蓝图库面板生效，点「保存更改」才写入，复制/粘贴流程不受影响。该功能合并自 BpFieldDragSort，旧 BFDS 插件若仍在运行会被 BpToolOpt 自动停用。
- **第三人称蓝图视角**：蓝图模式下按 `J`（可在原版按键页重绑）在第三人称与上帝视角之间切换。
- **轴锁与网格偏移**：蓝图粘贴、建造与改造模式支持 `Ctrl+T` 经度锁、`Ctrl+G` 纬度锁、`Ctrl+B` 在鼠标处设定网格捕捉偏移；退出蓝图粘贴模式时重置（可关）。
- **蓝图镜像**：按 `Shift+T` / `Shift+G` 对当前蓝图预览做经向 / 纬向镜像。
- **气态巨星蓝图**：可在气态 / 冰巨星上放置蓝图；只允许 `BuildInGas` 的建筑，否则给出提示并拒绝。
- **粘贴未解锁配方**：蓝图里的装配机、研究站可保留尚未解锁的配方；解锁前保持停机，解锁后恢复工作。
- **框选拆除**：进入拆除模式后按 `F3` 切换框选拆除，可用配置排除物流站；拆除动作进入撤销记录。
- **工厂撤销 / 重做**：`Ctrl+Z` / `Shift+Z` 撤销、重做建造、拆除、升级与蓝图粘贴；可设历史上限、排除物流站、离开星球时清空提示。
- **快捷键提示面板**：蓝图检查器中附可折叠的快捷键列表。安装 DSPCore 时，以上热键托管到 DSPCore 按键页并可重绑。
- **设置**：所有配置从 BepInEx 的 `TTenYX.DSP.BpToolOpt.cfg` 读取；安装 DSPCore 时还会托管到其原版「模组设置」分页。在设置页点「应用」后，折叠状态、面板开关等即时生效，无需重启。
- **数据兼容**：读写 BlueprintTweaks 的 v4 蓝图扩展；在 v4 尾部追加 BpToolOpt 的带长度、版本与 CRC32 的校验块。旧蓝图与 BPT 的锚点、地基调色板、自定义 TLV 数据按兼容规则处理；坏块只丢弃 BpToolOpt 自身块，不破坏原蓝图。
- **接管 BlueprintTweaks**：检测到 BlueprintTweaks（BPT）已加载时，BpToolOpt 接管其蓝图功能——安装自身补丁前移除 BPT 的全部 Harmony 补丁（实测 74 个）并停用 BPT 插件组件，本次游戏仅 BpToolOpt 的蓝图功能生效；进入游戏主菜单时弹出提示说明该状态。本版本为纯单机；检测到 Nebula 主插件时进入安全模式，不提供会改蓝图、世界或存档的编辑操作。

## 边界说明

- 按 grill 约定，`forcePaste` 与自动地基填铺不在范围内。
- 重型功能的开关在启动时决定是否接入补丁；修改其开关后建议重开游戏。折叠、面板等轻量选项即时生效。
- 本版重型功能的适配层（`src/Port/`）参照 BlueprintTweaks 的 MIT 源码与行为重新实现，未沿用其 CommonAPI / Nebula 依赖；许可与来源见 `THIRD_PARTY_NOTICES.md`。

## 依赖

- BepInEx 5.4.17（必需）
- DSPCore 0.2.0+（可选；需含 `ModKind.Standard`、`OptionsSection(...).ShowInSettings()`、`BindExisting`）

不安装 DSPCore 或版本不匹配时，蓝图折叠与 cfg 配置仍可使用；DSPCore 设置页与按键重绑集成会跳过并写日志。

## 鸣谢

感谢 kremnev8 与 BlueprintTweaks 的贡献者。BlueprintTweaks 的 MIT 源码与游戏内实际行为是本次实现的参照；重型功能按其行为与补丁点重新实现。BpToolOpt 使用独立的 GUID、配置与界面。

---

# BpToolOpt

Blueprint tools for Dyson Sphere Program built on BepInEx; DSPCore integration is optional. Version 0.1.1 provides foldable inspector sections, blueprint editor tools, browser conveniences and BlueprintTweaks data compatibility.

## Features

- **Collapsible sections**: blueprint description, blueprint size and anchor, included facilities, logistics, belt hints, recipes and key-binding hints each get a `▼ / ▶` fold title. They start expanded (key-binding hints start collapsed), remember their state independently, and are shared by the browser, copy and paste views. Folding only hides section content — it never hides the name, path, save, copy or other global buttons. The arrow sits left of the title, which lines up with labels such as "Blueprint save path"; "Included facilities" shares its line with the facility count; toggling a fold keeps the current scroll position.
- **Blueprint inspector editing**: recipes, logistics items, belt hints, building tiers, blueprint width/height and the anchor can be edited; most changes take effect when the blueprint is saved. Facilities use the game's original icons; items, recipes and signals use the game's original sprites.
- **Blueprint Browser conveniences**: remembers its last folder; while pasting a blueprint string into an existing blueprint, hold Shift to keep the original description, icons and layout; blueprint files and folders can be dragged to move them (below).
- **Drag to move blueprints**: drag a blueprint file or folder onto a target folder or an address breadcrumb and release; name collisions are refused and a folder cannot be moved into its own descendant.
- **Drag-sort blueprint properties**: in the Blueprint Browser inspector, hover a property row and drag the zone at its right end to reorder properties (other rows shift in real time, auto-scroll near viewport edges). Browser only; the vanilla Save button writes the order, copy/paste panels stay vanilla. Merged from BpFieldDragSort — a legacy BFDS plugin still loaded at startup is taken over and disabled by BpToolOpt.
- **Third-person blueprint camera**: press `J` while in blueprint mode (rebindable from the vanilla Keys page) to switch between third-person and god view.
- **Axis lock and grid offset**: blueprint paste, construction and reform support `Ctrl+T` longitude lock, `Ctrl+G` latitude lock, and `Ctrl+B` to set a grid snap offset at the cursor; the state resets when blueprint paste closes (configurable).
- **Blueprint mirroring**: press `Shift+T` / `Shift+G` to mirror the current blueprint preview along longitude / latitude.
- **Blueprints on gas giants**: blueprints can be placed on gas and ice giants when all of their buildings are `BuildInGas`; otherwise a notice explains the refusal.
- **Locked recipes**: assemblers and labs may keep not-yet-unlocked recipes; they stay idle until unlocked.
- **Drag remove**: in dismantle mode press `F3` to switch to drag remove; optionally excludes stations and records the removal for undo.
- **Factory undo / redo**: `Ctrl+Z` / `Shift+Z` undo and redo building, dismantling, upgrading and blueprint paste; the history size, station exclusion and leave-planet notice are configurable.
- **Key-hint panel**: a collapsible shortcut list in the blueprint inspector. When DSPCore is installed, all shortcuts above are registered with DSPCore and rebindable.
- **Settings**: every option is an ordinary BepInEx `TTenYX.DSP.BpToolOpt.cfg` entry; when DSPCore is installed it is also hosted on DSPCore's in-game Mod Settings page. Clicking Apply applies fold states and panel toggles immediately, without restarting.
- **Data compatibility**: reads and writes BlueprintTweaks v4 tails and appends a versioned, length-prefixed CRC32 integrity block. Existing anchors, foundation palettes and custom TLVs are preserved where they can be read; a damaged BpToolOpt block is ignored without damaging the blueprint.
- **BlueprintTweaks takeover**: when BlueprintTweaks (BPT) is loaded, BpToolOpt takes over its blueprint features — before installing its own patches it removes all of BPT's Harmony patches (74 in the tested build) and disables BPT's plugin component, so only BpToolOpt's blueprint features are active for the session; a notice is shown on the game main menu. This version is single-player only; when the Nebula multiplayer mod is loaded it enters a safe mode and disables blueprint/world/save-editing features.

## Boundaries

- `forcePaste` and automatic foundation filling remain out of scope per the design grilling.
- The heavy features decide whether to attach their patches at startup; restart the game after changing those switches. Light options such as folds and panels take effect immediately.
- The heavy-feature adapters were rewritten after studying BlueprintTweaks' MIT source. See `THIRD_PARTY_NOTICES.md` for attribution and licence.

## Dependencies

- BepInEx 5.4.17 (required)
- DSPCore 0.2.0+ (optional; requires `ModKind.Standard`, `OptionsSection(...).ShowInSettings()` and `BindExisting`)

Without DSPCore (or with a mismatched build), folding and cfg options still work; the DSPCore settings page and key-binding integration are skipped with a warning.

## Acknowledgements

Thanks to kremnev8 and the BlueprintTweaks contributors. BlueprintTweaks' MIT-licensed code and in-game behaviour were used as a reference, and several heavy-feature adapters were ported from that source. BpToolOpt uses its own GUID, configuration and UI.

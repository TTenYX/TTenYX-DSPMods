# BpToolOpt 无 DSPCore 热键本地回退与全选包含未建建筑：设计计划

状态：**G1–G5 已全部拍板，15 行静态预览已获用户认可，产品代码与测试探针实现完成，离线验收通过（Release 0 警告 0 错误、离线 232 PASS / 0 FAIL）；隔离实机验收与 R2 TEST 导入由静默编排器在 DSPGAME 自然退出后自动执行（绝不主动关闭用户游戏），结果自动回填至《验收记录-0.1.2-热键回退与全选未建建筑-20261231.md》**。

静态预览图：[快捷键说明-本地回退与补全-预览](<previews/快捷键说明-本地回退与补全-预览.png>)（生成脚本 `tools/preview_hotkey_fallback_hints.py`；游戏外静态渲染、非 Unity／游戏内渲染；A=DSPCore 全接管、B=无 DSPCore 默认回退键、C=无 DSPCore 示例改键含长组合缩字、D=English 部分接管混合与英文折行/页脚宽度验证）。包含用户两条连续指令：①「给无回退的热键补本地轮询（仿照现有 Ctrl+H/Ctrl+O 写法，支持 cfg 改键或固定键）」；②「再新增一个配置项，默认开启，蓝图全选允许选中未建造的建筑（白模绿模）」。

## 编号硬红线（草案，随 grill 拍板收紧）

1. **R1 零双触发**：DSPCore 已成功注册某键时，该键绝不走本地轮询；只有该键在 DSPCore 侧未成功注册时才启用该键的本地轮询。判定粒度必须是**逐键**（14 个键各自独立的注册成功标记），不能用「DSPCore 是否加载」或「批设键是否注册成功」一刀切。可改写断言：对每个键 `i`，任意帧 `LocalTriggered[i] && DspCoreRegistered[i] == false`。
2. **R2 不打断打字、菜单演示、过场与未运行状态**：本地轮询的全局门控至少对齐 DSPCore `IsGameplayInputAllowed()`：`VFInput.inputing` 或当前 EventSystem 焦点在激活且聚焦的 `InputField`、菜单演示、战斗过场、`DSPGame.LoadDemoIndex != 0`、`!GameMain.isRunning` 或 `GameMain.data == null` 时，所有本地回退键一律不触发。
3. **R3 保留各功能自身守卫，不扩大破坏面**：全选继续允许普通 HUD 悬停（不能一刀切禁 `VFInput.onGUI`）；`Ctrl+X` 选区删除、`Ctrl+H` 批设自身的 `onGUI`/弹窗/UXA 冲突/确认框守卫保持原样；批量删除、撤销、全选、镜像、视角等功能本身的 cfg 开关与 `WorldEditsAllowed`（无 Nebula）门控不变。
4. **R4 配置坏值不崩、不静默丢功能**：若支持 cfg 改键，非法/无法解析的键值必须回退到该键默认键并打一次 `LogWarning`（每个不同坏值只警告一次），绝不让异常逃逸出 `Update`，也不静默变成「永不触发」。
5. **R5 白/绿模开关默认开启且确定可控**（G3 已按用户选择修订）：新增配置项 `BlueprintSelectAllIncludeUnbuilt` 默认 `true`；开启时蓝图全选包含全部有效预建（白模 `itemRequired>0`、绿模 `itemRequired==0` 以及 `isDestroyed` 残骸重建预建——与当前默认行为完全一致），关闭时只选已建实体（装饰/植被仍按装饰总开关既有规则）。绝不把已回收槽位（`prebuildPool[i].id != i`）写进选区。
6. **R6 既有路径与存档零意外改动**：DSPCore 已加载且 14 键全部注册成功时，产品行为与当前版本完全一致（除了新开关的显式语义和经确认的提示文案）；快速蓝图库随档保存（`.dspcore`）机制不改动；不改 Nebula 隔离边界。
7. **R7 验证闭环**：Release `-t:Rebuild` 0 警告 0 错误；离线纯逻辑断言全绿；隔离 1600×900 静音小窗口实测覆盖「完全不装 DSPCore」和「DSPCore 正常安装（验证本地轮询不双触发）」两种场景，以及全选白模/绿模/关闭态矩阵；前后存档与配置清单哈希不变、临时探针清理干净；通过后打完整包直写导入 R2 TEST，未明确要求前绝不上传。
8. **R8 DSPCore 类型零接触隔离（新发现的运行时红线）**：所有本地回退逻辑放在**完全不 `using DSPCore`、字段/方法签名/IL 不引用任何 DSPCore 类型**的独立类中。对 `DspCoreBridge` 的读取只允许纯 `bool`/`bool[]` 成员（安全内联），绝不直接调用方法体含 `KeyBindHandle` 等 DSPCore 类型操作的 `NoInlining` 方法（例如现有 `PollPlantRotationKey` 内含 `as KeyBindHandle`，无 DSPCore 时若被调用可能在 JIT 解析局部变量类型时抛 `FileNotFoundException` 并被 `PlantRotationFeature` catch 每帧刷 `LogWarning`）。必须先判 `KeyRegistered[11] == true`（纯 bool）才进入 DSPCore handle 轮询分支；`KeyRegistered[11] == false` 时完全走本地 `pressed`/`held` 计算。

## 已核实事实（只读取证，2026-12-31）

### A. 热键注册与 DSPCore 分发语义（已核对真机 DLL IL）

1. **14 个 DSPCore 键与默认键**（`src/Core/DspCoreBridge.cs:107-173`）：
   - `bptoolopt.camera` = `J` → `CameraFeature.Toggle`
   - `bptoolopt.axis.longitude` = `Ctrl+T` → `AxisGridFeature.ToggleLongitude`
   - `bptoolopt.axis.latitude` = `Ctrl+G` → `AxisGridFeature.ToggleLatitude`
   - `bptoolopt.grid.offset` = `Ctrl+B` → `AxisGridFeature.ToggleGridOffset`
   - `bptoolopt.mirror.longitude` = `Shift+T` → `MirrorFeature.ToggleLongitude`
   - `bptoolopt.mirror.latitude` = `Shift+G` → `MirrorFeature.ToggleLatitude`
   - `bptoolopt.undo` = `Ctrl+Z` → `UndoRedoFeature.Undo`
   - `bptoolopt.redo` = `Shift+Z` → `UndoRedoFeature.Redo`
   - `bptoolopt.dragremove` = `F3` → `DragRemoveFeature.Toggle`
   - `bptoolopt.blueprint.dismantle` = `Ctrl+X` → `BlueprintSelectionDismantleFeature.Trigger`
   - `bptoolopt.blueprint.selectall` = `Alt+A` → `BlueprintSelectAllFeature.Trigger`
   - `bptoolopt.plant.rotate90` = `Alt+R` → 无 callback，返回 `KeyBindHandle` 存入 `_plantRotationKeyHandle`，由 `PlantRotationFeature` 轮询 `WasPressed` / `IsPressed`
   - `bptoolopt.blueprint.batchsettings` = `Ctrl+H` → `BlueprintBatchSettingsFeature.Trigger`（设 `BatchSettingsKeyRegistered = true`）
   - `bptoolopt.blueprint.quick` = `Ctrl+O` → `QuickBlueprintFeature.Toggle`（设 `QuickKeyRegistered = true`；`WorldEditsAllowed` 为 false 时不注册）
   - 全部 `ConflictGroup = 2052`（`0x800` 键盘标志 + 组掩码位 `4`）、`CanOverride = true`、`Action = CoreKeyAction.Press`。
2. **部分注册风险（新发现的硬坑）**：`TryRegisterKeyBinds` 把 14 次 `mod.BindKey` 写在一个顺序执行的方法里，只有批设、快速库和 `plant.rotate90` 留了状态，其余 11 键没有注册成功标记。如果第 5 次 `BindKey` 抛异常，前 4 个键已在 DSPCore 生效、后 9 个未注册，整个方法被外层 catch 吞掉。若本地回退只看「DSPCore 是否加载」或粗粒度标志，前 4 个键会同帧触发两次。→ 实现时必须给每个键独立 `try/catch` 和独立 `Registered` 标志（`plant.rotate90` 以句柄非空或独立标志判定），本地回退逐键判断 `!Registered[i]`。
3. **DSPCore 全局门控**（`KeyBindRuntime.cs:354-362`、`:171-178`，`DSPCorePlugin.cs:129-136` 在 `Update` 调 `KeyBindRuntime.Update()`）：
   - `IsGameplayInputAllowed()` = `!UiInputField.HasInputFocus() && !DSPGame.IsMenuDemo && !DSPGame.IsCombatCutscene && DSPGame.LoadDemoIndex == 0 && GameMain.isRunning && GameMain.data != null`。
   - `UiInputField.HasInputFocus()` = `VFInput.inputing` 或 `EventSystem.current.currentSelectedGameObject` 上的 `UnityEngine.UI.InputField` 满足 `isActiveAndEnabled && isFocused`。
   - 全局门控**不查** `isPaused`、`VFInput.onGUI`、`inFullscreenGUI`；这些由各 Feature 自身入口决定（与 DSPCore 下行为一致）。
4. **DSPCore 修饰键匹配语义（纠正此前口头猜测，已用 ilspycmd 核对真机 `DSPCore.dll` 与 `Assembly-CSharp.dll`）**：
   - `TryParseCombineKey`（:711-753）解析 `Ctrl`/`Control`、`Alt`、`Shift`（忽略大小写）+ 主键 `Enum.TryParse<KeyCode>(ignoreCase: true)`，调用 `new CombineKey(keyCode, modifiers /* byte */, action, false)`。
   - `CombineKey` 构造函数参数为 `byte _modifier`，内部 `modifierExact = _modifier < 8` —— **传入 byte 时恒为 `true`**！所以 DSPCore 对 BpToolOpt 的热键是**精确修饰键匹配**：`ModifierMatches` 走 `currentModifiers == requiredModifiers`（`currentModifiers` 为左/右 Shift=1、Ctrl=2、Alt=4 合并位掩码，`requiredModifiers = modifier | ownBit`）。按 `Ctrl+Shift+T` **不会**触发 DSPCore 下的 `Ctrl+T`。
   - `Press` 动作为主键 `Input.GetKeyDown(mainKey)`（非 `keyCode==0` 修饰键单绑时），按住 `W` 等其它非修饰键不影响触发。
5. **BepInEx `KeyboardShortcut` 三大坑（已用 ilspycmd 核对 `BepInEx.dll`）**：
   - **坑 1（致命）**：`IsDown()`/`IsPressed()` 内部 `ModifierKeyTest()` 的 `_modifierBlockKeyCodes` 排除了鼠标键 323–329 与 `None`，**包含其余所有键盘键**（含 `W/A/S/D/Space` 等）。因此只要玩家按住任意其它键（例如按着 `W` 飞行移动时按 `Ctrl+Z` 或 `Alt+A`），`KeyboardShortcut.IsDown()` 一律返回 false！不能直接拿 `KeyboardShortcut.IsDown()` 做游戏内热键轮询。
   - **坑 2**：`Deserialize` 按空格/`+`/`,`/`;`/`|` 分割后调 `Enum.Parse(typeof(KeyCode), token)`（默认区分大小写、不识别简写 `Ctrl`/`Alt`/`Shift`）。写 `Ctrl+H` 解析失败返回 `KeyboardShortcut.Empty`（只打一条 BepInEx Error 日志，`MainKey == None` → 永久不触发）。
   - **坑 3**：主键顺序敏感——`MainKey` 取 `_allKeys[0]`，`Serialize()` 输出 `"H + LeftControl"`（主键在前）；若玩家在 cfg 写 `"LeftControl + H"`，主键会变成 `LeftControl`。且 `LeftControl` 只认左 Ctrl（右 Ctrl 不触发），与 DSPCore 左右 Ctrl 等效不同。
   - **结论候选**：若支持 cfg 改键，推荐 `ConfigEntry<string>` 存 `"Ctrl+H"` / `"Alt+R"` / `"F3"` 风格字符串，自写解析（`Ctrl`/`Control`/`LeftControl`/`RightControl` 等映射到修饰位掩码，主键 `Enum.TryParse<KeyCode>` 忽略大小写，非法回退默认 + 每值一次 Warning），轮询按 DSPCore 的 `Input.GetKeyDown`/`GetKey` + 精确修饰位掩码匹配（左右修饰键等效、不拦其它非修饰键同时按住），与 DSPCore 路径行为完全等价。

### B. 各功能入口自身守卫（决定本地轮询不能一刀切）

| 动作 | 默认键 | 入口自身守卫要点 | 对本地统一门控的要求 |
|---|---|---|---|
| 视角切换 `CameraFeature.Toggle` | `J` | `CameraToggle.Value && WorldEditsAllowed`；不查 `inputing`/`isPaused` | 必须靠 R2 全局门控挡掉打字/过场/演示；暂停时是否允许与 DSPCore 一致（DSPCore 不拦暂停） |
| 经/纬锁 `AxisGridFeature.Toggle*` | `Ctrl+T` / `Ctrl+G` | `WorldEditsAllowed && AxisLock.Value`；`TryGetGroundPos` 查 `activeTool != null && !VFInput.onGUI && VFInput.inScreen` | R2 + 自身守卫即可（与 DSPCore 一致） |
| 网格偏移 `ToggleGridOffset` | `Ctrl+B` | `WorldEditsAllowed && GridControl.Value`；`TryGetGroundPos` 同上 | 同上 |
| 镜像 `MirrorFeature.Toggle*` | `Shift+T` / `Shift+G` | `WorldEditsAllowed && MirrorBlueprints.Value` 且非装饰蓝图拒绝；自身不查 `inputing`/`blueprintMode` | 必须靠 R2 全局门控挡掉打字/过场 |
| 撤销/重做 `UndoRedoFeature` | `Ctrl+Z` / `Shift+Z` | `WorldEditsAllowed && FactoryUndo.Value` 且 `localPlanet.factory != null`；`RunHistoryStep` 查历史栈 | 必须靠 R2 全局门控挡掉打字/过场 |
| 框选拆除 `DragRemoveFeature.Toggle` | `F3` | `WorldEditsAllowed && DragRemove.Value && buildMenu.isDismantleMode`；翻转 `cursorType` 2↔0 | R2 + 自身守卫 |
| 选区删除 `BlueprintSelectionDismantleFeature.Trigger` | `Ctrl+X` | 复制工具激活且 `Copy` 模式、`!VFInput.inputing && !VFInput.onGUI`、无 `TopMessage`、`WorldEditsAllowed`、非撤销回放、UXA 冲突让权、容量确认 | R2 + 保留其自身 `onGUI` 拒绝（与 DSPCore 下一致） |
| 全选 `BlueprintSelectAllFeature.Trigger` | `Alt+A` | 禁 `inputing`、全屏/战斗/截图界面、暂停/未运行/演示/过场、`TopMessage`/批设窗、撤销回放、拖框中；**故意允许普通 HUD 悬停 `onGUI=true`** | R2 不得加 `onGUI` 全局拦截（DSPCore 全局门控本来也不查 `onGUI`） |
| 手植 90° `PlantRotationFeature` | `Alt+R` | `PlantRotationStep.Value`、手植预览非空且类型为植被/矿脉；消费 `pressed`（首帧步进 90°，按帧去重）与 `held`（按住保持 90° 网格锁定 yaw） | 本地需提供 `pressed`（`GetKeyDown` + 精确修饰）与 `held`（`GetKey` + 精确修饰）两个量，并同样过 R2 全局门控；不能直接只在 `BpToolOptPlugin.Update` 调一次 `Toggle` |
| 批设 `BlueprintBatchSettingsFeature.Trigger` | `Ctrl+H` | `BatchEngine.Enabled`、运行中、非菜单演示、`!inputing`、无 `TopMessage`、非 `onGUI`、非回放、圈选完成且有选中项、AUX 冲突让权 | 现有 `Tick` 里的 `Ctrl+H` 本地回退（:93）目前只查修饰键 + `GetKeyDown(H)`（靠 `Trigger` 内部守卫），统一进 R2 门控后与 DSPCore 更一致 |
| 快速库 `QuickBlueprintFeature.Toggle` | `Ctrl+O` | `CanShow()`、`!VFInput.inputing`、弹窗守卫（`Tick` :93 现有回退只查 `BatchSettings`/`QuickKeyRegistered`） | 现有 `Ctrl+O` 回退也检查 `VFInput.inputing` 在 `Toggle` 内部，统一纳入同一逐键本地调度 |

### C. 无 DSPCore 时与原版按键冲突（已核对 `KeyConfig` 资产 109 项与 `VFInput`/`UIGame`）

1. **DSPCore 本身不屏蔽原版默认键**：BpToolOpt 的键在 DSPCore 里分配 `id >= 256` 追加进 `builtinKeys`，未在设置页重绑时 `overrideKeys[id]` 保持 `IsNull`（`RestoreRegisteredKeys` 只还原 `keybinds.dat` 里玩家覆盖过的项），回调由 `KeyBindRuntime.Update` 直接调。因此「本地轮询与 DSPCore 路径在按键触发层等价」意味着**本地回退也不需要额外写 Harmony 补丁去吞原版按键**（保持与有 DSPCore 时一致，避免无 DSPCore 时行为反而不同）。
2. **默认键中只有两个与原版默认动作重叠（且这两个在装了 DSPCore 时也重叠）**：
   - `Ctrl+T`：原版 `VFInput._toggleConstructionDrones`（`VFInput.cs:794-797`，条件 `control && !shift && !alt`）在 `UIGame.cs:1630-1637`（`!inputing && !inZScreen && !inFullscreenGUI && flag`）触发「启用/停用建设无人机」并弹提示。**有 DSPCore 时按 `Ctrl+T` 也会同时开关建设无人机和经度锁**（既有事实）。用户若介意，装了 DSPCore 可改 BpToolOpt 键（或改原版键——但原版 109 `canOverride=0` 不可改），无 DSPCore 时若回退支持 cfg 改键则可通过 cfg 把经度锁改成别的键避开。
   - `J`：原版 `_creativeModeKey`（`noModifier` + `!inFullscreenGUI && !inScreenshotMode && !inputing`）在本构建的消费者只有沙盒创造工具的 `EscLogic`（`CreativeTool_Anchor.cs:224`、`CreativeTool_VPart.cs:290`，在创造工具激活时按 J 退出工具/取消；`PlayerAction_Creative.DetermineActive` 恒 `false`）。普通建造场景基本无影响。
   - 其余默认键：`Ctrl+O`（原版 `O` 开蓝图库要求 `noModifier`）、`Ctrl+H`（原版 `H` 详情要求 `noModifier`）、`Ctrl+G`（原版 `G` 指引要求 `noModifier`）、`Ctrl+B`（`B` 进建造模式要求 `noModifier`；护盾爆发 `mechaShieldBurst` 的 `B` 长按不查修饰键，按住 `Ctrl+B` 会蓄盾，与 DSPCore 下相同）、`Ctrl+Z`/`Shift+Z`（`Z` 战斗模式要求 `noModifier`）、`Ctrl+X`（`X` 拆除要求 `noModifier`）、`Shift+T`（`T` 科技树要求 `noModifier`）、`Shift+G`（同 `G`）、`F3`（原版默认键表未分配 F3，仅 `UIKeyEntry` 允许玩家自绑 F3）均无新增默认冲突。
   - 修饰键自身附带效果（按住 Ctrl 开启矩形拖拽/禁吸附、按住 Shift 切换网格吸附状态/禁吸附、点按 Alt 机甲略降、Alt+A 机甲略左移）属于 DSP 原版对修饰键的固有处理，在 DSPCore 下同样存在，本地回退不新增、也不额外消除。
3. **本地回退键之间的重复绑定**：若用户 cfg 改键后把两个动作设成同一个组合键，同帧两个回调都会跑（例如 `Ctrl+Z` 同时绑撤销和视角）。候选处理：检测到「多个启用的本地回退键解析结果完全相同」时只警告日志提示（保持最小复杂度，同 DSPCore 回调循环风格），或在本地调度里按固定优先级只触发第一个。列入 grill 拍板。
4. **与 UXAssist 的关系**：全选桥（`BeforeUxaSelectAll`）在 `BlueprintSelectAll && DecorationGate.Active` 时接管 UXA 的 `SelectAllBuildingsInBlueprintCopy` 动作；若用户把 BpToolOpt 本地全选键设成 UXA 全选键，`SelectAll` 内已有同帧去重（`_lastCompletedFrame` + 同一 `blueprintClipboard` 引用检查，`BlueprintSelectAllFeature.cs:53-55`）。

### D. 快捷键说明 UI 现状与关联文档边界

- `src/UI/InspectorView.Panels.cs:48-75`：`KeyHintRowsZh`/`KeyHintRowsEn` 写死默认键字符串（J、Ctrl+T/G/B、Shift+T/G、Ctrl+Z、Shift+Z、F3、Ctrl+X、Alt+A、Alt+R 等，**不含 `Ctrl+H` 与 `Ctrl+O`**）。`BuildKeyHintRows`（:231-257）只在构建时创建一次 Text；`RefreshKeyHintsPanel`（:925-932）只切显隐不更新文字。
- 页脚（:253-255）写死「以上快捷键可在 DSPCore 按键页重绑。 / Rebind these keys on the DSPCore key page.」——无 DSPCore 时这句话不成立。
- 与既有文档关系：
  - 主计划 `Q10`（`计划书.md:39`）当年定的是「热键全部走 DSPCore 按键页、改键即时生效、**不把热键塞进 cfg 输入框**」。本次用户明确要求「支持 cfg 改键或固定键」，若选 cfg 改键，是对 **DSPCore 不可用（或对应单键未注册）降级场景** 对 Q10 的显式补充，不推翻「有 DSPCore 时走 DSPCore 按键页」。
  - 《快捷键实时修改-设计计划.md》（同目录）处理的是**装了 DSPCore 时**原版按键页重绑后提示文字如何跟随 DSPCore 当前键（其 G1「应用生效 vs 按下生效」仍待确认）。本次若只改「无 DSPCore 时的提示键位与页脚文案」，需划清边界不抢做那份计划的 DSPCore 实时改键重构，或经用户同意一并定义双来源提示。
- 凡改动可见 UI 文字/行，按长期规则**先出游戏外静态 PNG 预览（注明「非 Unity／游戏内渲染」）给用户认可后再写实现**。

### E. 全选包含未建建筑（白模/绿模）取证

1. **现状其实已经选了全部预建，但没分开关、也没排除残骸**：`BlueprintSelectAllFeature.SelectAll`（`src/Features/BlueprintSelectAllFeature.cs:64-71`）当前把 `entityPool` 全部 `id == i` 加正号，并把 `prebuildPool` 全部 `id == i` 以 `-i` 加入 `selectedObjIds`，再调 `DecorationRuntime.SelectAllCopyableVegetation()` → `tool.RefreshBlueprintData()` → `tool.DeterminePreviews()`。没有配置项控制是否包含未建预建，也没有过滤 `isDestroyed`。
2. **白模、绿模与残骸的精确定义（原版源码实证）**：
   - 白模（未供料）：`prebuild.itemRequired > 0`（还需运送建造材料；`PlanetFactory.DeterminePrebuildWarning` 对 `itemRequired > 0` 挂白模警告，`ConstructionSystem.cs:998` 对 `itemRequired > 0` 不执行建造）。
   - 绿模（已供料待建造）：`prebuild.itemRequired == 0`（材料已到位，`ConstructionSystem.cs:994-1005` 满足 `itemRequired == 0` 且 `!isDestroyed` 才执行 `Build`）。
   - 残骸重建预建（**不是玩家新摆的白/绿模**）：`prebuild.isDestroyed == true` 且带 `ruinId`（`PlanetFactory.cs:5321-5333`、`:5469-5478` 建筑被摧毁后生成，`itemRequired` 也置 1，但 `isDestroyed` 单独标记）。原版正常施工 `ConstructionSystem.cs:994` 和快速建造 `:1047` **都跳过 `isDestroyed`**。当前 `SelectAll` 会把这类残骸预建也选进去。
3. **原版蓝图生成链路原生支持负号预建 ID（不需要自写生成器）**：
   - `GetBoundingRange`（`BlueprintUtils.cs:514`）与 `DetermineDivideLine` 对负 ID 取 `prebuildPool[-id]`。
   - `BuildTool_BlueprintCopy.GenerateBlueprintData`（:1376-1403）的 `CheckInserterDataLegal`（:1759-1827）调 `GetPrefabDesc`/`GetObjectPose`/`ReadObjectConn`，三者都支持负 ID（`ReadObjectConn` 负号分支读 `prebuildConnPool`，`PlanetFactory.cs:2695-2714`）。
   - `BlueprintUtils.GenerateBlueprintData`（`BlueprintUtils.cs:990-1378`）对 `num9 < 0` 有专门分支（:1069-1078 取 `pos2`/`rot`/`rot2`/`protoId`/`modelIndex`/`colliderId`/`tilt`）；分拣器/传送带连接用 `_tmp_building_dict`（键含负号，:1030）查 `inputObj`/`outputObj` 并支持负号连接（:1155-1195）；皮带预建朝向走原版 `PostRefreshPrebuildDisplay` + collider `q`（:1173-1180），`colliderId` 在 `AddPrebuildDataWithComponents` 里由 `physics.AddColliderData` 正常分配。
   - 参数经 `BuildingParameters.CopyFromFactoryObject` 预建分支（`BuildingParameters.cs:1410-1530`）读取 `protoId`/`modelIndex`/`recipeId`/`filterId`/`content`/`parameters`（分拣器/分流器/储罐等按各自分支读取）。
   - `BlueprintData.CheckBuildingData`（`BlueprintData.cs:420-461`）只按 `index == i` 压缩数组，不按预建过滤。装饰合并补丁 `AfterGenerateBlueprintData` 只在 `AppendSelectedOrAreaVeges` 追加装饰，不删建筑条目。
   - 因此改动点非常干净：只在 `SelectAll` 组装 `selectedObjIds` 的预建循环里按新开关（和是否排除 `isDestroyed`）过滤即可，不动原版生成函数。
4. **UXA 全选桥**：`BeforeUxaSelectAll`（:111-116）在 `Enabled && DecorationGate.Active && TryGetCopy` 时调同一个 `SelectAll`。若开关写在 `SelectAll` 内，BpToolOpt `Alt+A` 与 UXA 全选动作（被桥接管时）自动共享同一开关行为；桥未接管时 UXA 走自己的原方法（其原方法也扫 `entityPool` + `prebuildPool`，见 `LiveProbePlugin.cs:3417-3419` 断言 UXA 原生全选 `selectedObjIds.Count == expBuildings`），不受本开关影响。
5. **新配置项落地方式**：
   - 建议 `ModConfig.AddBool(SectionEditor, "BlueprintSelectAllIncludeUnbuilt", true, 141, ...)`（`SectionEditor` 当前最大 Order 为 140；`BlueprintSelectAll` 在 134）。`AddBool` 自动加入 `ModConfig.All` 并生成中英并列 cfg 说明。
   - `ModConfig.All.Count` 由 41 变 42；`DspCoreBridge.TryRegisterOptions`（:222-249）对 `SectionEditor` 的 `bool` 项自动 `BindExisting` 到 DSPCore 设置页（Order 141），启动日志自动打印 42。凡断言 41 项配置的测试同步改为 42。
   - `BlueprintSelectAll`（Order 134）说明文案里「全部建筑、预建」建议补充指向新开关（仅改 cfg 说明文字，不改 UI 布局）。
   - 开关本身属于 `Editor` 页既有布尔配置，DSPCore 设置页会自动多出这一行——按既有设置页改动惯例确认是否需要额外预览（它是原生设置页条目、无自定义布局，出静态预览或直接以 DSPCore 标准开关行样式出预览由 grill 确认）。
6. **既有测试触点（必须先审旧预期再改，不为了绿而改绿）**：
   - `tests/LiveProbe/LiveProbePlugin.cs:3382-3403`：`expBuildings` 目前把 `id == i` 的全部 prebuild 都计入，断言默认 `Alt+A` 后 `selectedObjIds.Count == expBuildings` 且 `bpCount == expBuildings + expVeg`；`:3417-3419` 断言 BpToolOpt 全选关闭后 UXA 原生全选仍得 `expBuildings`（UXA 原方法行为不受新开关影响，该断言在排除 `isDestroyed` 时需区分「BpToolOpt 期望数」与「UXA 原生期望数」）。
   - `tests/LiveProbe/LiveProbePlugin.SelectAll.cs:20-21`：纯装饰输入测试明确要求夹具里没有任何建筑/预建（`hasBuildings` 为真直接抛异常），不受预建过滤逻辑影响。
   - 离线工程：`tests/BpToolOpt.Tests.csproj`（`Program.cs`，当前基线 155 PASS）。
   - 新增真机矩阵建议：构造同屏「已建实体 + 正常白模（`itemRequired > 0`）+ 正常绿模（`itemRequired == 0`）+ 残骸重建预建（`isDestroyed = true`，若决定排除）」四类对象，分别在新开关 `true` / `false` 下断言 `selectedObjIds` 数量与正负号集合、序列化 `blueprintClipboard` 往返后的 `buildings` 条目数与 `itemId` 分布、分拣器/传送带连接不丢、关闭态只含已建实体。

## grill 拷问修订

| 轮 | 问题 | 决定/修正 | 状态 |
|---|---|---|---|
| 预检 | 落盘前只读核验发现的四个方案陷阱：① `KeyboardShortcut.IsDown()` 在按住任意其它键（如 W 移动）时不触发，且 `Deserialize` 不认 `Ctrl`、失败静默变 `Empty`；② DSPCore 实际是精确修饰键匹配（`modifierExact` 恒 true），非旧摘要猜测的非精确匹配；③ 14 键顺序注册无逐键标记，部分失败时粗粒度回退会双触发；④ `SelectAll` 现状已含全部预建（含 `isDestroyed` 残骸重建预建），新开关真正要定的是「默认开含正常白/绿、关闭只选已建」以及残骸预建边界 | 已写入 R1–R6 草案与已核实事实：逐键注册标记；自写 DSPCore 语义匹配（若用 cfg 字符串则自解析）；`KeyboardShortcut.IsDown()` 禁入热路径；全选过滤点定在 `SelectAll` 预建组装处 | 事实已核实（相关取舍随下方逐题确认） |
| G1 | 本地回退的改键配置范围与 DSPCore 优先级：14 键统一进新 cfg 节（含现有 Ctrl+H/Ctrl+O）？只给 12 个新键配 cfg？还是 14 键全固定键不配 cfg？ | **用户选定：全部 14 键支持 cfg 改键**。新建独立 `Hotkeys` cfg 节统一管理全部 14 个本地回退键（含现有 `Ctrl+H`/`Ctrl+O`，默认值不变），不加入 `ModConfig.All`、不进 DSPCore 设置页；仅在 DSPCore 对应单键未成功注册时本地轮询生效（逐键判定，绝不双触发）。作为对主计划 Q10「热键不进 cfg」在无 DSPCore 降级场景的显式补充，有 DSPCore 时仍以原版「设置→控制」按键页为权威。 | 已决定 |
| G2 | cfg 键值的类型与书写格式：用直观的 `ConfigEntry<string>`（写 `Ctrl+H`，自解析自匹配，非法回退默认）还是 `ConfigEntry<KeyboardShortcut>`（Configuration Manager 可录键，但 cfg 文本格式与左右键语义有坑）？ | **用户选定：`ConfigEntry<string>` 存 `Ctrl+H` 风格**。配套细则：① `Hotkeys` 节 14 个独立键名，`File.Bind` 直接绑定（不进 `ModConfig.All`、不上 DSPCore 设置页），cfg 说明中英并列；默认值与现 DSPCore 默认一致（`J`、`Ctrl+T`、`Ctrl+G`、`Ctrl+B`、`Shift+T`、`Shift+G`、`Ctrl+Z`、`Shift+Z`、`F3`、`Ctrl+X`、`Alt+A`、`Alt+R`、`Ctrl+H`、`Ctrl+O`）。② 解析：修饰词 `Ctrl`/`Control`、`Shift`、`Alt`（忽略大小写，并兼容 `Left/RightControl`、`Left/RightShift`、`Left/RightAlt` 写法统一并入对应修饰位，文档注明左右修饰键等效）+ 主键 `Enum.TryParse<KeyCode>(ignoreCase: true)`；主键限定键盘非修饰按键（排除 `None`、左右 Shift/Ctrl/Alt 修饰键自身与鼠标键，防单按修饰键或鼠标点击误触发世界操作）。③ 匹配严格对齐 DSPCore：修饰位掩码精确相等（`currentModifiers == modifierMask`，不按额外 Shift/Alt），非修饰键（如按住 W）不拦；`Press` 用 `Input.GetKeyDown(mainKey)`；手植 90° 额外提供 `held = Input.GetKey(mainKey)` + 同样精确修饰匹配。④ 性能与热更：缓存 14 项已解析结构，监听 `ConfigFile.SettingChanged` 或 `entry.SettingChanged` 仅在值变化时重解析，每帧轮询零字符串分配；Configuration Manager 改值即时生效，手改磁盘 cfg 按 Q6 重启生效。⑤ 容错：解析失败在内存中回退该键默认键运行，不改写玩家 cfg 原文，按「键名+坏值字符串」去重只打一次 `LogWarning`。 | 已决定 |
| G3 | 全选新开关的包含范围与作用入口：`isDestroyed` 残骸重建预建是否排除？关闭态是否只留已建？是否同步作用于 UXAssist 全选桥？ | **用户选定：残骸也一起选，UXA 桥同步**。具体语义：① 开关 `BlueprintSelectAllIncludeUnbuilt`（`SectionEditor`，Order `141`，`AddBool` 默认 `true`，中英并列说明）开启（默认）＝已建实体＋全部 `id==i` 预建（白模、绿模、`isDestroyed` 残骸重建预建全含，**与当前线上/候选默认行为完全一致**）＋既有可复制装饰/植被；关闭＝只选已建实体＋既有可复制装饰/植被（所有 `prebuildPool` 预建一律不加入 `selectedObjIds`）。② 过滤写在 `SelectAll` 的预建循环处，`BeforeUxaSelectAll` 桥接管 UXA 全选时走同一 `SelectAll` 自动同步生效；桥未接管时 UXA 原生方法不变。③ cfg Tip 与 README 如实写明「开启含白模、绿模及残骸重建预建，关闭仅已建」，不隐瞒残骸项。④ 配置名与提示：`NameZh=蓝图全选包含未建造建筑（白模/绿模）`，`NameEn=Include unbuilt buildings (white/green prebuilds) in select all`；`BlueprintSelectAll`（Order 134）Tip 中「全部预建」补充「是否含预建由下方开关控制」之类简短指引。⑤ 既有测试 `LiveProbePlugin.cs:3399-3403` 默认开断言原样保留作回归基线（默认开结果与旧版一致）；另增关闭态与白/绿/残骸分类专项断言。 | 已决定 |
| G4 | 本地回退键之间 cfg 重复绑定同一组合键时的防护策略？ | **用户选定：只警告不拦截，全部按序执行**。理由与 DSPCore 自身行为一致（`KeyBindRuntime.Update` 按注册顺序对所有命中回调逐个执行、不做去重）。落地细则：① 本地回退执行顺序固定为 14 键声明顺序（与 `DspCoreBridge.TryRegisterKeyBinds` 注册顺序一致：camera, axis.longitude, axis.latitude, grid.offset, mirror.longitude, mirror.latitude, undo, redo, dragremove, blueprint.dismantle, blueprint.selectall, plant.rotate90, blueprint.batchsettings, blueprint.quick；`plant.rotate90` 仍由 `PlantRotationFeature` 轮询 `pressed`/`held` 消费，其余 13 键在该固定顺序中调度按下回调）。② 重复检测只针对「当前处于本地回退模式的键」（即 `!DspCoreKeyRegistered[i]` 的键之间，或与其余本地回退键解析后 `mainKey` 与 `modifierMask` 均相同的项），DSPCore 已接管键不参与本地重复警告。③ 警告按「解析后的组合键 + 冲突键集合签名」去重，每种冲突组合只打一次 `LogWarning`（列出冲突动作与组合键），绝不每帧刷日志；cfg 值变化重解析时重新计算冲突签名（不同签名可各打一次）。④ 暂停时各键行为严格对齐 DSPCore：只过 R2 全局门控 + 各入口自身守卫，不另加一刀切 `isPaused` 拦截。⑤ 现有 `BlueprintBatchSettingsFeature.Tick` 与 `QuickBlueprintFeature.Tick` 里写死的 Ctrl+H / Ctrl+O 本地 `Input.GetKeyDown` 回退收编进统一逐键本地调度器（改读 `Hotkeys` cfg 对应键、逐键 `!DspCoreKeyRegistered` 与 R2 全局门控），移除旧的重复裸写轮询，防两套逻辑并存。 | 已决定 |
| G5 | 检查器「快捷键说明」面板（13 行写死键位 + 写死 DSPCore 页脚）是否随本次同步适配当前回退键？ | **用户选定：同 A 并补 Ctrl+H / Ctrl+O 两行**。定稿细节见下方「定稿方案汇总 · 模块 C」：共 15 行（14 个热键行 + 固定 `Shift+左键` 行，原 12 个热键行相对顺序不变），`GroupGap` 改为 `row == 6 || row == 12` 使两条分隔线仍精确落在原分组边界（`Ctrl+Z` 前、`Alt+R` 前）；本地回退行键位标签显示当前生效 cfg 键（DSPCore 接管行保持默认标签，不抢做《快捷键实时修改》的 DSPCore 按键页联动）；页脚三态短句；先出游戏外静态预览图经用户认可后再写实现。 | 已决定（静态预览已出，待用户认可） |

---

## 定稿方案汇总（G1–G5 均已拍板，静态预览已认可，代码已实现）

### 模块 A：无 DSPCore（或单键未注册）时的 14 键本地回退

1. **14 键元数据表（顺序固定 = DSPCore 注册顺序 = G4 执行顺序）**：

| 索引 | DSPCore 键 ID | `[Hotkeys]` cfg 键名 | 默认键字符串 | 触发动作（仅本地回退时调用） | 检查器键位行 |
|---|---|---|---|---|---|
| 0 | `bptoolopt.camera` | `Camera` | `J` | `CameraFeature.Toggle` | 行 0 |
| 1 | `bptoolopt.axis.longitude` | `LockLongitude` | `Ctrl+T` | `AxisGridFeature.ToggleLongitude` | 行 1 |
| 2 | `bptoolopt.axis.latitude` | `LockLatitude` | `Ctrl+G` | `AxisGridFeature.ToggleLatitude` | 行 2 |
| 3 | `bptoolopt.grid.offset` | `GridOffset` | `Ctrl+B` | `AxisGridFeature.ToggleGridOffset` | 行 3 |
| 4 | `bptoolopt.mirror.longitude` | `MirrorLongitude` | `Shift+T` | `MirrorFeature.ToggleLongitude` | 行 4 |
| 5 | `bptoolopt.mirror.latitude` | `MirrorLatitude` | `Shift+G` | `MirrorFeature.ToggleLatitude` | 行 5 |
| 6 | `bptoolopt.undo` | `Undo` | `Ctrl+Z` | `UndoRedoFeature.Undo` | 行 6 |
| 7 | `bptoolopt.redo` | `Redo` | `Shift+Z` | `UndoRedoFeature.Redo` | 行 7 |
| 8 | `bptoolopt.dragremove` | `DragRemove` | `F3` | `DragRemoveFeature.Toggle` | 行 8 |
| 9 | `bptoolopt.blueprint.dismantle` | `DismantleSelected` | `Ctrl+X` | `BlueprintSelectionDismantleFeature.Trigger` | 行 9 |
| 10 | `bptoolopt.blueprint.selectall` | `SelectAll` | `Alt+A` | `BlueprintSelectAllFeature.Trigger` | 行 10 |
| 11 | `bptoolopt.plant.rotate90` | `PlantRotate90` | `Alt+R` | 不直接调回调；向 `PlantRotationFeature` 提供 `pressed` / `held` | 行 12 |
| 12 | `bptoolopt.blueprint.batchsettings` | `BatchSettings` | `Ctrl+H` | `BlueprintBatchSettingsFeature.Trigger` | 新行 11（紧跟 `Alt+A` 后） |
| 13 | `bptoolopt.blueprint.quick` | `QuickBlueprints` | `Ctrl+O` | `QuickBlueprintFeature.Toggle` | 新行 13（`Alt+R` 后、`Shift+左键` 前） |

2. **逐键注册标记与 DSPCore 侧改动（`DspCoreBridge.cs`）**：
   - 新增 `internal static readonly bool[] KeyRegistered = new bool[14]`（纯 bool 数组，无 DSPCore 类型，读取可安全内联）；保留现有 `BatchSettingsKeyRegistered => KeyRegistered[12]`、`QuickKeyRegistered => KeyRegistered[13]` 属性形式（或同步读写同一真源），`PollPlantRotationKey` 保持原有 handle 逻辑。
   - `TryRegisterKeyBinds` 改为**逐键独立 `try/catch`**：每个键自己的 `mod.BindKey(...)` 包一层 try/catch，只有未抛异常（且索引 11 拿到非空 handle、索引 13 满足 `RuntimeState.WorldEditsAllowed`）才置 `KeyRegistered[i] = true`；单键失败打一次 `LogWarning` 继续绑后续键（顺带修复「第 N 个键抛异常导致后面键全丢」的旧缺陷）。
   - 若 `TryRegister` 开头无 DSPCore（`Chainloader.PluginInfos` 无 GUID）或 `Bind(plugin)` 阶段失败（如旧版 DSPCore 无 `ModKind` 被降级），全部 `KeyRegistered` 保持 `false` → **14 个键全部自动走本地回退**（旧版 DSPCore 降级场景的 14 键也一并救活）。`QuickSaveRegistered`、设置页注册逻辑不动。
   - `DspCoreBridge.PollPlantRotationKey` 不被无 DSPCore 路径调用（R8）。
3. **纯逻辑层 `HotkeyPlan`（新文件，零 `Input`/`VFInput`/`DSPCore`/DSPCore 类型引用，只依赖 `System` 与 `UnityEngine.KeyCode`，可链接进离线 `BpToolOpt.Tests`）**：
   - `struct KeyCombo { KeyCode MainKey; int ModifierMask; string Display; }`：`Display` 为规范短格式（按 `Ctrl`、`Shift`、`Alt` 固定顺序拼接，如 `Ctrl+Shift+T`、`Alt+R`、`F3`；主键用 `KeyCode.ToString()`）。`Display` 同时供面板标签显示。
   - `TryParseCombo(string raw, out KeyCombo combo)`：
     - 非空检查；按 `'+'` 分割（`RemoveEmptyEntries`、逐项 trim）；把 token 分为修饰词（`ctrl`/`control`/`leftcontrol`/`rightcontrol`→位 2，`alt`/`leftalt`/`rightalt`→位 4，`shift`/`leftshift`/`rightshift`→位 1，均忽略大小写）与主键候选；**非修饰 token 必须恰好 1 个**（0 个或 ≥2 个均判非法，拒绝纯修饰键和歧义多主键）。
     - 主键 `Enum.TryParse<KeyCode>(token, true, out var key)`；校验 `key != KeyCode.None`、不属于左右 Shift/Ctrl/Alt 修饰键、不属于鼠标键（`(int)key` 在 323–329 范围，即 `Mouse0`–`Mouse6`）；其余键盘 `KeyCode` 允许。
   - 修饰位精确匹配：`ModifierMaskOf(KeyCode)`（`LeftShift/RightShift`→1，`LeftControl/RightControl`→2，`LeftAlt/RightAlt`→4，其余→0）；当前修饰位 `curMods` 由外层每帧采集一次传入纯函数；`Press` 判定条件 = `curMods == combo.ModifierMask && getKeyDown(combo.MainKey)`。
   - `EvaluateCallbacks(...)` 纯函数输入：当前帧各键 `getKeyDown` 命中结果（或抽象为输入快照接口/布尔数组）、`curMods` 匹配的索引集合、`keyRegistered[14]`、R2 全局门控布尔值；输出「本帧应按 0→13 顺序触发的回调索引列表」（不含索引 11；跳过 `keyRegistered[i] == true` 的键）。重复组合不去重（G4），但纯函数额外返回/供外部计算「当前处于本地回退模式键之间的重复组合签名集合」供一次性 Warning。
   - 全选预建过滤纯函数或过滤辅助（模块 B 的开关判断）也可一并离线单测。
4. **Unity 适配层 `LocalHotkeyFallback`（独立类，不 `using DSPCore`）**：
   - 绑定入口：`ModConfig.Bind(ConfigFile config)` 末尾调用 `LocalHotkeyFallback.Bind(config)`，用 `config.Bind("Hotkeys", cfgKey, defaultStr, new ConfigDescription(tipZh + "\n" + tipEn))` 绑定 14 个 `ConfigEntry<string>`（**不加入 `ModConfig.All`**，因此不上 DSPCore 设置页，也不改变 DSPCore 设置页的 Order 分组逻辑）；监听 `config.SettingChanged`，仅当变更项属于这 14 个 entry 时重新解析对应槽位并刷新重复警告签名缓存。
   - 解析缓存：启动时解析全部 14 项；`TryParseCombo` 成功则缓存新 `KeyCombo`；失败则**内存中回退该键默认 `KeyCombo`**，保留玩家 cfg 原文不改写，并按键名+坏字符串去重打一次 `LogWarning`。注意 `ConfigFile.SettingChanged` 事件在 entry 值被代码或 Configuration Manager 修改时触发；手改磁盘 cfg 不监听文件（遵循 Q6，重启生效）。
   - R2 全局门控 `IsGameplayInputAllowed()`（与 DSPCore 一致）：`VFInput.inputing` → false；`EventSystem.current != null && currentSelectedGameObject != null` 时检查其 `InputField`（缓存上次 `GameObject` 与其 `InputField` 引用避免每帧重复 `GetComponent`），满足 `isActiveAndEnabled && isFocused` → false；`DSPGame.IsMenuDemo || DSPGame.IsCombatCutscene || DSPGame.LoadDemoIndex != 0 || !GameMain.isRunning || GameMain.data == null` → false。不全局禁 `isPaused`、`VFInput.onGUI`、`inFullscreenGUI`（交由各入口自身守卫，和 DSPCore 完全一致）。
   - 每帧 `Tick()`（在 `BpToolOptPlugin.Update` 里**放在 `BlueprintBatchSettingsFeature.Tick()` 与 `QuickBlueprintFeature.Tick()` 之后**调用，确保两者的 `_world`/上下文维护已先跑完，首帧按 Ctrl+O 不被 `ReferenceEquals(_world, GameMain.data)` 吞掉）：
     - 若 R2 门控通过：采集一次 `curMods`（左右 Shift/Ctrl/Alt 合成 bitmask），对索引 `0..13` 中 `!DspCoreBridge.KeyRegistered[i]` 且 `i != 11` 的项做 `curMods == combo.ModifierMask && Input.GetKeyDown(combo.MainKey)` 判定，按表顺序调对应 callback（索引 12 调批设 `Trigger`，索引 13 调快速库 `Toggle`）。
     - 重复组合警告：对「当前 `KeyRegistered[i] == false` 的键」（含索引 11）按 `(MainKey, ModifierMask)` 分组，找出组内 ≥2 项的组合，生成稳定签名（排序后的索引列表+组合串），对尚未警告过的签名打一次 `LogWarning` 列出键名与组合（警告不拦截执行）。
   - 手植 90° 本地 `pressed`/`held`：提供 `internal static bool TryPollLocalPlantRotation(out bool pressed, out bool held)`（纯本地逻辑 + R2 门控：`pressed = gate && curMods == b.ModifierMask && Input.GetKeyDown(b.MainKey)`，`held = gate && curMods == b.ModifierMask && Input.GetKey(b.MainKey)`）。
   - `PlantRotationFeature.DeterminePlantPreview_Postfix` 改造按键来源分支（不再无条件先调 `DspCoreBridge.PollPlantRotationKey`）：
     - 先查纯 bool `DspCoreBridge.KeyRegistered[11]`：
       - 为 `true` → 调 `DspCoreBridge.PollPlantRotationKey(out pressed, out held)`（含 DSPCore handle 与 `DebugForce...` 测试钩子，保持原行为；调试强制钩子也可在本地分支开头同样优先检查，或保留在 `DspCoreBridge` 中并仅在 `KeyRegistered[11] || DebugForce...` 时调用——采用后者最稳：仅当 `DspCoreBridge.KeyRegistered[11] || DspCoreBridge.DebugForcePlantRotationPressed || DspCoreBridge.DebugForcePlantRotationHeld` 时才调 `PollPlantRotationKey`，否则调 `LocalHotkeyFallback.TryPollLocalPlantRotation`）。
     - 后续 `stepHeld`/`ClaimStepPress`/`NextQuarterTurn` 逻辑完全不变。
   - 旧裸轮询清理：删除 `BlueprintBatchSettingsFeature.Tick` :93 的 `if (!DspCoreBridge.BatchSettingsKeyRegistered && VFInput.control ...) Trigger();` 与 `QuickBlueprintFeature.Tick` :93 的 `Ctrl+O` 行（两文件其余 `Tick` 维护逻辑一字不动）。

### 模块 B：全选包含未建建筑开关（默认开启）

- `ModConfig` 新增 `internal static ConfigEntry<bool> BlueprintSelectAllIncludeUnbuilt;`，在 `BlueprintSelectAll` 附近用 `AddBool(SectionEditor, "BlueprintSelectAllIncludeUnbuilt", true, 141, "蓝图全选包含未建造建筑（白模/绿模）", "Include unbuilt buildings (white/green prebuilds) in select all", tipZh, tipEn)` 绑定（Order 取 `141` 避免与同页已有项重号；`AddBool` 自动入 `ModConfig.All`，`ModConfig.All.Count` 由 **41 → 42**；`DspCoreBridge.TryRegisterOptions` 自动把它作为第 42 项绑定到 DSPCore 设置页 `Editor` 分区）。
- `tipZh`（如实含残骸边界）：`"开启（默认）时，蓝图全选同时选中未建造预建（白模、绿模及残骸重建预建）；关闭时只选已建建筑。装饰与植被仍按装饰蓝图设置处理。对 BpToolOpt 全选与接管后的 UXAssist 全选同时生效。"`（配对应英文 `tipEn`）。
- `BlueprintSelectAll`（Order 134）`tipZh`/`tipEn` 微调为说明「是否包含未建预建由「蓝图全选包含未建造建筑」开关控制」，Name 保留（或保留原名不动以免 DSPCore 显示标题变动——定稿保留 Name 不动，只更新 Tip 提及新开关）。
- `BlueprintSelectAllFeature.SelectAll` 的预建循环（:68-71）包一层 `if (ModConfig.BlueprintSelectAllIncludeUnbuilt == null || ModConfig.BlueprintSelectAllIncludeUnbuilt.Value)`：开启时照旧把所有 `id == i` 预建以 `-i` 加入（与现状 100% 一致，含白/绿/残骸）；关闭时完全不向 `selectedObjIds` 加任何负号预建 ID。其余 `entities` 循环、装饰 `SelectAllCopyableVegetation()`、`RefreshBlueprintData()`、`DeterminePreviews()`、同帧去重、UXA 桥 `BeforeUxaSelectAll` 一行不改（UXA 桥自动共享该开关；桥未接管时 UXA 原方法不受影响）。
- 日志 `Blueprint select all: ...` 建议补充 `includePrebuilds=` 字段便于排障（不影响行为）。

### 模块 C：检查器「快捷键说明」面板（15 行 + 三态页脚）

1. **行数据与顺序**（索引 0–14，共 15 行；`GroupGap(row)` 改为 `row == 6 || row == 12 ? 5f : 0f`）：

| 面板行号 | 对应绑定索引 | 默认键标签（DSPCore 接管时） | 中文说明 | 英文说明 | 备注 |
|---|---|---|---|---|---|
| 0 | 0 | `J` | 切换蓝图上帝视角 | Toggle blueprint god view | 原有 |
| 1 | 1 | `Ctrl+T` | 锁定经度 | Lock longitude | 原有 |
| 2 | 2 | `Ctrl+G` | 锁定纬度 | Lock latitude | 原有 |
| 3 | 3 | `Ctrl+B` | 设定网格捕捉偏移 | Set grid snap offset | 原有 |
| 4 | 4 | `Shift+T` | 经向镜像 | Mirror along longitude | 原有 |
| 5 | 5 | `Shift+G` | 纬向镜像 | Mirror along latitude | 原有；下一行 `GroupGap(6)` 分隔线 |
| 6 | 6 | `Ctrl+Z` | 撤销 | Undo | 原有 |
| 7 | 7 | `Shift+Z` | 重做 | Redo | 原有 |
| 8 | 8 | `F3` | 切换框选拆除（先进入拆除模式） | Toggle drag remove (enter dismantle mode first) | 原有 |
| 9 | 9 | `Ctrl+X` | 删除蓝图选区内的建筑与植被 | Dismantle selected blueprint buildings & vegetation | 原有 |
| 10 | 10 | `Alt+A` | 全选蓝图建筑、装饰物与植被 | Select all blueprint buildings, decorations & vegetation | 原有 |
| 11 | 12 | `Ctrl+H` | 选区建筑批量设置 | Batch settings for selection | **新增**（批设） |
| — | — | — | — | — | `GroupGap(12)` 分隔线（在 `Alt+R` 前） |
| 12 | 11 | `Alt+R` | 手植 90° 步进（植被/矿脉） | Step-rotate hand-planted vegetation/veins by 90° | 原有 `Alt+R` |
| 13 | 13 | `Ctrl+O` | 开关快速蓝图库 | Toggle quick blueprint library | **新增**（快速库） |
| 14 | 无（固定交互） | `Shift+左键` / `Shift+LMB` | 复制装饰/植被保留原大小与朝向 | Copy decoration/vegetation with original scale & yaw | 固定不变，永不跟随 cfg |

2. **键位标签规则**：行 0–13 对应绑定索引 `b`（见上表），若 `DspCoreBridge.KeyRegistered[b] == false`（本地回退生效），`key.text` 显示 `LocalHotkeyFallback.GetEffectiveCombo(b).Display`（玩家 cfg 当前键或坏值回退后的默认键规范短格式）；若 `KeyRegistered[b] == true`（DSPCore 接管），`key.text` 保持上表默认标签不动（不做 DSPCore 按键页玩家重绑读取，严格不侵入《快捷键实时修改-设计计划.md》的范围）。行 14 恒为固定字符串。设置 `key.text` 后调用 `FitOneLine(key, 10)`（76px 宽内 10–13pt 自适应缩字）。
3. **页脚三态短句**（按 12 个热键行的 `KeyRegistered` 状态统计本地回退数 `localCount`，只统计本面板 14 个热键行对应的 14 个绑定——即全部 14 个绑定索引统一统计，文案仍准确覆盖全部行）：
   - `localCount == 0`（全由 DSPCore 接管）：原文案不动 `以上快捷键可在 DSPCore 按键页重绑。` / `Rebind these keys on the DSPCore key page.`
   - `localCount == 14`（全部本地回退，典型如未装 DSPCore）：`快捷键可在配置文件 Hotkeys 节修改。` / `Edit these keys in the Hotkeys section of the cfg.`
   - `0 < localCount < 14`（部分回退混合）：`回退键在 cfg Hotkeys 节改，其余在按键页改。` / `Fallback keys: cfg Hotkeys. Others: key page.`
4. **构建与刷新机制**：`BuildKeyHintRows` 构建全部 15 行（含 2 条分隔线 Image）与 footer `Text`，把每行的 `desc`/`key` `Text` 引用存入数组/列表字段（`_keyHintDescTexts`、`_keyHintKeyTexts`、`_keyHintFooterText`、分隔线引用列表），并调用一次内容刷新与高度重算。新增 `RefreshKeyHintContents()`：
   - 计算当前内容签名（`Loc.Chinese` + 14 个 `KeyRegistered[b]` 位掩码 + 14 个生效 `Display` 字符串拼接哈希/字符串比较），与 `_keyHintSignature` 相同则直接返回（**每帧调用零分配、不改布局**）；不同则更新各行 `desc.text`（跟随语言）、重测 `desc.preferredHeight` 与 `KeyHeight`、`key.text`、分隔线 y、footer `text` 与位置，最后重算 `_keyHintsHeight`。
   - 在 `RefreshKeyHintsPanel()` 里 `show` 为 true 时调用 `RefreshKeyHintContents()`（放在 `ApplyPanelFold` 之前，保证折叠/展开用的 `_keyHintsHeight` 是最新值）；`Loc` 语言切换也会因签名中的 `Loc.Chinese` 改变而自动刷新。
   - 不新增可见图标或按钮，不改标题「快捷键说明 / Shortcut guide」。

### 测试与验收设计（离线 + 双隔离实机场景）

1. **离线测试（`tests/BpToolOpt.Tests.csproj`，当前基线 155 PASS）**：
   - `.csproj` 链接编译新增的纯逻辑文件（如 `src/Core/HotkeyPlan.cs`），已有 `UnityEngine.CoreModule.dll` 引用提供 `KeyCode` 枚举（纯枚举值使用，不调 Unity 运行时 `Input`）。
   - 新增断言矩阵：
     - `TryParseCombo` 合法样例（`J`、`Ctrl+T`、`Alt+R`、`F3`、`Ctrl+Shift+F12`、`control+h` 小写、`LeftControl + H` 兼容写法 → 规范 `Display` 为 `Ctrl+H`、左右等效）；非法样例（空串、纯 `Ctrl`、无修饰裸 `LeftControl` 主键、`Mouse0` 鼠标键、`None`、`Ctrl++H` 以外的多主键如 `Ctrl+A+B`、未知键名 `Ctrl+Foo`、`Ctrl+`）全部返回 false。
     - 坏值内存回退默认且不改 cfg 原文、Warning 去重逻辑（纯逻辑部分）。
     - 精确修饰匹配：`Ctrl+H` 在仅 Ctrl（左或右）时匹配，在 `Ctrl+Shift` 时不匹配，在按住 `W` 等其它键（`curMods` 不变）时仍匹配。
     - 逐键 DSPCore 隔离：`KeyRegistered[i] = true` 的键本地永不触发；其它键不受牵连；部分 `KeyRegistered` 组合矩阵全覆盖。
     - R2 门控关闭时零触发；`Alt+R` 的 `pressed`/`held` 分别遵循 `GetKeyDown`/`GetKey` 与精确修饰匹配。
     - G4 重复键：同组合多项均出现在触发列表且保持表内顺序、签名分组正确且只警告一次。
     - `GroupGap`：对 15 行模型验证分隔间隙恰好出现在行 6 和行 12 前，其余行间距一致（纯常量函数可离线断言）。
2. **现有测试预期审计与必要同步（只改因本次明确改动而过时的期望，保留有效反例）**：
   - `tests/InspectorFooter/LiveProbePlugin.FooterFallback.cs`：
     - :842 `layout_shortcuts`：`keys.Length == 13 && labels.Length == 13` → `== 15`；Check 名称改为 `"quick inspector fifteen shortcut rows align with descriptions"`，并同步 `tests/InspectorFooter/run_isolated.py:33` 的 `LAYOUT_WITNESSES['layout_shortcuts']` 字符串。
     - :850 `layout_groups`：`pitches.Length == 12` → `== 14`，大间距索引由 `pitches[5]` 与 `pitches[10]` 改为 `pitches[5]` 与 `pitches[11]`（并断言 `pitches.Count(v => v >= 26.9f) == 2`，保证仍恰好两条分隔线）。
     - :864 折叠缩减断言 `expandedHeight - 13 * 22` → `expandedHeight - 15 * 22`（或按新行高精确下界，实测确认）。
     - :869 `Ordered("key").Length == 13` → `== 15`（`Ordered("bpto-style-divider").Length == 2` 保持 2 不变）。
   - DSPCore 设置页配置总数：若有测试断言 `41` 项或日志 `41 options in 2 groups`，同步为 `42`（当前检索 `tests/` 未发现硬编码 `41` 断言，实现后编译与跑测时再全量搜一次确认）。
   - `tests/LiveProbe/LiveProbePlugin.SelectAll.cs:48` 直接索引 `Chainloader.PluginInfos["org.dspmodding.dspcore"]`：改为先判断 `ContainsKey`；无 DSPCore 时**跳过**该 DSPCore 分发专用用例（在报告中明确标 skipped/no-dspcore，不计 PASS 凑数），改由新增「无 DSPCore 本地回退输入用例」覆盖。
   - `LiveProbePlugin.cs:3399-3403` 与 `:3417-3419` 默认全选/UXA 对照断言：**默认开行为与旧版完全一致，原样保留不改**。
3. **隔离小窗口实测（1600×900、默认静音、独立私有存档目录、测完即退）**：
   - **场景 1（无 DSPCore）**：基于 `tests/LiveProbe/run_isolated_batch_probe.py` 的沙盒机制（其 `copy_plan` 只拷 `game/` 与 `BepInEx/core`，`plugins`/`patchers` 完全由 `PROFILE_PACKAGES` 显式决定；`DSPCore.Preloader.dll` 位于 `patchers/DSPModding-DSPCore/` 内随包拷贝），新增 `--no-dspcore` 模式从 `PROFILE_PACKAGES` 中去掉 `'DSPModding-DSPCore'`，并在启动前断言沙盒 `BepInEx/plugins` 与 `BepInEx/patchers` 下**不存在任何 `DSPCore*` 目录或 DLL**（连 Preloader 都零残留）；日志断言不含 DSPCore 加载行、含 BpToolOpt `ready` 与本地回退激活摘要。保留 UXAssist 包以同时验证无 DSPCore 下本地 `Alt+A` 与 UXA 全选桥。
     - 无 DSPCore 探针**不发送桌面物理键鼠**，改用两类真实入口结合：① 用 Harmony 临时转译/替换 Unity `Input.GetKeyDown`/`Input.GetKey`（或封装输入源接口注入）喂入组合键状态，走完整 `LocalHotkeyFallback.Tick()` 真实门控与回调链；② 直接校验 `PlantRotationFeature` 真实预览 yaw 步进与锁定（走 `TryPollLocalPlantRotation`）。测试后 `patch.UnpatchSelf()` 清理。
     - 断言 14 键中每个有独立可观察结果的键本地触发（视角 `_thirdPerson` 翻转、经/纬锁状态翻转、网格偏移、镜像标志翻转、撤销/重做调用计数或状态、F3 `cursorType` 2↔0、Ctrl+X 分支、全选选区数、手植 `Alt+R` 首帧 90° 步进与按住锁定、批设窗开关、快速库开关），并验证 R2 门控（`inputing`、焦点 InputField、全屏/弹窗按各入口自身规则、拖框中）不误触。
     - 验证 `Hotkeys` cfg 改键生效（运行中改 `ConfigEntry<string>.Value` → 旧键不再触发、新键立即触发；写入坏值 `"Ctrl"` → 内存回退默认键触发且只警告一次、cfg 原文未变）；验证恢复默认键后行为恢复。
     - 验证全选新开关矩阵：在夹具区构造「已建实体 + 正常白模（`itemRequired>0`）+ 正常绿模（`itemRequired==0`）+ 残骸重建预建（`isDestroyed=true`）」（若残骸构造复杂可用探针直接写 `PrebuildData` 字段并经 `AddPrebuildDataWithComponents` 注册，记录真实 `id` 并在测试后完整清理），分别在新开关 `true`（默认）与 `false` 下通过真实 `BlueprintSelectAllFeature.Trigger()` 断言 `selectedObjIds` 数量与正负号组成、序列化往返后 `blueprintClipboard.buildings` 条目数与 `itemId` 分布，以及 UXA 桥接管时同样遵守该开关；测试结束恢复配置并清理夹具对象，存档/原始 cfg 未变。
     - 验证检查器快捷键说明面板 15 行、分隔线位置、无 DSPCore 页脚为 Hotkeys 文案、改 cfg 键后对应行标签更新，并保存实机整屏截图（`blueprint-browser-layout-keys.png` 等）回读核验。
   - **场景 2（正常安装 DSPCore）**：跑现有隔离 LiveProbe 回归（含 `InspectorFooter` 更新后的断言），确保 `KeyRegistered[0..13]` 除 Nebula 特殊情况外全部 `true`、本地回退不触发（在 DSPCore 已注册键按下时只执行一次动作，不出现双触发），DSPCore 设置页为 **42 项**（41+1），原有 Ctrl+H/Ctrl+O 仍由 DSPCore 正常触发。
4. **文档与打包部署**：
   - 同步 `README.md` 与 `README-EN.md`（先确认英文文件名是否存在，按仓库实际英文 README 文件名同步）：功能说明中「全选」补充新开关（默认开启含白/绿模及残骸重建预建、关闭仅已建、UXA 桥同步）、「依赖 / 无 DSPCore 说明」段改写为准确列出「14 键本地回退默认可用 + `[Hotkeys]` cfg 改键（写 `Ctrl+H` 格式、精确修饰匹配、改 Configuration Manager 即时生效、手改 cfg 重启生效）+ 快捷键说明面板标签与页脚行为」，去掉「不装 DSPCore 只少设置页与重绑」的过时暗示，并如实写明 `Ctrl+T` 默认与原版开关建设无人机同键（无 DSPCore 时可在 `Hotkeys` 节改键避开；原版与 DSPCore 下均如此）以及快速库绑定/布局仍仅本局有效（存档旁车仍依赖 DSPCore，本次不改存档机制）。README 遵守「只写功能与配置、不写内部类名/自测过程」的仓库规则。
   - `CHANGELOG.md` 在「未发布候选（本地测试构建，版本号未提升）」节追加本次用户可见变更条目（不升版本号、不改 manifest/thunderstore.toml/.csproj 版本）。
   - 完成离线 + 双场景隔离验证后打完整包（五件套）并直写导入 R2 TEST（若 `r2modman` 阻塞自动关闭；若 `DSPGAME` 在跑则挂静默 `pythonw` 等待器自然退出后导入，绝不擅自关游戏）；跑只读 MCP `r2_import_evidence` / `r2_offline_deploy_check` 与 `plugin_version_literals` 核验；报告 ZIP/cache/profile 路径与哈希，R2 界面停用/启用往返注明「待用户下次开 R2 时确认」。**绝不 push GitHub、绝不发 Thunderstore、绝不改版本号**。
   - 完成后提醒用户：`docs/交接与待办.md` 与介绍视频「待定版本」标记规则——本次改了热键与配置功能，按既有记录后续介绍视频需重做（本次不主动重做视频，只在交接文档与回复里提醒）。

---

## 实现与离线验收记录（2026-12-31 晚，代码已实现）

### 1. 产品代码落点（与 G1–G5 定稿一致）

- **新增纯逻辑 `src/Core/HotkeyPlan.cs`**（LF）：`[Hotkeys]` 节名常量；14 项键名 `Keys` 依次为 `Camera`、`LockLongitude`、`LockLatitude`、`GridOffset`、`MirrorLongitude`、`MirrorLatitude`、`Undo`、`Redo`、`DragRemove`、`DismantleSelected`、`SelectAll`、`PlantRotate90`、`BatchSettings`、`QuickBlueprints`；默认键 `Defaults` 依次为 `J`、`Ctrl+T`、`Ctrl+G`、`Ctrl+B`、`Shift+T`、`Shift+G`、`Ctrl+Z`、`Shift+Z`、`F3`、`Ctrl+X`、`Alt+A`、`Alt+R`、`Ctrl+H`、`Ctrl+O`。提供键值解析与规范化（`Ctrl`/`Control`、左右 `Shift`/`Alt` 混写自动归一；纯修饰键、鼠标键、未知键名、`Ctrl+A+B` 多主键等判非法）、精确修饰匹配、`PlanFrame` 逐键调度（跳过 `KeyRegistered[i]` 为 true 的键与索引 11 手植键）、`EvaluatePlant`、`FindDuplicateSignatures` 重复签名、三态 `FooterMode` 与过滤提示。
- **新增 `src/Core/LocalHotkeyFallback.cs`**（LF，**完全零 `DSPCore` 类型引用**，满足 R8）：绑定 `[Hotkeys]` 14 个 `ConfigEntry<string>`（说明中英并列）；订阅 `ConfigFile.SettingChanged` 即时刷新内存生效键；坏值在内存中回退默认键、不改 cfg 原文、按 `index + "\u001f" + raw` 去重后只 `LogWarning` 一次；本地回退键之间的重复组合按签名去重每组只警告一次、触发时全部按固定表序执行。`IsGameplayInputAllowed()`（独立 `[NoInlining]`）门控 `!VFInput.inputing` 对应字段 `VFInput.inputing == false`、非激活聚焦 `InputField`、`!DSPGame.IsMenuDemo`、`!DSPGame.IsCombatCutscene`、`DSPGame.LoadDemoIndex == 0`、`GameMain.isRunning && GameMain.data != null`。`QueryKeyDown` 与修饰键读取独立封装，供探针 transpiler 替换输入源（不发送桌面物理键鼠）。`PlantRotate90` 由 `TryPollLocalPlantRotation` 单独走 `pressed/held`（不占 `Tick` 的 13 个普通回调槽位）。
- **`DspCoreBridge.cs`**（CRLF）：新增 `internal static readonly bool[] KeyRegistered = new bool[14];`；`TryRegisterKeyBinds` 改为逐键独立 `try/catch`（`TryBindOne` 与 `TryBindPlantRotationKey`），仅当 `BindKey` 返回句柄非空时置 `true`，单键失败置 `false` 并继续后续键（索引 13 仅在 `WorldEditsAllowed` 为 true 时尝试）；`BatchSettingsKeyRegistered => KeyRegistered[12]`、`QuickKeyRegistered => KeyRegistered[13]`；汇总日志含成功注册数 `/14`。
- **统一接管原内联回退**：`BlueprintBatchSettingsFeature` 与 `QuickBlueprintFeature` 的 `Tick()` 中原先内联的 `Input.GetKeyDown` 回退行已移除（两个 `Tick()` 的其余逻辑不动），由 `LocalHotkeyFallback.Tick()` 统一在 `BpToolOptPlugin.Update` 里这两个 `Tick()` **之后**调用（保证 `QuickBlueprintFeature` 的 `_world` 已在同帧赋值，首次按 `Ctrl+O` 不被 `_world` 守卫吞掉）。`PlantRotationFeature` 仅在 `KeyRegistered[11] || DebugForcePlantRotationPressed || DebugForcePlantRotationHeld` 时走 DSPCore `PollPlantRotationKey`（保留既有 LiveProbe 调试钩子有效），否则走 `LocalHotkeyFallback.TryPollLocalPlantRotation`。
- **配置 41 → 42**：`ModConfig.BlueprintSelectAllIncludeUnbuilt` 位于 `SectionEditor`（`"Editor"`，`Order=141`，默认 `true`，名称「蓝图全选包含未建造建筑（白模/绿模）」），`ModConfig.All` 共 **42 项**（`Interface` 15 项、`Editor` 27 项），DSPCore 设置页日志变为 `42 options in 2 groups.`。`BlueprintSelectAllFeature` 把预建循环包在 `includeUnbuilt` 条件内并在日志追加 `includeUnbuilt=`；UXA 桥 `BeforeUxaSelectAll` 调同一 `SelectAll` 自动同步生效。`[Hotkeys]` 14 项仅存在于 cfg 与 Configuration Manager，刻意不进 DSPCore 设置页。
- **检查器「快捷键说明」15 行与三态页脚**：
  - `InspectorLayout.GroupGap` 在行 6 与行 12 前为 `5f`（恰好两条分组分隔线）。
  - `KeyHintBindingIndices = {0,1,2,3,4,5,6,7,8,9,10,12,11,13,-1}`：显示顺序为行 0–10（含全选）、行 11 批设 `Ctrl+H`（索引 12）、行 12 手植 `Alt+R`（索引 11）、行 13 快速库 `Ctrl+O`（索引 13）、行 14 固定 `Shift+左键`（`-1`）。
  - 页脚中文文案：DSPCore 全接管 `以上快捷键可在 DSPCore 按键页重绑。`；全本地回退 `快捷键可在配置文件 Hotkeys 节修改。`；部分回退混合 `回退键在 cfg Hotkeys 节改，其余在按键页改。`（英文文案已同步写入 `InspectorView.Panels.cs`）。
  - 标签规则：DSPCore 接管键显示默认键标签；本地回退键显示 `[Hotkeys]` 当前生效键；固定行 `Shift+左键` 不变。
  - 自动刷新链路已核实：`BpToolOptPlugin.OnSettingChanged` 对任意配置项调用 `RuntimeState.MarkSettingsChanged()`（`SettingsRevision++` 且 `RefreshPending = true`）；`BpToolOptPlugin.Update` 在 `RuntimeState.CoreUiAllowed && RuntimeState.RefreshPending && RuntimeState.SettingsRevision != _lastRefreshRevision` 时自动调用 `UI.InspectorEnhancer.OnSettingsChanged()`。因此在 Configuration Manager 修改 `[Hotkeys]` 即时生效且检查器标签自动刷新。

### 2. 离线验证结果（已完成）

- **Release 构建**：`dotnet build BpToolOpt.csproj -c Release -t:Rebuild` 退出码 0，**0 警告 0 错误**。有效构建日志为 `docs/evidence/` 下时间戳晚于 `220314` 的 `rebuild-release-20261231-2205*.log`（`rebuild-release-20261231-220314.log` 是子进程把 `-t:Rebuild` 误拆成 `-t`、`Rebuild` 两个参数导致的 MSB1004 报错，未执行任何编译，仅留档不采信）。
- **离线断言**：`tests/BpToolOpt.Tests.csproj` 链接编译 `src/Core/HotkeyPlan.cs` 并加入 `tests/HotkeyPlanChecks.cs`（新增 **77** 条断言），`tests/Program.cs` 原 13 行快捷键断言更新为 15 行（分隔线在行 6、行 12 前，展开总高 `366`）。实测 **`SUMMARY PASS=232 FAIL=0`**（exit 0，留档 `docs/evidence/offline-tests-*.log`）。
- **候选 DLL 与 R8 核验**：`bin/Release/netstandard2.1/BpToolOpt.dll` SHA-256 = `43acb090840755f12daf68152d680be9cd970dca2e2af5f0e7dadaa2ffc892f7`（确定性构建，两次重建一致）。本地回退 IL 与专用探针均不引用任何 DSPCore 类型（用 ilspycmd 反编译核对探针无 `using DSPCore` 与 DSPCore 类型引用）。
- **新探针编译**：`tests/HotkeyFallbackProbe/BpToolOpt.HotkeyFallbackProbe.csproj`（程序集 `BpToolOpt.HotkeyFallbackProbe.dll`）`Release -t:Rebuild` 0 警告 0 错误。

### 3. 隔离测试设计与既有测试同步的实际口径

- **专用隔离探针 `tests/HotkeyFallbackProbe/`**（四个 partial 文件 + `run_isolated.py`）：
  - 主框架 `HotkeyFallbackProbePlugin.cs`：沙盒新档（`GameDesc` 沙盒和平模式，`StartGameSkipPrologue`）、`ILogListener` 内存日志监听器同步统计 Warning/Error 次数（避开日志刷盘竞态）、对 `LocalHotkeyFallback` 内部输入方法做 transpiler 注入虚拟按键状态、在 `with-dspcore` 场景同时对 DSPCore `KeyBindRuntime` 的 `CurrentModifiers`/`IsTriggered` 做注入以测同帧不双触发。
  - `.Hotkeys.cs`：菜单期不触发（含菜单期真实 `VFInput.inputing`/门控）、进档后 13 个回调逐一精确派发计数、`IsGameplayInputAllowed` 各门控（`VFInput.inputing`、真实 `EventSystem` 选中 `InputField` 焦点对象、菜单演示态）、非模态 `VFInput.onGUI=true` 下 `Alt+A` 按功能自身守卫触发、`with-dspcore` 下 DSPCore 接管键不被 cfg 改键影响且本地不重复触发、模拟部分接管（索引 6 本地回退接管、索引 0 仍归 DSPCore）、`Hotkeys` 实时改键/修饰词归一/坏值回退与单次 Warning/重复组合全执行与单次 Warning、本地 `Alt+R` 手植 90° 步进（首按步进、同帧去重、次帧再步、纯 `R` 不步、`PlantRotationStep` 关闭与门控抑制、改键 `F6`）。
  - `.SelectAll.cs`：原生 `PlanetFactory` 添加「已建实体 + 白模（`itemRequired=1`）+ 绿模（`itemRequired=0`）+ 残骸重建预建（`isDestroyed=true`）」夹具，`selectedObjIds` 在开关 `true`（含全部正负 ID）与 `false`（仅已建实体正 ID）下的精确数量与集合断言；UXA 桥接矩阵（Harmony prefix 已挂、`source=UXAssist action` 日志命中证明接管/退出接管、开关对 UXA 全选同步生效）；结束时用原生 `RemovePrebuildWithComponents` 与 `RemoveEntityWithComponents(false)` 清理并断言池内已移除。
  - `.Panel.cs`：检查器 15 行标签/中心 y 对齐/2 条分隔线位置/三态页脚精确断言；纯 `SettingChanged`（不手动调面板刷新）自动刷新链路验证；两张 1600×900 整屏截图 `hotkey-guide-default.png` 与 `hotkey-guide-rebound.png`（截图前后保持状态不变并各等待充足帧）；`panel-regions.json` 记录每张截图中可见键位与页脚的屏幕像素矩形供 MCP `ui_text_pixel_check` 核验文字墨迹。测试退出前设 `GameSave.dontSaveToLastExit = true` 并 `Application.Quit()`。
  - `run_isolated.py` 三场景：`no-dspcore`（沙盒 `plugins` 只有 `BpToolOpt.dll` 与临时探针 DLL，`patchers` 无 DLL，启动前断言沙盒内无任何 `dspcore` 文件）、`no-dspcore-uxa`（无 DSPCore，加入 UXAssist 及其依赖包）、`with-dspcore`（TEST 的 DSPCore 包 + UXAssist 包集合）。全部复用共享隔离围栏（独立根 `X:\BpToolOpt-HotkeyIsolated`、受限令牌、`path.txt` 私有文档目录、按进程音频静音、私有 Blueprint 与存档目录隔离、受保护存档与 TEST cfg 前后 SHA 不变校验、单次启动 claim、`win.ResumeThread` 静音自动生效、临时探针按哈希校验后清理、退出码 0 且 `accepted=true`）。临时改过的 cfg `BoxedValue` 在探针 `finally` 中恢复快照，runner 另核对私有 cfg 文件哈希前后不变。runner 不依赖 TEST 内 DLL 等于候选（直接把候选映射进沙盒）。
  - 关于设计稿 2.(2) 曾提到 `LiveProbePlugin.SelectAll.cs` 的 DSPCore 字典索引保护：**实际无需改动 `LiveProbePlugin`**——无 DSPCore 环境由全新的 `HotkeyFallbackProbe` 独立覆盖，`LiveProbePlugin` 继续只在含 DSPCore 的 `InspectorFooter` 回归中运行，原有 DSPCore 反例与断言原样保留。
- **`tests/InspectorFooter/`（含 DSPCore 的检查器回归）**：`LiveProbePlugin.FooterFallback.cs` 与 `run_isolated.py` 已同步为 15 行。实际写入的 Check 名称为 **`quick inspector fifteen unboxed shortcuts align with descriptions`**（`LAYOUT_WITNESSES['layout_shortcuts']` 同步为此串），`layout_groups` 断言 `pitches.Length == 14`、大间距位于 `pitches[5]` 与 `pitches[11]` 且总数恰为 2（`Count(v => v >= 26.9f) == 2`），折叠缩减断言 `expandedHeight - 15 * 22`，折叠后 `key` 长度 `15`、分隔线数仍为 `2`。

### 4. 真机测试时机与静默自动编排（用户已拍板）

- 挂编排器前机器上正在运行两个 `DSPGAME`（PID 74280 `Dyson Sphere Program - TEST`、PID 38060）及 `r2modman`。通过原生 `ask_user_question` 询问后，用户明确选择 **「等游戏自然退出后自动测试并导入」**：绝不主动关闭或结束任何 `DSPGAME`。
- 安全排雷：终止了 **2026-12-26 10:28 遗留的孤儿等待脚本 PID 57276**（`python.exe tools/run_probe_after_exit.py`，父进程早已退出；若保留，它会在任意 `DSPGAME` 全退瞬间擅自执行 `sync_dist_r2.py` 并启动非隔离 LiveProbe 抢占 TEST）。其它会话进程一律未动。
- 文档先行：`README.md`（中英两段同步）与 `CHANGELOG.md`（仅在「未发布候选」节追加，版本号 `0.1.2` 不变）已在挂编排器之前写好，确保编排器后打包的 zip 内含最新说明。
- 编排器 `tests/HotkeyFallbackProbe/after_exit_accept.py` 由 **`pythonw.exe` 完全静默**后台运行：纯进程内 Win32 Toolhelp32 进程快照轮询（不在循环里拉起 `tasklist`/PowerShell/wmic 子进程、不闪窗、不碰鼠标），`CreateMutexW` 单实例保护；每 5 秒轮询一次且连续 3 次为 0 个 `dspgame.exe` 才认定游戏稳定自然退出；开始测试前核对候选 DLL SHA 仍为 `43acb090840755f12daf68152d680be9cd970dca2e2af5f0e7dadaa2ffc892f7`，若被改动则记 `aborted-build-changed` 退出。
- 执行流程：
  1. 备份 TEST 当前 `BepInEx/plugins/TTenYX-BpToolOpt/BpToolOpt.dll` 到本轮运行目录并记原 SHA → 写入候选 DLL 并核对 SHA。
  2. 依次运行 `no-dspcore`、`no-dspcore-uxa`、`with-dspcore` 三个场景和 `InspectorFooter`（`InspectorFooter` 因硬性要求 TEST 内 DLL 等于候选而使用上一步临时写入）。若中途另一会话新启动了 `DSPGAME` 导致 runner 在 spawn 前以 `Existing DSPGAME` 拒绝启动，则回到 `waiting-game` 继续静默等待（不算测试失败、不重试已启动实例）。
  3. **全部通过**才进入导入：确认 `DSPGAME` 仍为 0（若又有游戏运行则继续等自然退出，不覆盖运行中的 DLL）→ 对 `r2modman.exe` 顶层窗口发 `WM_CLOSE` 优雅关闭并最多等 30 秒 → 执行 `python tools/sync_dist_r2.py` 打六件套 zip 并直写 R2 `TEST` 与 `cache`、核对三方逐文件哈希 → 写 `state="done-ok"` 并把结果回填到《验收记录-0.1.2-热键回退与全选未建建筑-20261231.md》的自动回填块。
  4. **任一测试失败或超时**：在 `DSPGAME` 不在运行的前提下把备份的 TEST 原 DLL 恢复并核对 SHA，写 `state="test-failed"` 与失败报告路径/日志尾部，**不打包、不导入**，并把失败摘要回填到验收记录。
- 状态读取入口：固定状态文件 `tests/HotkeyFallbackProbe/out/after-exit-latest.json`、运行目录指针 `tests/HotkeyFallbackProbe/out/after-exit-latest-pointer.txt`；每次运行的完整报告在各输出目录的 `run-info.json` 与 `liveprobe.log`。
- 边界与提醒：R2 界面的「停用/启用往返」按惯例待用户下次打开 r2modman 时确认；**上传（push GitHub / Thunderstore 发布 / GitHub Release）未做也不会自动做**；按《交接与待办》「视频交付状态：待定版本」规则，本次修改了热键与全选功能，**后续介绍视频需重做/补拍相关段落**（本轮不动现有视频草稿与字幕）。

---

## 5. 最终验收结论（2026-12-31 23:00，全绿并已导入 TEST）

- **离线**：Release `-t:Rebuild` 0 警告 0 错误；离线断言 `SUMMARY PASS=232 FAIL=0`（最终复跑 `docs/evidence/offline-tests-20261231-230228.log`）；R8 `LocalHotkeyFallback` IL 零 DSPCore 类型引用。
- **隔离实机（候选 DLL SHA-256 `43acb090840755f12daf68152d680be9cd970dca2e2af5f0e7dadaa2ffc892f7`，`build=754a513b`，1600×900 静音沙盒，自证即退）**：
  - `no-dspcore`：**52 PASS / 0 FAIL**，沙盒零 DSPCore 文件，`accepted=true`（`tests/HotkeyFallbackProbe/out/no-dspcore-20261231-225138-2daf604b`）。
  - `no-dspcore-uxa`：**56 PASS / 0 FAIL**，UXA 全选桥接管与让权矩阵全过，沙盒零 DSPCore 文件，`accepted=true`（`tests/HotkeyFallbackProbe/out/no-dspcore-uxa-20261231-225244-ecc6586d`）。
  - `with-dspcore`：**47 PASS / 0 FAIL**，DSPCore 注册 14 键、42 项设置页 2 组、同帧不双触发、部分回退交还/接管、`Alt+R` 归属与三态页脚全过（`tests/HotkeyFallbackProbe/out/with-dspcore-20261231-224901-de987827`）。
  - `InspectorFooter`：**323 PASS / 0 FAIL**（`quick_pass=186/186`），15 行/2 分隔线/页脚按钮命中与裁剪/折叠重开全过（`tests/InspectorFooter/out/20261231-225718`）。
  - 四轮受保护存档清单与 TEST cfg 均前后不变，私有 cfg 仅允许 BepInEx 首次 `Bind` 写入的新增默认值落盘（值级白名单核对通过），临时探针已按哈希核验后清理，样本蓝图已删净。
  - 当前 TEST 中 DSPCore 为 `enabled: false`（`.old`）：`with-dspcore` 与 `InspectorFooter` 仅在沙盒映射里将 DSPCore `.old` 还原为正常路径（核对与 R2 `0.3.0` 缓存哈希一致），**未改 TEST 的 DSPCore 启用状态或文件**。
- **R2 TEST 导入（部署）**：`tools/sync_dist_r2.py` 返回 `FILES-ONLY SYNC MATCH`。包名 `TTenYX-BpToolOpt`、版本 `0.1.2`（未升版）；ZIP `K:\戴森球计划\【MOD】修改仓库\2.导出的MOD\TEST-R2\TTenYX-BpToolOpt-0.1.2.zip`（SHA-256 `cae8564e695e5aa173991166462592237e04c9294771dcdc237f85205bc84462`）；ZIP / R2 `cache/TTenYX-BpToolOpt/0.1.2` / TEST `BepInEx/plugins/TTenYX-BpToolOpt` 六件套逐文件 SHA-256 一致。
- **交叉复核**：MCP `r2_import_evidence`（consistent）、`r2_offline_deploy_check`（consistent）、`r2_entry_sanity`（ok）、`bptoolopt_footer_evidence`（pass）、`bptoolopt_inspector_ui_evidence`（pass）、`ui_shot_check`（4 目录 pass）、`ui_text_pixel_check`（6 图 186 区域全 pass）通过；`read_image` 已回读关键整屏截图确认 15 行与三态页脚实际渲染正常。
- **边界与未做**：
  - `Ctrl+T` 默认与原版「开关建设无人机」同键（有/无 DSPCore 均如此），本地回退时可在 `Hotkeys` 的 `LockLongitude` 改键避开。
  - 快速蓝图库的按存档绑定/布局持久化仍依赖 DSPCore，无 DSPCore 时仅当前会话有效（实机界面已给出对应提示）。
  - R2 界面「停用/启用往返」未点 GUI（待用户下次打开 r2modman 确认）；`r2modman` 在部署后保持关闭未重启。
  - 未 push GitHub、未发 Thunderstore、未建 Release；仓库因并发与历史未提交改动较多未执行 git commit。
  - 快捷键与全选改动触发介绍视频「待定版本」重做规则，后续重做视频需补拍相关段落。
  - 完整细节与阶段 A/B 经过见《验收记录-0.1.2-热键回退与全选未建建筑-20261231.md》。

# Changelog

## 0.1.2

- 修复：未安装 DSPCore 时插件在启动阶段加载失败；现在会跳过 DSPCore 的设置页与按键重绑集成，以 cfg 模式继续工作并写一条日志。
- 旧版或接口不兼容的 DSPCore 同样安全降级；安装 DSPCore 0.2.0+ 时设置页与按键重绑集成保持可用。

## 0.1.1

- DSPCore 改为可选集成：Thunderstore 包不再把 DSPCore 列为依赖；未安装 DSPCore 时仍可加载，蓝图折叠与 cfg 配置可用，设置页与按键重绑集成会跳过并写日志。
- 安装 DSPCore 0.2.0+ 时，可使用设置页与按键重绑集成。

## 0.1.0

- 首个版本：五区折叠、DSPCore 设置页与单机蓝图工具。
- 蓝图模式可按 J 在第三人称与上帝视角之间切换（DSPCore 按键页可重绑）。
- 蓝图库支持把蓝图文件/文件夹拖到目标目录或路径面包屑。
- 蓝图粘贴、建造与改造支持经纬度轴锁（Ctrl+T/Ctrl+G）和网格捕捉偏移（Ctrl+B）。
- 补齐蓝图镜像（Shift+T/G）、气态巨星蓝图、未解锁配方粘贴、框选拆除（F3）、工厂撤销/重做（Ctrl+Z/Shift+Z）与快捷键提示面板。
- 补充 BlueprintTweaks MIT 来源与许可说明（THIRD_PARTY_NOTICES.md）。
- 重型功能适配层（镜像、气态巨星、锁配方、框选拆除、工厂撤销）从 BlueprintTweaks 移植改为独立重写。
- 反馈修复：按键绑定提示改名、两列对齐并修正与代码分享的重叠；折叠标题箭头左移、文字对齐；包含设施与设施计数同行；折叠保留滚动位置；配方区新增折叠按钮（31 个设置项）；DSPCore 设置页合并为单页，消除重复的 BpToolOpt 分组标题。
- 与 BlueprintTweaks 的关系改为接管：BPT 已加载时移除其全部 Harmony 补丁并停用其插件组件，本次仅 BpToolOpt 的蓝图功能生效；进入主菜单时弹窗说明。

- 弹窗时机：接管提示改为等待 `VFPreload.dbDone`（预加载完成）后才显示，不再盖在「载入中」画面上。

- 蓝图拖拽视觉：跟随鼠标的 ghost 由 240×34 文字条改为 0.8× 的真实文件卡片克隆（图标+名称）；悬停目标文件夹变绿并显示「移动到 /路径」提示，松手还原。

- 蓝图介绍折叠标题与 UXA 的「自动填写…」按钮恢复同一行（不再把 descGroup 下移 26px）；标题 22px/字号 12，点击区收窄到 60px 以免挡住 UXA 按钮。

- 蓝图拖拽移动成功后弹出确认框「蓝图已移动」：文件/文件夹各写对应正文（目标相对路径）+「确定」；失败与同名仍用原报错框。

- 拖拽 ghost：改为克隆当前蓝图卡片并按 0.8× 整体缩放，鼠标下方呈现与列表同款的蓝底网格蓝图卡片（图标+单行名称），不再暗底/字幕换行。

- 修复拖拽 ghost 不跟随鼠标（改用 ScreenPointToWorldPointInRectangle + 设置世界位置）；移动确认框新增左「撤销」按钮（移回原处并刷新，失败提示）。

- 移除蓝图库顶部新增的粘贴按钮（及设置项 AddPasteButton），恢复原版工具栏布局；保留记住目录、Shift 保留介绍/图标、拖拽移动与撤销。

- 移动确认框等任何 `UIMessageBox` 打开期间冻结蓝图库拖拽（不再误触背景/对话框下的蓝图瓷砖起拖）。

- 拖拽「移动到 …」提示条改为蓝色（深蓝底 + 浅蓝字，原绿色）；修复打开实验室窗口时 `UILabWindow.factory` 私有字段导致的 FieldAccessException（改反射读取）。

- MOD 图标改用游戏内 `blueprint-file-220px` 蓝图文件图标（深青圆角框 + 游戏原版蓝图网格图纸，带投影）；保留旧图标为 `docs/evidence/图标-改版前.png`。

- 图标定稿 B2：深青圆角框 + 游戏内蓝图瓷砖（无建筑），卡内四枚功能徽章：▼折叠 / ⇆镜像 / ↺撤销 / ✥拖拽移动。

- 合并 BpFieldDragSort：蓝图库属性行拖动排序并入 BpToolOpt（设置 Interface/DragSortProperties，默认开）；旧 BFDS 插件若还在运行会被自动接管停用（移除其 Harmony 补丁并禁用插件组件）。

- 修复撤销记录 Redo（蓝图重做）失败后每帧 `UIBpPasteTipController.Refresh` 空引用：Redo 收尾调用 `ClearErrorMessage(true)` 清理残留提示状态。
- 图标放大版：蓝图瓷砖 760、四枚徽章直径 220。

- 测试（IcarusII 桥）：新增 set_drag_sort / get_drag_sort / run_self_check 测试入口；IC2 e2e 场景 bptoolopt-verify 15 步 32 断言全过（报告 e2e-report-20261220-003044.json）。

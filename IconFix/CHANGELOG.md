# Changelog

## 1.0.2

- 发布版本：包含下方 1.0.1 的全部修复；本版本无额外代码改动。

## v1.0.1 (DSP-0.10.35)
- 性能：移除每秒一次的 `Resources.FindObjectsOfTypeAll<TextEventTrigger>()` 全场景扫描；改为 `TextEventTrigger.OnEnable/OnPointerEnter/OnPointerDown` 事件钩子，启动时只扫描一次已有触发器，钩子不可用时才退化为 15 秒兜底扫描。
- 修复：不再直接访问 `TextEventTrigger.inputField`（private，真机可能 FieldAccessException）；改用公开的 `GetComponentInParent<InputField>()`，并在点击时重新解析当前 InputField。
- 修复：图标补丁与 hover 钩子分开安装；任一图标补丁失败不再让 hover 整链静默失效，且兜底扫描会真正启用，日志按真实状态输出。
- 修复：开发用图标导出工具不再编进正式 DLL（默认 F10 热键与启动自动导出 706 张 PNG 的行为移除）。
- 调整：`UI/DebugLog` 默认改为 `false`，README 配置表补该行。
- 修复：行星标记备注路径的反射守卫改为 fail-closed——`UIMarkerDesc` 私有成员改名时不再「静默放行」；插入退回原版纯图标、原地升级跳过，并打一次警告。
- 修复：游戏内切换语言后，「图标附带名称」勾选框的标签与悬浮提示立即刷新，不再等重开面板或重进游戏。
- 行为不变：仍只为可编辑输入框打开 `enableIconHover`，仍按 UIInputField/UISmartInputField/UIMarkerDesc 分派。
- Performance: removes the 1s full-scene `Resources.FindObjectsOfTypeAll<TextEventTrigger>()` scan; hooks TextEventTrigger OnEnable/OnPointerEnter/OnPointerDown instead, with one startup scan and a 15s fallback only if hooks fail.
- Fix: no longer touches the private `TextEventTrigger.inputField`; resolves the current InputField via public `GetComponentInParent` at click time.
- Behavior unchanged: only editable inputs get `enableIconHover`, with the same wrapper dispatch.

## v1.0.0 (DSP-0.10.35)
- 首个发布版：图标选取面板新增「图标附带名称」勾选框（默认关闭），开启时点选图标会同时插入名称文本（如 `\meik-;`）。
- Shift+左键点击图标可临时取反勾选状态（未勾选时插入带名称文本，已勾选时插入纯图标）。
- Shift+左键点击文本框中已插入的纯图标，原地补上名称（`\meik;` → `\meik-;`）；Ctrl+点击仍为查看物品详情。
- 同时修复原版文本框内 Ctrl+点击图标查看详情在多数输入框不生效的问题。
- 上述 Shift 功能均可在配置文件中开关，勾选状态自动保存。
- First release: adds an "Icon With Name" checkbox (off by default) to the icon picker; when on, picking an icon also inserts its name text (e.g. `\meik-;`).
- Shift+LeftClick on an icon temporarily inverts the checkbox state (inserts the named text when off, the icon-only tag when on).
- Shift+LeftClick on a plain icon already inserted in a text field upgrades it in place (`\meik;` → `\meik-;`); Ctrl+Click still opens the item details.
- Also fixes the vanilla Ctrl+Click "open details" on icons inside text fields, which did not work in most inputs.
- All Shift features can be toggled in the config file; the checkbox state is saved automatically.

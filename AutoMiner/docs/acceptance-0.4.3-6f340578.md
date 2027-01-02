# AutoMiner 0.4.3 开发构建验收：矿簇详情界面美化（6f340578）

## 需求、授权与预览确认

- 用户要求按项目需求书（`0.MOD设计目标/AutoMiner/计划书.md`）美化 AutoMiner 右侧「矿簇详情」面板，贴合原版风格、科技风格，并明确**本轮豁免 grill，完全由助手自主定稿**（未调用 grilling，计划书不新增拷问节，只记录豁免授权）。
- 硬红线保持不动：左表 870 宽与全部列/排序/折叠/定位；窗口宽 `min(1680, 屏宽-56)`、最小右栏 420、过窄回退 918、气巨采集器隐藏右栏；只读投影（不缩放、不拖动）、不画近似覆盖圈；三态口径（绿已建 / 蓝仅待建 / 橙无矿机，已建优先，左表仍只算已建）；待建矿机统一蓝色图标/环，供料状态写悬停提示。
- 先出游戏外静态预览（非 Unity 渲染，示例数据）：
  - [deposit-map-beautify-preview.png](previews/deposit-map-beautify-preview.png)（整窗 1680×781，右栏 744×594）
  - [deposit-map-beautify-states.png](previews/deposit-map-beautify-states.png)（三栏 608×594：三态混合 / 全部无矿机覆盖 / 空列表占位）
  - 预览脚本 [tools/deposit-map-beautify-preview.py](../tools/deposit-map-beautify-preview.py)，图例坐标已与 C# 常量对齐；旧脚本与旧预览 PNG 未覆盖。
- 用户通过原生确认窗口选择「认可，按此实现并自测导入 TEST」。开发中途用户的 `DSPGAME`（PID 14956，08:15:25 启动，加载 TEST 旧构建 `40a42435`）正在运行，助手未擅自结束；随后用户明确选择「现在关闭游戏，立即自测并导入 TEST」，助手对该实例仅发送 `CloseMainWindow()` 正常关闭请求（未用 `/F` 强杀），确认进程完全退出后才继续。

## 构建与包

- 版本保持 `0.4.3`（`manifest.json`、`thunderstore.toml`、csproj、`AutoMinerPlugin.Version` 四处一致，`plugin_version_literals` 核验 `ok=true`）；小版本测试更新未写入 `CHANGELOG.md`；未上传 GitHub / Thunderstore，未推送远端。
- 构建：`6f340578`（MVID 前 8 位），0.10.35.29659 真实程序集 `-t:Rebuild`，0 警告、0 错误。
- 主 DLL：`bin/Release/netstandard2.1/AutoMiner.dll`，440,832 字节，SHA-256 `f6205c4d9c6ae52a5628f5224b863cc59f9204a1b81984be3feee5bd9b60b4ae`。
- 完整包：[AutoMiner-0.4.3-dev-uipolish-6f340578.zip](../dist/AutoMiner-0.4.3-dev-uipolish-6f340578.zip)，2,429,261 字节，SHA-256 `43e53a32ef6eb28a08b721257f8afadf5443c765d34f4aec5ec1c58ed2418f75`。包内 6 文件齐全（`AutoMiner.dll`、`manifest.json`、`icon.png`、`README.md`、`CHANGELOG.md`、`assets/autominer-ui.png`），`README.md` 中英右栏说明已同步更新。

## 实现要点

- 新增纯几何类 `src/DepositMapLayout.cs`（不依赖 Unity，供 UGUI 与离线断言共用同一坐标源）：图高钳制 240–520、边距、左上图例/右对齐提示、三张卡片与连续比例条、三矿机固定槽位与右侧产量组互不重叠、底部提示留白 ≥14px、拟合缩放范围 `0.2–20`（最小宽度下也能容纳约 1410 m 跨度）、好看网格步长与标尺米数、比例条宽度守恒分配。
- 重写 `src/NativePanel.DepositMap.cs`（所有既有自测反射字段名与口径保留）：
  - 原生精灵三级查找（`UIRoot` / `game` 根节点 `Image` → `FindObjectsOfTypeAll<Image>` → `FindObjectsOfTypeAll<Sprite>`），取 `window-content-2/4`、`hex-bg-30`、`hex-border-up-30`、`sci-fi-deco-1`、`panel-8`、`ore-icon`，数字字体 `SAIRASB`；找不到才 fail-soft 回退普通矩形并一次性 Warn。普通 UI 材质避免洗色。
  - 右栏切角深青背板 + 原生色带标题栏（青色竖条、矿物图标、标题 `#编号`、`window-content-4` 矿点数量胶囊、跨度副标题、右上斜线装饰）；图面深底遮草色 + 四角青色 L 括号 + 主/次网格与原点十字轴 + 六边形 `N` 指北标 + 底部标尺带（比例尺、米制刻度、右端 `m`）。
  - 图下依次为图例行、三张状态卡（状态色左条、大数字、右下占比）、连续堆叠比例条（0 数量段宽 0 且隐藏）、口径说明、分隔线、已建/待建三固定槽位（`×0` 置灰对齐、已建白图标、待建蓝图标）与右侧产量/不计入说明、底部同位悬停提示。
  - 矿点按未覆盖→仅待建→已建顺序绘制（已建点置顶），悬停 `UIButton` 24×24；矿机圆环 `panel-8` 实色环 + 实物图标（大 44 环 / 小与油 38 环），已建白图标、待建蓝图标，供料与绑定写原生提示。

## 离线验证

- 全量离线检查：`AutoMiner offline checks: 24771 passed`（基线 24,525 + 新增 `Program.MapChecks.cs` 中 `CheckDepositMapPaneLayout()` 246 条：420/608/744 × 594–1000 不重叠、底部留白、图例与槽位框、投影矿机环避开指北徽章 ≥6px 与标尺带 ≥11px、网格步长与标尺宽度、堆叠条守恒且 0 项宽 0）。其中 `MinScale` 曾由 0.5 调至 0.2 并补齐 200/500m 步长与 100/200m 标尺候选，正是离线断言先抓出极宽跨度拟合越界后修正的。
- `MonoSmoke`：`Mono private validator available: True`，退出码 0（离线宿主未绑定 Unity 内部调用的提示为 `BUILD.md` 已说明现象，不启动游戏/Unity 场景）。

## 隔离实机（1600×900，静音，low-mic）

- 正式验收轮次：请求 `36c33c62894c439ca1e2fa1a35b64711`（留档 [tests/Live/out/36c33c62894c439ca1e2fa1a35b64711](../tests/Live/out/36c33c62894c439ca1e2fa1a35b64711/)）。
- 回执与报告：`run-info.json` 的 `state=PASS`、`exited_naturally=true`、`exit_code=0`、`errors=[]`、`main_build=6f340578`、`main_sha256` 与构建件一致、`private_probe_removed=true`、`configs_unchanged=true`；[selftest.log](../tests/Live/out/36c33c62894c439ca1e2fa1a35b64711/selftest.log) 为 `SUMMARY PASS=32 FAIL=0`（SHA-256 `4e53a558a70b3431ead0e684b31259af00f597a5a44803735b29ec2f042f2bd2`），探针 `AutoMiner.SelfTest.dll` SHA-256 `9a600ff954f847ce1018890443aa570b5321fc49eb798d0ced77733fdb441dba`。
- 关键断言原文：
  - `PASS live deposit map :: wide=True root=1544 table=870 pane=608x594 x=888 plot=576 points=6 states=0/0/6 title=铁矿脉 #01 tip=True`
  - `PASS live deposit map chrome :: native=[True,True,True,True,True] sliced=True tag=6 个矿点 font=SAIRASB north=True`
  - `PASS live deposit map readout :: shares=0%/0%/100% segSum=576/576 rateX=372 hintGap=14 slots=True`
  - `PASS live deposit map selection :: title=铁矿脉 #02 expected=#02 covered=0/0 selectedEdge=True`
  - `PASS live deposit map tri-state :: shown=True covered/pending/uncovered=1/0/5 dotRGB=1/0/5 activePts=6/6 miners=1/1 minerVisualOk=True shares=17%/0%/83%`
- 日志与保护：隔离 `LogOutput.log` 含唯一匹配的 `AutoMiner 0.4.3 ready; build=6f340578`，无原生精灵回退警告、无 AutoMiner Error/Fatal，`Player.log` 无 `Crash!!!`；受保护存档 1603 项前后一致（SHA-256 `370ea0043a7b02ef3342c32ff6624407069ccca4e568ce50467243cfa304306d`），配置未变，临时探针已移除；12 张整屏 PNG 记录哈希与尺寸全部匹配。只读 MCP `autominer_live_evidence` 返回 `ok=true, verdict=consistent`，`selftest_round` 返回 `ok=true, verdict=pass`。
- 实机整屏图（已复制入 `docs/previews/`，旧基线 `deposit-map-live-1600x900.png` 保留未覆盖）：
  - [deposit-map-beautify-live-1600x900.png](previews/deposit-map-beautify-live-1600x900.png)：初始选中铁矿脉 `#01`，6 个矿点全橙（`6 个矿点`、`范围 5.0 × 5.5 m`、卡 `0/0/6`、`0%/0%/100%`）。
  - [deposit-map-beautify-live-tristate-1600x900.png](previews/deposit-map-beautify-live-tristate-1600x900.png)：沙盒测试产生真实已建矿机后重开面板选中 `#01`，画面有 1 绿点 + 5 橙点、已建大矿机绿圆环与原版图标的实景矿机、卡片 `1/0/5` 与 `17%/0%/83%`、绿/橙双段比例条（0% 蓝段隐藏）、底部已建矿机第二槽高亮 `×1` 与 `已建理论产量 60/min`。
  - `ui_text_pixel_check` 对上述三态整屏图 14 个区域（标题、数量胶囊、副标题、图例、卡片标签/数字/占比、口径说明、矿机行、产量与底部提示）逐区检查墨迹像素全部通过（亮字对比像素 40–1244，阈值 100），排除「Text 有值但行高裁切不可见」的假绿。助手也已用肉眼回读全部实机整屏图与裁切，未见文字重叠或图标碰撞。

### 探针时序修正记录（诚实留档）

为拿到真实、不误导的实机图，本轮只迭代了独立探针 `SelfTestPlugin.cs`，**主 DLL 与已导入 TEST 的 ZIP 字节始终未变**（每次运行前都断言主 DLL SHA-256 仍为 `f6205c4d…`）：

1. 首次管线轮 `f24dc768ac954c1c8112b0f426c18e5b`（`31/31` PASS，64s）通过后才触发 TEST 导入。肉眼检查截图发现 `live-deposit-map.png` 与 `live-deposit-map-selected.png` 都拍成 `#02`：旧探针在同帧先调 `ScreenCapture.CaptureScreenshot`（帧末才抓屏）再调 `SelectDeposit`，属既有截图时序瑕疵。改为把切换选择放到独立 step `202` 后，轮次 `db35ad846318402cb83138bfb48257af`（`31/31` PASS）两张图分别真实对应 `#01` 与 `#02`。
2. 为补齐上轮「绿点与矿机图标未在实机画面逐色核对」缺口，在沙盒完成真实采矿施工后新增 `CaptureTriState` 阶段。中间轮 `00d7f34865fd4cff8468f93f25a3ac44` 虽数值断言通过（`32/32`），但整屏图拍到地面而非窗口：原因是旧 `OpenPanel()` 把 `RequestPanelOpen` 置 `true` 后未清回，而 MOD 每帧见到 `RequestPanelOpen` 就翻转 `intent.Main`，导致面板逐帧开关抖动。改为先清零 `RequestPanelOpen`、用 `intent.ToggleMainShortcut()` 纯意图开窗（与开局一致）并在截图后保留 20 帧再关窗，最终以 `36c33c62894c439ca1e2fa1a35b64711` 取得「窗口 `activeInHierarchy=true` + 三态数值断言全过 + 整屏图肉眼确认有窗有三态有矿机图标」一致通过的正式留档。中间轮的无效三态预览副本已删除。

## TEST 部署与脱机核验（2026-12-31 08:36）

- 导入严格排在隔离实机全绿之后（单线管线 `live → 严格核验 PASS/回执/日志/探针清理 → apply+verify`），不是未过实机测试就提前导入。`dist/auto-deploy.log` 已写入 `2026-12-31 08:36:00 ... verified {...}`。
- R2 包：`TTenYX-AutoMiner` `0.4.3`（`installMode: managed`）。ZIP：`K:\戴森球计划\【MOD】修改仓库\1.我的MOD\AutoMiner\dist\AutoMiner-0.4.3-dev-uipolish-6f340578.zip`。
- cache：`C:\Users\Administrator\AppData\Roaming\r2modmanPlus-local\DysonSphereProgram\cache\TTenYX-AutoMiner\0.4.3`。
- profile 插件目录：`C:\Users\Administrator\AppData\Roaming\r2modmanPlus-local\DysonSphereProgram\profiles\TEST\BepInEx\plugins\TTenYX-AutoMiner`。
- 备份事务：`profiles\TEST\_deploy_backups\TTenYX-AutoMiner\20261231-083600-0cmiu2az`。
- 脱机核验：
  - `r2_import_evidence`：`verdict=consistent`，dist 包 / cache / profile `plugins` 三方 6 文件逐字节 SHA-256 一致，条目版本 `0.4.3`、`enabled=true`。
  - `r2_offline_deploy_check`：`ok=true, verdict=consistent`，窗口可写、无阻塞进程，`live_files=6, old_files=0`（全部为正常 `.dll`，无 `.old` 残留），`source=copy`（复制非硬链接），`mods.yml` 未改写（SHA-256 `1dcb601f4d0f8469aacaf2d03042fc454e035d57f376d8d08585aee5604b2f6c`）。
  - `r2_entry_sanity`：`ok=true`，`name=TTenYX-AutoMiner`、`displayName=AutoMiner`、版本 `0.4.3`、cache/profile 图标与 manifest 正常、启用状态一致。

## 未覆盖边界与待确认

- 蓝色「仅待建」矿点与蓝色待建矿机圆环未在实机整屏图中出现：三态截图时沙盒可见矿簇的 `PendingCovered` 全为 0（最佳簇为 `1/0/5`）。蓝色在图例圆点、仅待建卡片色条、待建槽位蓝色图标、离线数据断言和 C# 颜色分支中覆盖，但未做真实蓝色点/蓝环的实机逐色截图。
- 空列表占位态（徽章卡 + `没有匹配的矿簇`）已完成代码实现与离线布局约束，本轮实机自测未切到空列表画面截图。
- 1680 精确设计宽：**已在用户 TEST 实机日志证实**（见下节 14:03 记录：`root=(1680.00, 781.00)`）。420 最小右栏宽、过窄回退 918 与气巨隐藏右栏仍由离线几何断言（420/608/744 宽度矩阵）覆盖；隔离实机整屏图画面为 1600×900 屏下 `1544` 窗宽、`608` 右栏（另有 `deposit-map-beautify-live-selected-1600x900.png`），未跑 3200×1800 右栏专项截图。
- 悬停提示核验了原生 `UIButton.tips` 的 corner/title/text，未用真实鼠标移入截图；按设计不支持缩放/拖动。
- **R2 GUI 验收待确认**：导入和核验全程 R2 未运行，未在 R2 界面做「列表名称/版本/图标」与「停用→启用往返（`.dll`↔`.old`）」操作；按规则待用户下次打开 R2 时确认（磁盘脱机结构与启用状态均已核验一致）。
- **TEST 实机加载已由 2026-12-31 14:03 日志证实**（取代 08:36 交付时「TEST 尚未加载新包」的状态）：
  - 08:36 导入完成时 TEST 未启动，`LogOutput.log`（mtime 08:33:48）仍是上次会话的 `build=40a42435`。
  - 2026-12-31 14:03:59 用户 TEST 会话写入的 `BepInEx\LogOutput.log` 已包含：`[Info   : AutoMiner] AutoMiner 0.4.3 ready; build=6f340578`；`panel opened: planet=1002, ready=True, root=(1680.00, 781.00), skin=(1680.00, 781.00), contentWidth=1632`；随后正常打开/关闭设置窗、执行密铺搜索与批量铺设（含 `reuse strict result ... built=2, covered=15/15`）。整份日志中 AutoMiner 无 Error / Warning / Fatal 行，无 `AutoMiner map native sprites partly unavailable` 回退警告；TEST 档内 `AutoMiner.dll` SHA-256 仍为 `f6205c4d9c6ae52a5628f5224b863cc59f9204a1b81984be3feee5bd9b60b4ae`。
- **`automine_build_stamp` 误报与修复（2026-12-31 沉淀阶段完成）**：08:36 及 14:04 时该工具把 `loaded_build` 报成 `a1d69e1f`（mismatch），根因是模块级 `STAMP = re.compile(r'ready; build=([0-9a-f]{8})')` 未限定日志来源标签，抓到了 `[Info   :ControlPanelPlus] [CPP] ControlPanelPlus 1.2.1 ready; build=a1d69e1f`。已在 `9.准则与参考/dsp-tools/automine_build_stamp.py` 修复为只匹配目标 `mod` 自身来源标签（`^\[[A-Za-z]+\s*:\s*<mod>\]` 内的 `ready; build=`），同一 MOD 多条 ready 行取最后一条，`mod` 名非法时拒绝。验证：单测 `test_automine_build_stamp` 由 7 项扩到 **11 项全过**；`tools_registry_check.py` `ok=True`；新启动 stdio 子进程实调 `tools/list`（含该工具）+ `tools/call` 对 TEST 返回 `ok=true, verdict=consistent, loaded_build=6f340578, recorded_build=6f340578`。**注意**：本会话（及未重载 MCP 的其它已运行 DSH 会话）内原先挂载的旧 MCP 进程已把旧模块载入内存，仍会返回旧正则结果；新代码在新 stdio 进程已生效，重载对应 MCP bundle 或重启 DSH 后所有会话统一走新代码。
- **流程与脚本沉淀**：新增 `tools/verify_then_deploy_test.py`（先隔离自测全绿再导入 TEST，禁止提前用 `package.py --test` 裸排队）与 `tools/test_verify_then_deploy_test.py`（11 项离线单测全过）；一次性 `.work/autominer-uipolish/` 残渣已清理。通用经验追加到 `9.准则与参考/MOD-SELFTEST.md` §13.4、`MOD-UI-设计模板.md` §10.5 及对应两个 skill。
- Git 边界：`1.我的MOD` 0.4.3 开发树在本轮前就有大量未提交 WIP，且本轮触及的 `NativePanel.DepositMap.cs`、`Program.MapChecks.cs`、`SelfTestPlugin.cs`、`README.md` 等文件与前序未提交改动共文件。按 `docs/交接与待办.md` 既有约定「不将原有改动混入提交」及 `接手操作规程.md`「未暂存改动勿动」的要求，本轮未做 `git add`/`git commit`（外层 `0.MOD设计目标/AutoMiner/计划书.md` 本身也是未跟踪文件，同样保留工作树状态）。新增文件与改动均完整保留在工作树中。
- 本轮仅部署到本地 R2 TEST，**未上传 GitHub 或 Thunderstore**。

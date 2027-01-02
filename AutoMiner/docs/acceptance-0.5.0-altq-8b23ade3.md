# AutoMiner 0.5.0 验收：Alt+Q 多任务队列与短桥接间距修复（8b23ade3）

2027-01-01 · 本地 TEST 开发构建，未上传。公开 0.5.0 仍是先前发布件；本轮不升版本号、不覆盖公开包。本构建同时包含上一轮 [矿机提示逐条轮播](acceptance-0.5.0-hud-20047145.md)（1 秒间隔、单行无句号）与本次改动。

## 一、Alt+Q 多任务队列

### 已确认并实现的规则

依据 [grill 拷问修订](../../../0.MOD设计目标/AutoMiner/计划书.md#L84-L110) 与用户认可的 [预览 v2](previews/altq-queue-preview-20270101-v2.png)：

- **范围**：大矿机与小矿机的单点 `Alt+Q` 共用同一个先进先出队列；原油萃取站保持即时执行；面板批量铺设、密铺规则不变。
- **顺序与容量**：连续 `Alt+Q` 按按压顺序排队，最多 16 个未完成目标；每个目标在按下时捕获矿簇、设备与当时规则，执行时重新读取最新现场校验。相同或重叠矿簇已在当前或等待队列中时忽略重复并提示，原顺序不变。
- **每目标 10 秒**：每个目标从开始搜索起最长约 10 秒；超时提醒并跳过，自动继续下一个。跳过计入已处理并单独显示跳过数；补电等待不计入搜索的 10 秒。
- **后台独立运行**：入队后不依赖面板、镜头或手持物品；打开面板、移动镜头、切换手持/工具不会取消或暂停。暂停、全屏菜单或窗口失焦时暂停，恢复后继续；切星球、读档或退出清空。
- **自动补电衔接**：每个目标正常完成后按「自动给矿簇补电」设置补电，补电结束再开始下一个目标。
- **进度与停止**：主面板底部显示队列标题「矿机队列 · 已处理 x/N · 跳过 y」、当前第几个目标及剩余数、进度条（已处理/总数）和「停止队列」；停止会取消当前目标及后续补电、清空剩余目标，保留已排建筑。队列运行或等待期间锁定「批量铺设」「密铺当前采矿机」「补齐电网」，停止或结束后恢复。
- **Esc**：不再打断 `Alt+Q` 搜索。搜索中不再显示「按 Esc 取消」。

### 实现位置

- 新增 [MiningQueue.cs](../src/MiningQueue.cs)：`QueuedMiner` 与泛型 `OrderedTargetQueue<T>`（FIFO、重复/容量检测、当前目标、成功/跳过/已处理计数、补电等待、10 秒累计与重置）。
- 新增 [AutoMinerPlugin.MiningQueue.cs](../src/AutoMinerPlugin.MiningQueue.cs)：`Alt+Q` 捕获入队、后台 tick、每目标开始/超时/完成/跳过、自动补电串接、停止、切星球/读档清理、面板队列任务与 HUD 提示。
- [AutoMinerPlugin.cs](../src/AutoMinerPlugin.cs)：插件改 `partial`；`LateUpdate` 改为后台队列 tick 并捕获新 `Alt+Q`，移除搜索时的 Esc 取消与异矿簇取消；停止按钮优先停止队列；批量/密铺/补齐电网与自动前往让路逻辑纳入队列；`Stop()` 清理队列与后续补电。
- [OreWork.cs](../src/OreWork.cs)、[OreWork.Reuse.cs](../src/OreWork.Reuse.cs)：背景持续条件、队列标签与进度文案。
- [PanelText.cs](../src/PanelText.cs)、[NativePanel.cs](../src/NativePanel.cs)：队列标题、进度和「停止队列」按钮。
- [Program.QueueChecks.cs](../tests/Program.QueueChecks.cs)（离线）与 [SelfTestPlugin.MiningQueue.cs](../tests/SelfTest/SelfTestPlugin.MiningQueue.cs)（隔离实机探针）。

### 实机截图

[队列运行中的主面板](previews/altq-queue-live-1600x900.png)（1600×900，979,522 字节，SHA-256 `0060132dae3dc66dbee4cf2c0c3e757c93215558a0a2935fe903c55ce8670637`）：已排入 2 个大矿机目标、当前第 1/2 个正在搜索，底部显示队列进度与「停止队列」；批量铺设、密铺当前采矿机、补齐电网三个按钮均为禁用态。截图来自本轮隔离实机，不是静态预览。

## 二、自动补电短桥接间距修复

### 根因

- 原版 `BuildTool_Click.cs`（0.10.35.29659，1562–1710 行）对电力节点、预建与同批预览要求间距平方不小于 12.25，即**至少 3.5 m**，否则以 `PowerTooClose` 拒绝。
- 电力感应塔（2201）`buildCollider` ext 为 `(0.3, 2.9, 0.3)`；旧规划净距 `footprint * 2.05 ≈ 0.87 m`，明显小于原版门槛。
- 两座需覆盖塔相距约 23 m，超过 22.5 m 的连接距离，桥接本应插入中间节点；旧步长 `0.94 * 22.5 = 21.15 m` 使中间节点距另一端仅约 1.85 m。规划因此放行，提交时被原版拒绝，表现为「计划 3 个塔、实排 2 个，index=2 `PowerTooClose`」，两塔未互连。

### 修复与验证

- [PowerWork.cs](../src/PowerWork.cs) 增加 `NativePowerNodeSpacing = 3.5f`、`PlannedNodeSpacingMargin = 0.2f`、`PlannedClearance(footprint) = max(3.7, footprint * 2.05)`；`TooCloseToPlanned` 与 `Gather` 最大空间查询统一使用该净距。卫星配电站自身 10 m 间距不变。
- [Program.PowerChecks.cs](../tests/Program.PowerChecks.cs) 增加 2 项阈值断言。
- 实机夹具 `power short bridge spacing`：围绕现有真实塔搜索可用地面，两个覆盖塔相距 23.00 m；修复后一次规划成功，`attempts=1 success=True nodes=3 sites=1 connected=True ab=23.00 ac=21.15 bc=4.96 anchor=0`，中间节点距目标塔 4.96 m，高于原版 3.5 m 门槛。
- 原有真实提交/并网回归 `power merge` 仍通过：`beforeNets=1 afterNets=1 nodes=4 sites=2 committed=2 failed=0 missing=0`。

## 三、离线与隔离实机

- 离线检查：引用本机 0.10.35.29659 正式程序集重建主件与探针，**0 警告、0 错误**；**`25058 passed`**。新增队列顺序、重复/重叠、容量、10 秒超时与跳过进度、补电等待不累计超时、面板队列任务、停止汇总，以及 IL 接线断言（`LateUpdate` 调 `TickMiningQueue`、无 `get_Escape` / `PointsToAnotherDeposit`、`StopPanelTask` 调 `StopMiningQueue` 等）。
- 主 DLL：`AutoMiner/bin/Release/netstandard2.1/AutoMiner.dll`，463,360 字节，SHA-256 `078689756adbf037715cb6df99083a0d8e284576331fd023fd86e2d59cc57999`，构建/MVID `8b23ade3`。
- 探针：`AutoMiner.SelfTest.dll`，129,024 字节，SHA-256 `c3583e2e05001f600ccb12bf5f595047c5ad8302e35383fbc31c0ad222e7b659`。
- 隔离实机（1600×900 静音、独立沙盒内存场景、不读玩家存档）：请求 **`f2564a744066486a944f173bbf28013f`**，[原始断言](../tests/Live/out/f2564a744066486a944f173bbf28013f/selftest.log) **`PASS=77 FAIL=0`**，构建 `8b23ade3`。只读 `autominer_live_evidence` 返回 `consistent`，8 项绑定检查（路径、自然退出、启动/报告、受保护存档、截图、稳定回执等）均通过，`report_sha256=bfe9c821836fc6f293e3d63ba76dcac566b369677da1f1f1e5300121097f2b09`。`run-info.json`：`exited_naturally=true`、`exit_code=0`、`configs_unchanged=true`、`private_probe_removed=true`；1,609 项受保护存档文件未变（清单哈希 `8872de07...`）；完成时间 `2027-01-01T13:01:55.275+00:00`。
- 队列实机断言（日志 70–76 行）：
  - `queue duplicate target ignored`：当前搜索中重复 `Alt+Q`，仍为 1 个目标、0 个等待。
  - `queue accepts second Alt+Q target`：加入第二个目标后当前仍在搜索第 1 个，`outstanding=2 pending=1`。
  - `queue panel running state`：移出手持物、清空指令并打开主面板后队列仍在运行；标题「矿机队列 · 已处理 0/2」，状态「第 1/2 个：正在搜索 石矿脉 · 大矿机（剩余 1 个）」，停止按钮为「停止队列」；批量、密铺、补齐电网按钮均不可交互。
  - `queue timeout skips and advances`：对当前队列状态注入 10 秒后，当前目标超时且未排任何矿机，自动开始第 2 个目标（`processed=1/2 skipped=1`）。
  - `queue skip shows current progress`：面板标题「矿机队列 · 已处理 1/2 · 跳过 1」，状态进入「第 2/2 个：正在搜索 石矿脉 · 大矿机」。
  - `queue panel stop clears queue`：调用停止按钮绑定的同一方法 `StopPanelTask` 后，队列和当前 job 清空、进度/停止条隐藏、批量按钮恢复可用，已有建筑保留。
  - `queue multi-target FIFO success`：把两个小矿机目标排入队列后放下手持物并清空指令，在 `autoCoverGrid=true` 下依次完成并自动补电：`success=2/2 skipped=0 firstGroup=10 secondGroup=8`；`LogOutput.log` 记录第一个目标排 10 台 → 补电规划/提交 → 第二目标排 8 台 → 补电 → 队列完成。
- 回归：短桥接、电力合并、原有铺矿/旋转/面板/提示等断言全部通过；HUD 提示样例已改为当前队列搜索文案「正在搜索矿机位置 · 同矿簇重复按键不会重算 · 最长约 10 秒」，4 条提示在 `0.04 / 1.01 / 2.02 / 3.03 s` 出现、同时最多 1 条。

### 验证边界（如实记录）

- 隔离实机是私有内存沙盒 + 合成按键/光标回放，不是实体键鼠或玩家存档；热键回放阶段把后台焦点检查映射为「可运行」，不等于在真实窗口失焦时验证暂停。
- 队列搜索/铺设/自动补电/面板进度/停止均走真实 `OreWork`、原版校验与 `PowerWork`；**未实际按 Esc 打断队列**，Esc 不再打断由 IL 断言与代码路径核对。暂停、全屏菜单、失焦的暂停/恢复、切星球/读档/退出清空队列未跑专项实机，只由 `QueueCanRun` / `QueueWorldStillCurrent` / 清理路径与离线断言覆盖。
- 私有窗口无法获得真实前台焦点，面板停止按钮通过调用其绑定的 `StopPanelTask` 验证；已核对按钮文案、可见性、可交互性及批量/密铺/补齐电网禁用态，但**未做真实鼠标点击**。
- 10 秒超时是在核对当前队列状态后向队列模型注入 `Advance(10f)` 触发，不是实际等待 10 秒；正常搜索约数百毫秒。
- 实机队列夹具验证了大矿机两目标排队（含重复、跳过、停止）与小矿机两目标完成及自动补电串接；`Alt+Q` 最多 16 个目标、队列满提示与跨星球清理未逐一实机复现。
- 本轮未在完整 TEST 24 包同装环境中启动验证，也未打开 r2modman 做界面停用/启用往返；下次启动 TEST 才会加载新构建。

## 四、打包与 TEST 导入

- 完整开发包：[AutoMiner-0.5.0-dev-altq-8b23ade3.zip](../dist/AutoMiner-0.5.0-dev-altq-8b23ade3.zip)，2,439,825 字节，SHA-256 `28cdd7230834dc06968df58116855df265d3b1d0fd6b17becd0b9add0cf77ba5`；含 `AutoMiner.dll`（`078689...`）、`manifest.json`、`icon.png`、`README.md`、`CHANGELOG.md`、`assets/autominer-ui.png` 6 个文件，包内 DLL 与构建件逐字节一致。
- 2027-01-01 21:02:09–21:02:10，自动部署器完成 TEST 直写导入并 `verified`，见 [自动导入日志](../dist/auto-deploy.log#L19-L21)；备份事务 `...\profiles\TEST\_deploy_backups\TTenYX-AutoMiner\20270101-210209-b1q8zfv5`。`pending-test.json` 已不存在。
- 只读核验：`r2_import_evidence` 为 `consistent`，ZIP / cache / TEST 插件目录 6 文件逐字节一致、版本 `0.5.0`、条目启用；`r2_offline_deploy_check` 为 `consistent`（窗口无 r2modman/DSPGAME 占用，AutoMiner 6 文件复制、无缺件/多件/差异；全档另有 2 项与 AutoMiner 无关的旧提醒）；`r2_entry_sanity` 为 `ok`（名称 AutoMiner、版本 0.5.0、图标/缓存齐全）。
- `mods.yml` 未被写入（SHA-256 `13ae3b9fed657cdac5f3028efe740db528af6cdfbb8c463f2336e39967bd9b29`），`TTenYX-AutoMiner` 条目保持 `online_source: true`，实际 DLL 已是本地开发构建 `078689...`，与线上 0.5.0 的 `87d926df...` 不同。
- **上传 / 部署分开**：本轮仅本地打包并导入 TEST，**未上传** Thunderstore、未 push GitHub、未打标签、未改公开 0.5.0 的 `dist/AutoMiner-0.5.0.zip` 或发布树；R2 界面名称/图标与停用→启用往返仍待用户下次打开确认。

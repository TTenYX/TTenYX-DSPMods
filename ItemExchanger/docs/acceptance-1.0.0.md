# ItemExchanger 1.0.0 验收记录

> 发布定稿（2026-12-20）：用户确认对外首发版本号改为 **0.1.0**。以下验收内容不变；文中旧 `1.0.0` 路径、哈希与日志为改号前记录。

日期：2026-12-19
构建：Release / netstandard2.1
计划基线：`0.MOD设计目标/以物换物MOD/流速交易计MOD计划书.md` v1.1

> **实机复核与 UI 改版（2026-12-19）**：此前的前台并行路径、真实异步跨帧竞态、堆叠上限均已修复并验证；最新构建完成顶部布局、过滤图标后的两行「物品单价 / 数值」且数值字号更大、原版青框折角悬浮提示、标题切换与官方改名（物品兑换器 / Item Exchanger）。**最终交互见文末「最终交互」：顶部「启用物品兑换器」启用兑换 UI；下方另有 MOD 自有模式勾选框，普通存档不显示沙盒方框，沙盒顶部启用后由 MOD 模式框替代沙盒方框；只有勾选下方 MOD 模式框后模式才生效，并默认消耗；蓝白拨钮切生成。** 最新交互回归 **26 PASS / 0 FAIL**。

## 已完成

| 项目 | 结果 |
| --- | --- |
| Release Rebuild | 0 警告 0 错误 |
| 离线逻辑检查 | `SUMMARY PASS=38 FAIL=0`（新增 180 tick 生成 90 个、消耗 360 个的节拍模拟） |
| 完整包 | `dist/ItemExchanger-1.0.0.zip`，5 个文件，ZIP SHA-256 `a4f01efcd0aa069436ba1349d12a3ac37ad375985b38f75d05c3ea5518befb61` |
| DLL | 43,520 字节，SHA-256 `e3598e98828afd42e15df7e24faebe94d785205bc2449ad1eee46a0a69845bc4` |
| R2 TEST 直写导入 | `TTenYX-ItemExchanger` 1.0.0，`enabled: true`，cache/插件目录/ZIP 逐文件一致 |
| 启动加载烟测 | 最新轮日志显示 `ItemExchanger v1.0.0 ready; build=0f1a717b; priceTable=1218-confirmed; priceCount=175`，runtime 与 UI 两组补丁均注册，无 ItemExchanger 异常 |

## 正常菜单流程烟测：PASS

- 预加载门槛修复：临时烟测最初只等 `uiMainMenu.active` 就调用 `DSPGame.StartGame`，此时 `VFPreload` 尚未完成，`GameMain.Awake → GPUInstancingManager.Init` 在 `LDB.models` 未就绪时发生 `NullReferenceException`，随后出现 `GameCamera.Logic` 异常循环。**根因是烟测启动得过早，不是 ItemExchanger 的代码路径。**
- 烟测改为等待 `VFPreload.dbDone` 且主菜单可操作后才按原版菜单流程加载存档副本（并保持 `GameSave.dontSaveToLastExit = true`）。修复后两次完整烟测均不再出现 `GPUInstancingManager.Init` / `GameCamera.Logic` 异常。
- 使用一次性存档副本（源 `_autosave_0.dsv`）分别做沙盒存档（`sandbox=True`）与强制普通模式（`GameMain.sandboxToolsEnabled=false`，仅内存中的一次性副本）烟测：
  - 沙盒：18 PASS / 0 FAIL。`启用物品点数兑换` 新勾选项创建、文案正确、余额文字 `共享点数 0` 可见；生成模式写入 `period=3600, targetCargoBytes=18000`，切换消耗模式写入 `period=60, targetCargoBytes=1200`。
  - 普通：21 PASS / 0 FAIL。未勾选时原生生成/消耗控件隐藏；勾选后显示控件与余额；生成/消耗两个预设同上正确写入；取消勾选后控件隐藏且 `spawnItemOperator=0`。
- 烟测报告与日志：`artifacts/smoke-sandbox-report.txt`、`artifacts/smoke-sandbox-log.txt`、`artifacts/smoke-normal-report.txt`、`artifacts/smoke-normal-log.txt`。
- 烟测只读取原存档；临时烟测源码、测试插件及临时存档已删除；原 `_lastexit_.dsv` 的大小、mtime 与 SHA-256 与测试前一致，自动存档源文件未被写入。

## 交易运行时烟测：14 PASS / 0 FAIL

- 在一次性存档副本中取一块实体数为 0、蓝色带速（`belt.speed=2`）且监测点前后安静无货的传送带作为夹具，使用真实已有流速监测器与真实游戏对象；只在内存中把该监测器的供电网络 `consumerRatio` 置 1.0，不改磁盘存档。
- 通过反射调用成品内真实静态账本，直接调用真实 Harmony 已挂的 `CargoTraffic.MonitorGameTick()` 驱动运行时（未用离线桩替代交易逻辑）：
  - 消耗：向扫描区插入 2 个电路板（整数单价 5），余额 `1000 → 1010`。
  - 未定价物品：插入 1 个 ID 9999 的货物，货物被移除且余额保持 `1000`。
  - 生成与部分余额：余额设为 `7`，生成过滤设为电路板（5 点/个）；写入一次生成后余额变为 `2`，未生成第二个、未欠账。
- 报告与日志：`artifacts/smoke-transaction-report.txt`、`artifacts/smoke-transaction-log.txt`。
- 烟测运行在无人值守窗口，模拟可能被后台暂停，因此没有把实时 180 tick 的速率观测作为断言；该条仅留存为 INFO。
- 节拍算法补证（离线纯逻辑）：固定输入功率 1.0 下，生成按 3600 刻 / 目标 18000 跑 180 tick，累计写入 90 个、每个单件；消耗按 60 刻 / 目标 1200、模拟每 2 tick 到达一堆 4 件蓝带货物，180 tick 累计移除 360 个。结果为 1800/min 与 7200/min 的节拍模型通过；这不代替真实带动物流观测。

## 修复轮：生成货物、文本高亮、统计面板写入

用户实机反馈三项：

1. **勾选兑换后生成货物不生效，取消勾选后原版沙盒生成成功**：根因是首版生成只允许写入完全为空的货物位，遇到已有同过滤物品堆叠时直接放弃插入；点数满时也不扣点，表现为整项失效。修复为沿用原版沙盒节奏：按带速与目标速率计算本刻批量上限（1~4），空位按批量插入；已有同过滤物品堆叠时补到该批量上限；仅对实际插入数量扣点，满堆叠、堵塞或不满足供电阈值时不插入也不扣点。
2. **提示文本高亮**：新标签和余额文字不再沿用克隆自原生生成提示的高亮材质/字重/颜色，改为复制普通「货物过滤」标签的字体、样式、材质和颜色。
3. **统计面板写入**：参考 `DarkFogWorkshopPatch.cs` 的 `RegisterProduce` / `RegisterConsume`，写入 `GameMain.statistics.production.factoryStatPool[factory.index].productRegister[itemId]` 与 `consumeRegister[itemId]`，按数组分别加锁；只在真实插入/移除后按实际数量写入。

修复第一版（DLL `79947017…`）的实机烟测为 23 PASS / 0 FAIL；之后按原版 `maxBatch` 校正补堆上限并重新构建部署，当前哈希见上表，最新轮日志 `build=21c8c1dc` 已加载。

### 修复轮实机烟测：23 PASS / 0 FAIL

- 一次性 `_autosave_0.dsv` 副本、真实已有监测器、安静蓝带、强制满供电后直接驱动已挂 Harmony 的 `CargoTraffic.MonitorGameTick`；验证完退出并清理临时插件与临时存档。报告：`artifacts/smoke-fix-report.txt`、`artifacts/smoke-fix-log.txt`。
- 消耗统计：插入 2 个电路板，余额 `1000→1010`，`consumeRegister[1301]` 增量 `2`。
- 未定价消耗：插入 ID 9999 一个，货物被移除、余额保持 `1000`、`consumeRegister[9999]` 增量 `1`。
- 生成补堆：在记录点已有 2 个同过滤电路板时，两次 `MonitorGameTick` 后堆叠 `2→3`、余额 `100000→99995`、`productRegister[1301]` 增量 `1` —— 修复「有货带段生成不生效」。
- 满堆保护：把该堆叠置 4 后再驱动两次，仍为 4、余额保持 `100000`、`productRegister[1301]` 增量 `0`；不插入不扣点不写产出。
- 修复后仍未实机测：真实前台长时带动物流的 1800/min / 7200/min 吞吐与堆叠形态、跨存档重进保持、多监测器同刻顺序。

### 自主循环探针结果（当前 DLL `b66e11ee…` / build=21c8c1dc）

| 轮次 | 结果 |
| --- | --- |
| 1 | 22 PASS / 2 FAIL；序列化、0.05 供电门控、半供电 0.25/tick、新放置清除旧状态通过；夹具为绿带，节拍未达 90 且堆叠到 4 |
| 2 | 夹具无 speed=3 蓝带，仅 7 PASS；不记产品失败 |
| 3 | 夹具升级后路径速度未真正改变，仅得 19 件；单堆叠通过 |
| 4 | 选真实蓝带但 Upgrade 的 NRE 残留，节拍仅 37 件；单堆叠、统计一致性及前序门控仍通过，无新吞吐证据 |
| 5 | 清空任意蓝带缓冲时 watchdog 超时，无新证据；日志无 ItemExchanger 异常 |
| 6 | **16 PASS / 0 FAIL**：合成蓝带 CargoPath（length=1200、chunks speed=5），真实 `CargoPathsGameTickSync + MonitorGameTick` 180 刻生成 90 件、90 个 cargo、maxStack=1、扣款 392040、产出统计 +90；消耗 180 刻移除 360 件、消耗统计 +360、余额 +1800 |
| 7 | **22 PASS / 0 FAIL**：双监测器共享池同刻顺序。monitor1（id=1）生成排队时余额 0；monitor2（id=2）消耗 1 个量子芯片（1503，单价 4356）立即入账；末尾结算让 monitor1 生成 1 个并扣 4356，最终余额 0、产出统计 +1、消耗统计 +1、路径仅剩生成单堆叠 1 件；重置后序列化往返保留两个启用键与余额 0 |
| 8 | 首次路径写成 `.dsv.moddsv`，探针检查失败（产品侧车已生成 294 字节）；修正为基准名 + `.moddsv` 后重跑：**两阶段各 11 PASS / 0 FAIL**。首次启动在一次性副本上设余额 12345、启用真实监测器并调用 `GameSave.SaveCurrentGame` 返回 true，生成 `.dsv` 6,737,082 字节与 `.moddsv` 294 字节；第二次全新进程载入该副本，余额仍为 12345、同一真实监测器启用状态为 true |

第 4、5 轮曾连续两轮无进展而停止；用户要求继续后，第 6、7、8 轮均取得新证据并重新开始计数。第 1–4 轮证据：`artifacts/residual-probe-round{1,2,3,4}-report.txt`；第 5 轮：`artifacts/residual-probe-round5-report.txt`、`artifacts/residual-probe-round5-log.txt`；第 6 轮：`artifacts/synthetic-blue-probe-round6-report.txt`、`artifacts/synthetic-blue-probe-round6-log.txt`；第 7 轮：`artifacts/two-monitor-probe-round7-report.txt`、`artifacts/two-monitor-probe-round7-log.txt`；第 8 轮：`artifacts/disk-persistence-probe-round8-report-phase1.txt`、`artifacts/disk-persistence-probe-round8-report-phase2.txt`、`artifacts/disk-persistence-probe-round8-log.txt`；首次探针路径错误的原样报告保留于 `artifacts/disk-probe-round8-report-phase1.txt`、`artifacts/disk-probe-round8-report-phase2.txt`。

当前构建已通过：存档数据序列化往返、真实存档落盘后全新进程重进（余额与启用状态保持）、0.05 供电门控与恢复、0.5 供电生成累积 0.25/tick、新放置清除旧启用状态、满功率生成 1800/min 与单堆叠形态、满四堆叠供给下消耗 7200/min、逐件扣点/入账及消耗/产出统计写入、同刻“先全部消耗入账、后按顺序生成扣款”的双监测器共享池顺序。

第 6 轮夹具边界：CargoPath 是进程内新建并挂到真实监测器的合成蓝带，真实 `CargoPath.Update` 与 Harmony 运行时路径均执行；生成物品 1503 原件单价 4356，消耗用电路板 1301 单价 5。消耗供给是每刻在扫描入口投放一堆 4 件，使运行时始终有满四堆叠可消耗；它不是前台自然运行的实体带画面验证。

第 7 轮夹具：monitor2 通过 `NewMonitorComponent` 新建并绑定同一合成蓝带，共享 monitor1 的供电网络；消费种子 1 个量子芯片刻意放在同一刻扫描区。该轮验证的是结算顺序与共享池，不代表带电实体建筑外观或磁盘重进。

第 8 轮夹具：使用原版 `GameSave.SaveCurrentGame` 写入一次性 `ItemExchangerDiskProbe.dsv`，第一次启动故意不复制源 `.moddsv`，由 DSPModSave 新建 294 字节侧车；退出后第二次启动全新进程载入同一文件。原 `_autosave_0.dsv` 未写入，临时副本与探针已清理。

## 前台多线程实机复核（当前构建 `9fab8fc7…`）

### 根因

- 正常前台工厂逻辑走 `GameLogic._monitor_parallel → MonitorComponent.InternalUpdate`（多线程 worker），不调用 `CargoTraffic.MonitorGameTick`。首版在 `InternalUpdate` 后只把生成监测器加入队列，却只在 `MonitorGameTick` 的 postfix 冲刷 → 前台生成的整个结算步骤从未执行；取消勾选后转走原版免费分支，所以原生生成正常。
- 消耗入账/统计的写入也不应依赖串行测试结论；生成从未发生时，`productRegister` 自然无数据。统计 `FactoryProductionStat` 每刻先清寄存器、后由 `GameTickStats` 消费，所以生成冲刷必须发生在统计结算之前，不能拖到整帧 LateUpdate。

### 修复

- 新增 `GameLogic.LogicFrame` prefix/postfix 作为整刻边界：prefix 清理待结算队列并重置并行计数；postfix 只做安全兜底冲刷。
- 待生成项改为线程安全队列，记录 `(CargoTraffic, monitorId)`，支持同刻多个工厂的同号监测器；`OnMonitorUpdated` 在 worker 上只入队。
- 串行 `GameLogic.FactoryCargoTrafficMiscGameTick` postfix 冲刷；多线程 `GameLogic.FactoryCargoTrafficMiscGameTick_Parallel` 记录每个 worker 进入/退出，最后一个 worker 退出时（任务2300 的 phase barrier 之前、统计任务4001之前）统一冲刷，保持「先全部消耗入账、后按顺序生成扣款」。
- 直接调用 `CargoTraffic.MonitorGameTick()` 的旧串行烟测入口保留兼容：不在真实 `LogicFrame` 内时由 MonitorGameTick 首尾负责清队/冲刷。
- `ExchangeSaveData` 的余额、启用键集合全部加锁（`Balance` 改为受锁后备字段），适配多线程 worker 与 UI 主线程并发读写。

### 真实 `GameLogic.LogicFrame()` 多线程回归：15 PASS / 0 FAIL

- 日志实读 `threadManager.enabledWorkerThreadCount=31`、`factory.index=1`、`monitor=1`。一次性副本内隔离工厂无实际供电，探针把该测试 consumer 临时改接 `netPool[3]` 的满供电合成网络（`netCursor=3`、不参与真实电网求解），其余全部走真实逻辑帧与真实 `CargoPathsGameTickSync`。
- 诊断计数实读：`LogicFrames=243`、`ParallelEnters=7533`（243×31）、`ParallelExits=7533`、`ParallelFlushes=243`、`Queued=204`、`Drained=204`；证实每个 worker 的并行监控阶段都进入补丁并由最后一个 worker 冲刷。
- 生成回归：`Queued` 中 204 个启用刻，期望 `204/2=102` 件；实测 `inserted=102`、扣款 `444312=102×4356`、累计产出统计 `producedStatDelta=102`、路径 102 个 cargo / 102 件 / `maxStack=1`；末刻 `productRegister[1503]=1` 已完成统计消费。
- 消耗回归：180 次真实 `LogicFrame` 满四堆叠供给，实测累计消耗统计 `+360`、余额 `1568160=360×4356`；`consumeRegister` 被真实统计任务正常消费清零，累计统计保留。
- 报告：`artifacts/parallel-tick-probe-round9-report.txt`、`artifacts/parallel-tick-probe-round9-log.txt`；无电夹具首次为 0 的调试报告：`artifacts/parallel-tick-probe-debug-report.txt`。
- 此前第 1–8 轮的直接 `MonitorGameTick` / 合成路径结果只能证明串行算法与序列化，不足以证明前台多线程生效；保留为历史记录，不再作为生产/统计可用的依据。

## 第二次实机复核：真实异步竞态与沙盒堆叠（当前 DLL `6fa2b388…` / build=0f1a717b）

- **更正上一轮测试偏置**：第 9 轮真实 LogicFrame 回归把 `sandboxToolsEnabled` 强制设成了 `false`；用户实际存档是 `sandbox=True`。该设置只是旧探针为隔离普通模式留下的，不应在后续回归沿用。新增探针不再强制关闭；带 `sandbox=True` 的同步控制回归为 8 PASS / 0 FAIL，证明沙盒标志本身不是阻断。
- **跨帧竞态（真实主因）**：上一版 `BeginLogicFrame` 在进入下一逻辑刻时提前清空 `_parallelDone` 与队列。真实异步运行中主线程可能先进入下一帧，而上一帧 worker 尚未退出；后到的 worker 计入被重置的计数，待结算生成项被丢弃。手写同步循环中主线程恰好比 worker 慢，掩盖了该 bug。修复：整刻前缀不再清零计数/队列；改为滚动计数，每累计 `threadCount` 个 worker 退出时清零并冲刷该刻队列；`EndLogicFrame` 也不得提前兜底冲刷。串行路径仍由工厂遍历 postfix 冲刷。
- **生成堆叠**：对已有同过滤物品的堆叠恢复原版单格上限 4；空蓝带仍逐空位插入，单堆叠 1800/min。
- **真实异步回归（不手动调 LogicFrame，游戏自己的 FixedUpdate 运行）**：`AsyncSandboxProbe` 在真实 `sandbox=True`、`enabledWorkerThreadCount=31` 下等待实际 `LogicFrame` 计数增加 180。结果 **11 PASS / 0 FAIL**：`queued=180, drained=180`；实插 90 件（0.5 件/刻）；累计产出统计 +90；路径上 90 件 / 90 cargo / maxStack=1；操作符恢复为1。报告：`artifacts/async-sandbox-probe-report.txt`。
- **自动部署**：`tools/package.py` 打包后拉起无窗口等待器；用户退出 DSPGAME 时，等待器在 r2modman 保持开启条件下自动同步 cache/profile 并核验成功，日志 `tools/auto-deploy.log` 记录 `AUTO-DEPLOY OK ... dll_sha256=6fa2b388…`；R2 脱机核验 True。临时探针/临时存档已清理。
- 仍需用户在真实存档前台复核这次新构建；这是当前唯一未完成项。

## 尚未验证

## UI 首轮改版落地与实机回归（历史 DLL `ed275503…`，随后按用户反馈修订）

- **去高亮与命名**：新标签用原版普通标签字体/材质/颜色；官方中文名「物品兑换器」、英文名「Item Exchanger」；代码文案「启用物品兑换器」；README/manifest 描述/计划书已同步。
- **布局**：新 MOD 复选框克隆组移到顶部空白红框区，共享点数与其右侧红框区固定间距并垂直居中；未勾选时余额 Text 隐藏。点数不足沿用橙色提示（如 `共享点数 0 · 生成需 1/个（点数不足）`）。
- **交互**：勾选后自动选择生成模式并套生成预设；隐藏原版方形勾选图，但保留 `spawnText` 模式文字与蓝白 `spawnSwitch` 切换生成/消耗；取消勾选恢复原版方框显示和原生标题（普通模式还会恢复 op=0；沙盒保留原模式状态）。整体退出交换后原版控件恢复。
- **标题**：只改当前监测器窗口标题 Text；勾选后换为「物品兑换器」（英文环境 `Item Exchanger`），取消恢复缓存的原版标题（`流速监测器`），不改本地化表、不影响其他窗口。
- **悬浮提示**：在 MOD 复选框对象上添加 `ExchangeHoverTip`，悬浮时用原版 `UISimpleGeneralTip` 预制体（dashboard general tip）创建黑底青框橙标题气泡；标题「启用物品兑换器 · 物品兑换器 MOD」，正文说明 MOD 共享点数回收/生成、过滤/周期/目标流量与不足规则；退出或语言变更关闭并刷新。
- **实机 UI 回归（一次性沙盒副本、真实打开 UIMonitorWindow，强制 sandboxToolsEnabled=true 走用户实际路径；先 Reset 存档态）**：**35 PASS / 0 FAIL**。关键数值：未勾选组归一化 `x=0.265, y=0.824`；已勾选标签右缘与点数左缘 gapN=0.0237，点数左缘归一化 balXN=0.543（位于右红框）、垂直偏差 vertN=0.0021。实测标题/余额显隐/原版方框显隐与恢复/默认 op=1/蓝白开关保留/悬浮标题正文/退出隐藏/取消恢复全部通过。
- 报告：`artifacts/ui-layout-probe-v3-report.txt`；临时探针与临时存档已清理。

## UI 最终修订与实机回归（DLL `fb0dba92…`，其后的过滤物品单价补充见下节）

- **生成/消耗改为显式模式闸门**：顶部「启用物品兑换器」只启用点数账本并改标题，不再自动把 `spawnItemOperator` 设为1；恢复原版模式方形勾选框显示。顶部已勾选但原版模式框未勾时实测 `op=0`、原版方框可见且未勾、蓝白开关隐藏、余额旁无生成信息。单独勾选原版模式框后进入 `op=1` 并套生成预设，蓝白开关才出现；拨到消耗为 `op=2`；取消原版模式框回到 `op=0`、开关与生成提示隐藏。整体退出交换仍在沙盒保留原模式状态、普通模式归0。
- **余额与生成信息分离**：顶部余额 `Text` 只显示 `共享点数 N` 并保持普通色，不再拼接生成价格。另建 `flow-trade-generate-hint` 文本挂在原版拨钮旁，余额不足且生成模式时显示橙色 `生成需 {单价}/个（点数不足）`；消耗模式、模式未选、顶部未勾时隐藏。实机几何：`switchRightN=0.709, hintLeftN=0.726, hintRightN=0.989, centerDyN=0.0000`，确有右侧间距、垂直居中且不越出窗口。
- **悬浮提示改为真正的原版青框折角样式**：原 `UISimpleGeneralTip`/`dashboard-simple-tip` 是纯黑矩形，已弃用；`ExchangeHoverTip` 改用 `UIButtonTip.Create`（`UIButtonTip` 预制体），并把提示框按画布缩放放在顶部复选框下方。实机截图确认黑底、青色折角边框、橙色粗标题、白色正文与原版模式提示一致；标题「启用物品兑换器 · 物品兑换器 MOD」，正文说明点数回收/生成、过滤/周期/目标流量和不足规则；移出或语言变更关闭。
- **最终一次性实机探针**：存档副本先 `Reset()` 并显式将夹具监测器 `SetSpawnOperator(0)`（纠正首轮夹具沿用真实旧 op=1 的 4 个假失败），`sandboxToolsEnabled=true`，真实打开监测器窗口、切换 UI 控件、调用原版点击入口及悬浮事件。**36 PASS / 0 FAIL**。报告 `artifacts/ui-finish-probe-report.txt`；真实运行截图 `artifacts/ui-finish-tooltip.png`、`artifacts/ui-finish-tooltip-crop.png`、`artifacts/ui-finish-generate.png`、`artifacts/ui-finish-generate-crop.png`（截图中的 BpToolOpt 冲突提示是其它已装 MOD 的弹窗，不属于本 MOD，截取本窗口左侧即可核对样式/布局）。临时探针及临时存档已清理，R2 sanity 为 True。
- **关于原版顶部 `3600.0`**：它是 `cargoFlowImageMaxText` 的图表纵轴最大值，由蓝带速度、预估堆叠数计算（此例约 `5×60×2×6=3600`）；并非目标流量（下方 `1800.0 个`）也不是当前流量（右侧 `0.0`）。本 MOD 未改该原版读数，用户确认无需处理。

## 过滤物品点数信息（当前 DLL `35143372…`）

- 用户反馈：选中过滤物品后，物品的点数单价显示在过滤图标后方。新增独立 `flow-trade-filter-price` 文本，位于原版 `cargoFilterButton` 图标右侧；顶部余额仍只显示「共享点数 N」，生成不足的橙色提示仍留在拨钮右侧（DLL `fb0dba92…` 已完成显式模式闸门、拨钮右侧提示与原版 `UIButtonTip` 青框提示，36/0）。
- 显示规则：顶部兑换已启用且 `cargoFilter != 0` 时显示选中物品的整数单价，如 `24 点/个`（英文 `24 pts`）；有过滤但未定价显示「未定价 / Unpriced」；未启用或没有选择物品时隐藏。生成/消耗两种模式下都保留，价格均由 `PointRules.GetUnitPrice(cargoFilter)` 动态读取。
- 一次性真实 UI 探针 **16 PASS / 0 FAIL**：夹具滤波 ID 6002，实际读出 `24 点/个`、`preferredWidth=41`；过滤图标右缘归一化 `.322`、单价标签左缘 `.336`、标签布局框右缘 `.451`、原版模式框左缘 `.455`，垂直偏差 `0.0000`；未勾选隐藏、勾选显示且顶部余额不含价格后缀、生成/消耗都保留、消耗时生成不足提示隐藏、取消兑换后隐藏。报告 `artifacts/ui-filter-price-report.txt`；临时探针和临时存档已清理，R2 sanity True。
- 最终构建/打包：DLL 36,352 字节 SHA-256 `35143372…`，ZIP 61,920 字节 SHA-256 `ad8ad3a9…`；已自动部署到 TEST，离线逻辑 38/0。更新后的游戏外预览包括图标后的 `24 点/个`；运行中实机截图受其它 MOD `BpToolOpt` 启动弹窗遮挡，因此本项以坐标/文本探针和预览为证。

## 模式行可见性与「物品」文案（当前 DLL `a306f78…`）

- **可见性**：原版生成/消耗模式行（`spawnGroup`）只在 `sandboxToolsEnabled && 兑换已启用` 时显示。已实测：沙盒顶部未勾选时整个模式行隐藏；沙盒顶部勾选后模式行出现但仍未勾选（`op=0`）；非沙盒无论顶部是否勾选都不显示模式行。顶部未勾选也隐藏余额/单价/不足提示；勾选后才显示余额和单价，生成不足提示仍要等模式框勾选且为生成模式。
- **文案**：模式行所有状态把原版中文里的「货物」统一替换为「物品」。实测：未选模式显示 `生成/消耗物品`；勾选生成显示 `生成物品`，蓝白开关与右侧橙色不足提示出现；切到消耗显示 `消耗物品`，开关保留、生成不足提示隐藏；取消模式框恢复 `生成/消耗物品` 并隐藏开关。英文不受该中文替换影响。
- **验证**：一次性沙盒存档副本、真实 `UIMonitorWindow` 与真实控件点击；**21 PASS / 0 FAIL**。覆盖沙盒未启用隐藏、启用未选模式文案/闸门/显隐、生成/消耗文案与提示、取消模式、取消顶部启用重新隐藏、切到非沙盒顶部开/关均隐藏。报告 `artifacts/ui-mode-row-visibility-report.txt`；临时探针/临时存档已清理，R2 sanity True。
- **文档与预览**：中英文 README 同步改为「普通存档不显示模式行；沙盒顶部启用后显示且须单独勾选模式」；新增四状态游戏外预览 `UI预览/08-顶部布局-已启用未选模式.png`。最终 DLL `a306f780…`（36,352 字节）、ZIP `39aacb0d…`（61,966 字节），离线逻辑 38/0，已自动部署。普通存档现在没有模式选择入口（按最新要求隐藏）；若今后要恢复普通存档交易，需要另行设计入口。

## 最终物品单价文案与取消橙色后置提示（当前 DLL `c5028ad8…`）

- **用户最终修订**：过滤图标后的点数信息显示为 `物品单价 {数值}`（不再是 `24 点/个`）；拨钮右侧原来的橙色 `生成需 …（点数不足）` **不再显示**。实现中删除 `GenerateHint` 字段和 `flow-trade-generate-hint` 文本对象的创建及同步，余额也未拼接价格/不足后缀；只保留 `flow-trade-filter-price`。
- **显示规则**：顶部兑换启用且有过滤时，已定价显示 `物品单价 24`（英文 `Item price 24`），未定价显示 `物品单价 未定价`，未启用或无过滤隐藏；生成/消耗模式均保留该单价，不再有不足提示。顶部余额仅为 `共享点数 N`，颜色恢复普通色。
- **最终实机回归：17 PASS / 0 FAIL**。一次性副本 Reset、sandbox=true、op=0，真实打开 UIMonitorWindow；实际文本精确 `物品单价 24`、preferredWidth=60（小于布局框68）、旧 `flow-trade-generate-hint` 对象不存在；几何 `filterRightN=.322 / priceLeftN=.336 / priceRightN=.451 / modeLeftN=.455 / dyN=.0000`；勾选顶部显示、生成/消耗两种模式保留且无旧橙色提示、取消顶部隐藏余额与单价。报告 `artifacts/ui-item-price-text-report.txt`，临时探针和存档已清理，R2 sanity True。
- 当前最终构建：DLL 35,840 字节 SHA-256 `c5028ad8…`；ZIP 61,676 字节 SHA-256 `1c96d5b9…`；构建 0 警告，离线逻辑 38/0，已自动部署到 TEST。四状态静态预览同步改用 `物品单价 24` 并去掉拨钮右侧提示。

## 物品单价两行显示（当前 DLL `f88be35e…`）

- 用户要求「物品单价的数值换行显示」。过滤图标后的标签改为两行：第一行 `物品单价`，第二行数值 `24`（文本实际 `物品单价\n24`）；未定价为 `物品单价\n未定价`，英文 `Item price\n24` / `Item price\nN/A`。标签框由 68×22 调整为 68×36，保持 `MiddleLeft` 垂直居中、普通字体颜色与过滤图标右侧位置；仍无拨钮右侧橙色提示。
- 一次性真实 UI 换行回归 **13 PASS / 0 FAIL**：实际文本精确 `物品单价\n24`；Unity 排版 `preferredWidth=45.0 <= rectW=68.0`、`preferredHeight=29.0 <= rectH=36.0`，两行均装得下；几何 `filterRightN=.322 / priceLeftN=.336 / priceRightN=.451 / modeLeftN=.455 / dyN=.0000`；旧橙色 hint 对象仍不存在；生成模式保留两行、顶部取消后隐藏。报告 `artifacts/ui-price-two-line-report.txt`，临时探针和存档已清理，R2 sanity True。
- 当前最终构建：DLL 35,840 字节 SHA-256 `f88be35e…`；ZIP 61,677 字节 SHA-256 `cb4a93f8…`；构建 0 警告，离线逻辑 38/0，已自动部署到 TEST。游戏外静态预览同步改成两行「物品单价 / 24」，四状态总览重生成。

## 最终交互：MOD 勾选框替代沙盒方框（当前 DLL `30eeaf03…`）

> 用户明确纠正：上一轮「非沙盒不显示」指**沙盒的方形勾选框**，不是隐藏 MOD 勾选框/模式选项。此前“仅沙盒且顶部启用后才显示整行、需再勾一次原版模式框”的实现已废弃。

- **普通存档**：不显示沙盒原生方形勾选框；顶部「启用物品兑换器」始终是 MOD 勾选框，勾选后直接启用并默认进入生成（若 op=0 置1并套生成预设），显示「生成物品」+蓝白拨钮；拨钮切换到消耗显示「消耗物品」，再切回生成。无需第二个勾选框。顶部取消后普通模式归0、隐藏整行、恢复标题并隐藏余额/单价。
- **沙盒存档**：顶部未勾选时保留原版控件与原版方框（文案已统一为「生成/消耗物品」）；勾选顶部 MOD 后隐藏原版方形图，由顶部 MOD 勾选框替代启用，仍保留模式文字和蓝白拨钮供选择（默认生成，拨动切消耗）。顶部取消后在沙盒恢复原版方框并保留原模式状态。
- **文字**：所有模式状态继续把中文货物改为物品；`生成物品`/`消耗物品`。顶部余额、过滤图标后两行「物品单价 / 24」保留；拨钮后没有橙色提示。
- **回归**：一次性真实 UI 探针先强制 op=0，sandbox=true 验证未勾选原版行与方框、顶部勾选自动 op1并隐藏方框且显示蓝白开关、拨钮 op2/op1 切换、顶部取消恢复原版；再切 sandbox=false 并直接调用产品 Sync（探针直接改全局标志时游戏自身 `_OnUpdate` 不再运行，故手动 Sync 同步缓存），验证未勾选普通隐藏整行、顶部勾选可生成/切消耗且没有沙盒方框、取消后停用并隐藏、重新启用默认生成。**26 PASS / 0 FAIL**。报告 `artifacts/ui-final-interaction-report.txt`；临时探针/存档已清理，R2 sanity True。
- 当前最终构建：DLL `30eeaf03…`（35,840 字节）、ZIP `fd6e64cc…`（61,793 字节），0 警告，离线逻辑 38/0，已自动部署。README 中英文与三状态预览重新按此语义更新，废弃的 `08-顶部布局-已启用未选模式.png` 已删除。

## 最终交互：单独的下方 MOD 模式勾选框（当前 DLL `115aea11…`）

> 用户最后澄清：顶部「启用物品兑换器」之后，下方还必须有一个勾选框来启用物品生成/消耗；普通存档不显示沙盒方框，而应显示 MOD 自己的模式勾选框。沙盒在顶部启用后同样由这个 MOD 模式框替代沙盒方框。本节取代前述所有“顶部勾选直接生效/不需要第二个框”的记录。

- **实现**：新增 `flow-trade-mode-gate`——从原版 `spawnToggle` 克隆的 MOD 自有 `UIToggle`，放在原方框同一位置，继承外观但清空文本子对象并重绑事件 `OnModeGateToggleChanged`。顶部启用时：原版 `spawnToggle.image` 隐藏，`flow-trade-mode-gate` 显示且未勾；`spawnGroup` 在 `sandbox || exchangeEnabled` 时显示以承载文字/拨钮。原版 `spawnText` 继续显示模式文案。普通存档从不显示原生方框；沙盒顶部未启用时仍显示原生方框。
- **闸门与默认**：每次从顶部关闭→勾选时把 `spawnItemOperator` 归0并清累计，下方 MOD 模式框初始未勾，蓝白拨钮隐藏，`op=0`，不启动交易。勾选下方模式框→ `op=2`（消耗）并套 1.00 秒 /120 个预设；蓝白拨钮→ `op=1` 生成（60.00 秒/1800 个）再切回；取消下方框→ `op=0` 停用隐藏拨钮。顶部取消时普通模式清0隐藏，沙盒恢复原版方框与原模式状态。已启用存档载入时保留所存 op，不强制重置。
- **字号**：物品单价仍两行，第一行普通 11，第二行数值通过富文本 `<size=14>` 放大；实测 `物品单价\n<size=14>24</size>`，`preferredWidth=45≤68`、`preferredHeight=29≤36`，富文本启用且仍装入原布局框。原橙色提示仍不存在。
- **实机回归 26 PASS / 0 FAIL**：一次副本、真实 sandbox=true 开始：顶部勾选后 op0、MOD gate 可见未勾且替代沙盒方图、拨钮隐藏；点 gate 后 op2、消耗物品、橙拨钮、60/1200；切生成 op1、生成物品、60秒/18000；顶部取消恢复 native active 状态且 gate 隐藏；再顶部勾选重置 gate 未勾/op0，再 gate 得 op2。转普通存档并用产品 Sync 刷新后：顶未勾隐藏整行；顶勾后 gate 可见未勾、不显示沙盒方图、无拨钮；勾 gate 得 op2；重进同样默认。报告 `artifacts/ui-mode-gate-consume-report.txt`。临时探针/临时存档已清理，R2 sanity True。
- **构建**：DLL 36,864 字节 SHA-256 `115aea11…`；ZIP 62,109 字节 SHA-256 `9c9dab40…`；0 警告，离线逻辑 38/0，已自动部署 TEST。README 中英文与四状态预览同步，旧 `06-顶部布局-已勾选生成.png` 删除，新增 `08-顶部布局-顶部启用待选模式.png` 与 `06-顶部布局-已勾选默认消耗.png`。

## 沙盒 UI 重叠修复（最新 DLL `51716d79…`）

- 用户实机反馈沙盒模式下 UI 重叠。根因：`flow-trade-mode-gate` 克隆整组原版 `spawnToggle` 时未像顶部 MOD 框一样移除 `spawn-item-switch` 子物体，克隆拨钮与原版 `spawnSwitch` 叠画。修复：创建 gate 后立即 `transform.Find("spawn-item-switch")` 并 Destroy，只保留 MOD 模式勾选框本体；原版唯一拨钮继续由 `window.spawnSwitch` 显示/操作。模式交互逻辑未改（顶部启用→MOD gate 未勾→勾 gate 默认消耗→蓝白拨钮切生成），上一轮 26/0 证据仍对应同一逻辑（`ui-mode-gate-consume-report.txt`）。
- 最新构建：DLL 36,864 字节 SHA-256 `51716d79…`，ZIP 62,124 字节 SHA-256 `5b24fb95…`，0 警告，离线逻辑 38/0。打包于 18:08 时 DSPGAME 仍运行旧 DLL，静默等待器已挂起（日志 `waiting for DSPGAME exit`），退出后自动同步并核验；本轮未在替换后追加实机截图验证（等待用户重启后的实机确认）。

## MOD 图标更新（2026-12-19）

- 用户要求 MOD 图标中央文字替换为流速计图标。更新 `tools/make_icon.py`：保留深蓝底盘、双环、青色/金色双向箭头与四角角标，去掉中央金色彩币上的「点」字（同时移除字体依赖），将原版「流速监测器」建筑图标 `12.分类图标库/建筑/流速器__2030.png`（80×80 RGBA）缩放到 84px 后贴入同一个金彩币中心（中心 cx/W=.5, cy/W=.48）。
- 输出 `icon.png` 256×256 RGB，50,104 字节，SHA-256 `c53f1272968789598e4d715a059865b6875782c6ca9f732be4d87d7b93f2d809`；diff 仅限中心区域 (83,86)-(172,160)，周边图案不变；85×85 缩略图（`artifacts/icon-new-85.png`）可辨识绿色屏原版流速器。旧版留档 `artifacts/icon-before-flow-meter.png`。
- 重新打包 ZIP（69,255 字节，SHA-256 `f7fddd10…`），根目录/dist/cache/TEST profile 四份 icon.png 哈希一致；DLL 保持 `51716d79…`，离线逻辑 38/0。R2 显示名仍「物品兑换器」。DLL 517 已由等待器在 18:28 自动部署成功。

## R2 显示名改为英文

- 用户确认图标后要求 R2 中显示名换英文。`tools/deploy_test.py` 的 `DISPLAY` 改为 `Item Exchanger` 并执行一次 `deploy_test.py`；TEST `mods.yml` 现为 `displayName: Item Exchanger`，description 仍为 Item Exchanger 中英双语。cache/profile icon、DLL 哈希逐项一致，R2 脱机核验 True（1.0.0 / enabled=true）。界面标题与游戏内文案仍按既定中文显示「物品兑换器」，仅 R2 列表显示英文名；ZIP 内容未因此变化。

## 真实退出存档只读诊断（2026-12-19 10:47）

- 从用户最近真实退出的 `_lastexit_` 复制一次性副本（正确复制基准名 `+ .moddsv/.dspcore`），未改原档。
- DSPModSave 回读：`Balance=1300`，monitor1（消耗铁矿1001）与 monitor2（生成）`enabled=True`；证明落盘持久化正常。
- monitor2：`sandbox=True, workers=31, op=1, period=3600, target=18000, filter=6006（宇宙矩阵，单价2338）, acc=1.99996, power ratio=1, belt speed=5, center+10 为空`；`affordable=0`。代码路径正常积累，只因余额1300<2338按“不欠账”规则未产生任何输出；流量22/min来自原本就在带上的物品。
- 新构建在余额旁显示橙色提示「共享点数 … · 生成需 2,338/个（点数不足）」；余额达到单价后同一生成逻辑即可输出。要立即看到产出，可先消耗其他物品赚够至少2338点，或改用更便宜的已定价过滤物品。

- **仍需用户前台复核**：当前 `6fa2b388…` 已通过真实异步游戏刻的生成、扣点与累计产出统计回归，旧 `9fab8fc7…` 另有同步真实多线程的消耗入账/统计证据；但都用合成带路径与临时满供电路由。真实玩家存档的有电实体带、长时间自然运行与统计面板人工目视仍需用户确认。
- 因此当前标注为：**离线 38/38、UI/预设通过、串行/持久化历史证据保留；跨帧竞态修复已由真实异步 180 游戏刻 11/0 验证，等待用户实机目视确认**。

## 玩家/人工验收步骤（待执行）

1. 用正常菜单载入 TEST 存档，打开任一原版流速监测器，应看到顶部新增「启用物品兑换器」勾选项；勾选前保留原版控件、不显示共享点数。
2. 勾选顶部总项后只启用兑换并显示余额、标题改「物品兑换器」；还需单独勾选原版「生成/消耗货物」模式框：此时才出现蓝白开关，周期 60.00 秒、目标 1800 个。选择已定价物品过滤后，蓝带逐件单堆叠输出；余额不足时在拨钮右侧显示橙色「生成需…/个（点数不足）」。切换到消耗（周期1.00秒/120个）隐藏该提示。
3. 切换到「消耗货物」：周期应为 1.00 秒、目标 120 个；无过滤时应移除全部货物，已定价入账，未定价移除但零入账。满四堆叠蓝带应约 7200/min。
4. 断电应无交易；存档重进后余额与已启用状态应保持；新放置的监测器默认不勾选。
5. 若失败，先看 `BepInEx/LogOutput.log` 中 `ItemExchanger` 的日志行；烟测证据见 `artifacts/smoke-*-report.txt`（UI 沙盒、普通模式、交易运行时）。

## 内部技术名称全量迁移 + 旧 GUID 存档迁移（当前 DLL `d82213f5…`）

- 用户选择“全部改名，包括 GUID，并做旧存档迁移”。项目目录 `FlowTradeMeter` → `ItemExchanger`；工程 `ItemExchanger.csproj`，输出 `ItemExchanger.dll`（39,424 字节），manifest `name: ItemExchanger`，R2 包 `TTenYX-ItemExchanger`。C# namespace `ItemExchanger`，主类/文件 `ItemExchangerPlugin`，日志前缀 `ItemExchanger:`。`docs/icarusii-adapter.json` 与 LogicChecks 引用同步。旧 R2 cache/插件目录/managed 条目已由 deploy_test.py 清理，仅保留新包。
- **持久化标识迁移**：`BepInPlugin` GUID/Harmony ID 改为 `TTenYX.DSP.ItemExchanger`。新增 `LegacySaveMigration`：当 DSPModSave 对新 GUID 调用 `IntoOtherSave()`（当前 .moddsv 没有新键）时，只读反射 DSPModSave 已载入的旧 `TTenYX.DSP.FlowTradeMeter` 条目（begin/end -> 原 bytes -> `ExchangeSaveData.Import`）。旧存档下次正常保存只写新 GUID，旧键被丢弃。旧 GUID 仅作为迁移常量/旧包清理常量留在源码工具。
- **旧档实测 8 PASS / 0 FAIL**：复制真实 `_autosave_0.dsv` 及旧 `.moddsv/.dspcore` 到一次性目标；新版 ItemExchanger 程序集载入，迁移日志 `balance=5; enabledMonitors=3`，`IcarusIIBridge.Balance()==5`、EnabledMonitorCount==3、已启用实体 `(planetId=104, entityId=17)` 为真；`GameSave.SaveCurrentGame` 后新 `.moddsv` 只含 `TTenYX.DSP.ItemExchanger`，旧 GUID 字符串不存在，数据 version1/balance5/count3 保留3键。报告 `artifacts/guid-migration-report.txt`；临时探针/存档清理。
- 最终 ZIP `dist/ItemExchanger-1.0.0.zip`（70,504 字节，SHA-256 `cdea4d26…`）已替换旧包并自动部署。R2 sanity True（TTenYX-ItemExchanger 1.0.0 enabled）。源码中 FlowTradeMeter 仅为兼容字面量，历史 artifacts/log 不改写。

## 图标内部内容放大（最新打包 ZIP `e11b9f35…`）

- 用户要求圆形区域内内容放大、流速计图标也放大。`tools/make_icon.py` 保持外环/角标/底色不变：双向箭头线宽 W//18→W//14、箭头半高 .095W→.108W；中央金徽半径 .19W→.235W（直径约 +24%）；原版流速监测器图标 0.33W→0.43W（约 +30%），仍完整位于金徽内。新 `icon.png` 256×256，56,434 字节，SHA-256 `0060e5c7…`，85px 缩略图确认清晰。
- 新 ZIP `dist/ItemExchanger-1.0.0.zip` 78,083 字节，SHA-256 `e11b9f35…`；独立重建 ItemExchanger.dll 42,496 字节，SHA-256 `0e4a1187…`（目录改名为新路径后的确定性构建标识），0 警告、离线逻辑 38/0。打包时 DSPGAME 仍运行，静默等待器已挂起；退出后自动同步新图标/包，届时根/dist/cache/TEST 四处 icon 哈希应为 `0060e5c7…`。

## 图标内圈再次放大（ZIP `a17349b7…`）

- 按用户“再放大”要求：金徽半径 .235W→.265W，原版流速器图标 .43W→.48W，箭头线宽 W//14→W//12、半高 .108W→.12W并略延长；外环/角标/底色不动。新 icon.png 256×256，59,935 字节，SHA-256 `466fdcbb…`，85px缩略图清晰。ZIP 81,584 字节，SHA-256 `a17349b7…`，DLL 保持 `0e4a1187…`。打包时 DSPGAME 仍运行旧图标（c53f…），静默等待器已挂起，退出后自动同步；未再改源码逻辑。

## 兑换模式标签（当前 DLL `e3598e98…`）

- 按截图仅改四项：`监测设置→兑换设置`、`监测周期→兑换周期`、`目标流量→兑换流量`、`货物过滤→兑换物品`；`监测条件`保持原版。顶部兑换启用时切换，取消恢复捕获的原标签；悬浮正文同步改用兑换物品/兑换周期/兑换流量。
- 编译0警告、离线38/0；ZIP `a4f01efc…`，已自动部署 e3598e98…。未在部署后追加新一轮界面实机交互探针；此前模式闸门/默认消耗26项与存档迁移8项证据仍适用，本次仅改四个显示标签。

## IC2 固定存档全链路验收（2026-12-19 22:56–22:59）

- 固定档 = `物品兑换器` 三件套，基线 `tools/e2e-snapshots/fixed-物品兑换器-20261219-224651`。使用新增的 `tools/e2e-load-save-probe` 临时 BepInEx 探针在 `VFPreload.dbDone && uiMainMenu.active` 后调用 `GameSave.LoadGameDesc("物品兑换器")` → `DSPGame.StartGame` 等与原生继续同样的调用，不模拟鼠标。一次误点“继续”载入 `仪表盘MOD测试存档2` 的记录作废，不计入。
- 旧 GUID 固定档首次载入自动迁移：`migrated save data from legacy GUID ... balance=9261; enabledMonitors=3`；IC2 绑定日志 `… / 物品兑换器 / sandbox=False`。
- IC2 报告：消耗 `e2e-report-20261219-225725.json`（余额9261→9267，operator2，注入100铁矿）；生成 `e2e-report-20261219-225753.json`（9267→9055，operator1，60秒/1800预设）；保存 `e2e-report-20261219-225807.json`；保存后快照余额8462。保存后 `.moddsv` 只含新 GUID。
- 重启同固定档验证（再次由加载探针直载，无点击）：绑定名仍 `物品兑换器`，operator1、enabled=true、enabledCount3，余额8462→8158，证明生成继续扣点；证据 `artifacts/e2e-reload-after-state.json` 与 `tools/e2e-reload-evidence.json`。临时探针已移出 TEST，固定档与 `_lastexit_` 基线均恢复，无残留 DSPGAME / sidecar。
- MCP `itemexchanger_e2e_evidence` 已扩展并实测返回 ok=true（固定档直载与读回条件全 true）；离线单测5/5。运行期间出现已定位并处理的插曲：任务杀游戏后遗留 sidecar 占8765导致 EADDRINUSE，runner.stop 已改为自动清理当次日志记录的自身 sidecar；IC2 API key 配置完整（长度20、日志配置 ready），UI空白为遮罩设计。

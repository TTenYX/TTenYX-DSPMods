# AutoMiner 0.4.3 · 批量铺设与电网验收

本地测试构建 `10b6b2d9`，2026-12-27。仅针对当前开发树，不代表线上同版本或运行中的游戏。参见[构建与导入](BUILD.md)、[包与哈希](交接与待办.md)及[静态预览](previews/batch-status.png)。

## 离线核验

| 检查 | 本轮记录 |
|---|---|
| 引用实装 0.10.35.29659 重建 | 主工程、检查工程、Mono 探针各 0 警告、0 错误 |
| 离线检查 | 20,556 → 24,508 项通过。矿组、油井、覆盖、分帧、任务衔接、电网拓扑与取消状态见 [OptimizationChecks](../tests/Program.OptimizationChecks.cs) 和 [DepositChecks](../tests/Program.DepositChecks.cs) |
| 双机回放 | 4 簇铁矿（总绑定／共享）19/6、19/5、20/7、18/5；2 簇煤矿 22/7、30/8，与修改前相同 |
| 本地安装与等待器 | 13 项通过，含临时目录中的模拟占用、只请求 R2 正常退出、替代旧请求、错误哈希与回滚。未操作用户的游戏窗口 |
| 构建件 | 6 个包内文件逐字节对应构建件和项目文件，DLL 包含新分组、拓扑、停止、现场复核和 IC2 符号 |
| 静态与 Mono | 全屏策略通过，IC2 工具名 14 项通过，后台 UI 静态检查未命中。Mono 私有校验器可用；无 Unity 宿主时的内部调用提示不能用于证明现场碰撞或建造 |

## 性能样本

- 同一进程、固定种子 1227、4,000 点、6 个矿种。预热 1 次后取 5 次中位数：旧算法 87.73 ms，新算法 10.70 ms。181 个矿簇逐个核对成员与顺序。统计分组 CPU 路径，不包括跨帧等待、双机寻优、原版复验或渲染，不推算游戏 FPS。
- 1,002 节点合成用例：1,000 个已建同网节点与 2 个独立规划节点，仅给其中一座孤岛选桥接端。原循环需遍历 501,501 对；新算法只比较 1,000 对目标岛与已建网络候选。这个数字是候选对数，不是时间倍率，也不是全星合并最坏情形。

## TEST 导入与启动

自动等待器在游戏退出后于 01:08:45 完成导入并退出。`--verify-only`、`r2_import_evidence`、`r2_offline_deploy_check`、`r2_entry_sanity` 均通过。缓存和 TEST 内的 6 个文件与本地包一致。TEST 的 `LogOutput.log` 第 133 行为 `AutoMiner 0.4.3 ready; build=10b6b2d9`，`audit_test_deployment` 核对实装、包与构建 DLL，启动标记 1 次。此档面板为 `Ctrl+Q`，单点快捷键为 `Not set`，本轮未改键。

注意：`automine_build_stamp` 当前读取第一个不限定插件名的 `ready; build=`，误取第 72 行 HiveTarget 的 `27ff6bc3`。本轮按 AutoMiner 具名启动行和实装件 MVID 复核。R2 图标显示和停用／启用往返需另验。

## TEST 实机待验收

不使用主存档。旧版 IC2 电网报告不计入本轮。

1. 按 `Ctrl+Q`，切换矿种、折叠、点两次「未覆盖」。首次漏点多的排在前，编号不变，折叠不改变所选汇总。切换气巨后不残留矿簇汇总。核对中英文、小屏和完整产量格式；异常看 `panel opened` 与 `Could not draw`。
2. 启用自动补电，批量完成至少一个目标后点「停止批量」。已排建筑保留，不应紧接 `auto grid coverage started`。自然完成同一批次作为正对照；看 `planet batch ended`。
3. 关闭秒建和建筑师模式，分别保留绿模、白模电力感应塔及卫星配电站。再次预估不应为相同覆盖重复排塔。预估中或施工中点「停止补电」，后续不再排节点；比较 `grid plan gathered`、`grid work cancelled`、`grid commit` 和建成后网络数。
4. 预估后撤销待建塔或改变现场，再确认。原依赖失效应中止或如实提示失败。仅缺支撑时核对自动地基开关、实际地基／沙土扣量和铺后原版复验；失败看 `grid work aborted`、`grid foundation not laid`、`grid node still rejected`。

## 隔离实机验收（2026-12-27，PASS 27 / FAIL 0）

使用 [隔离运行器](../tests/Live/run_isolated.py) 从独立游戏副本启动 1600×900 小窗口：只装 AutoMiner `10b6b2d9` 与临时 `AutoMiner.SelfTest` 探针，独立文档目录和空存档目录，受限令牌；没有打开 TEST 主档或玩家存档。探针自动新建沙盒、执行后自退，日志 `ready; build=10b6b2d9` 与实装 DLL 一致。最终轮次请求号 `9faff9cf555a40f597ef8c086db224ce`，完整结果见 [selftest.log](../tests/Live/out/9faff9cf555a40f597ef8c086db224ce/selftest.log) 和 [run-info.json](../tests/Live/out/9faff9cf555a40f597ef8c086db224ce/run-info.json)。

- 受保护存档清单前后同为 1603 项，摘要 `834fa50b078c1b44e0f3ff32e26d263a2832dd994d98f4d00fb8b71f3e20bbc8`，无新增／修改／删除；真实 TEST 配置与游戏 `Configs/path.txt` 未变。退出码 0、自然退出、临时探针已清理，受保护路径直写探针被拒。
- **界面数据链路**：新汇总从 `0/606`、未覆盖 `606` 点、`55` 簇开始；切换到「未覆盖」降序与再次点击升序，60 条可见行在矿种内按漏点数排序，并列保持编号；折叠／展开不改变汇总；点掉铁矿后汇总同步为 `0/484`、`484` 点、`46` 簇，恢复后回到基线。测试通过反射调用控件绑定的真实列表方法（不依赖窗口焦点），不是人工鼠标点选。
- **进度与停止**：只读预估态显示「自动补电 · 只读预估」与「停止补电」，停止后显示「已停止补电」并隐藏停止按钮；合成 3/8 进度时进度条实宽 281.25/750，点停止后文案为「已停止 3/8」且 `powerWork`、`planetBatch` 均为空。这里用暂停的 `PowerWork` 与合成的 `PlanetBatch` 状态驱动界面，不证明完整 8 簇搜索耗时。
- **正对照**：合成批次 `index=1/1` 且已触及一个目标、未停止时，调用同一 `FinishPlanetBatch` 会创建 `powerWork`；停止路径不会。另有 1 个真实建成矿机的自动补电与幂等检查继续通过。
- **待建电塔复用（真实游戏对象）**：清空 2201 库存后，对真实建成大矿机执行一次自动补电：新增 1 个节点、绿模 0、白模 1；在**不建成**白模的情况下第二次预估为 0 个新节点，并显示「已有待建 1 个（白模 1）」。把该白模走原版 `BuildFinally` 后实际电力系统出现 1 个通电矿机；第三次预估仍为 0。该检查验证 2201 白模路径；2212 白模复用仍只有离线断言。
- **旧功能回归**：存储搬运、速度、补料弹窗、双机搜索、自动补电、电网合并等 12 项仍通过；总计 27 项全绿。相关图片：`live-panel.png`、`live-missing-desc.png`、`live-grid-planning.png`、`live-grid-stopped.png`、`live-batch-progress.png`、`live-batch-stopped.png`（同一证据目录，均为 1600×900 实拍整屏）。

**仍未覆盖**：没有人工鼠标点击验收、真实存档的完整批量搜索与地形改造地基扣料／沙土验证，也没有本轮 2212 待建白模复用、取消中的任务在真实长搜索里的表现。以上留作 TEST 主档人工验收；本轮实机结论不外推到这些路径。

### 留档只读复核

2026-12-27 新增 MCP `autominer_live_evidence`，按请求号读取本目录留档并重算：返回 `ok=true`、`verdict=consistent`、`assertions={pass:27, fail:0}`、`protected_saves={files:1603, unchanged:true}`、九张整屏 PNG（均 1600×900）记录哈希一致，`problems=[]`。复核命令示例：`{"request":"9faff9cf555a40f597ef8c086db224ce","expected_build":"10b6b2d9","expected_sha256":"84b8b71d45d3a6e8fb2abefc9bf37b7efc7be4d38ab3c7e3396af5fb22b0a3fa"}`。它只证明这份留档自洽，不读当前 TEST 档，也不判断人工鼠标或未跑路径；工具与测试在 `9.准则与参考/dsp-tools/autominer_live_evidence.py`、`test_autominer_live_evidence.py`。

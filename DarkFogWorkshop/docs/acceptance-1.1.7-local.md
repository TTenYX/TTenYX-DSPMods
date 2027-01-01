# 黑雾工坊 1.1.7 本地优化 · 验收与交接

**当前本地 TEST：`e3994305`，见文末「原版折角浮窗与未解锁成就」。** 早期构建记录保留用于对照，不再代表当前安装。

2026-12-27 · 本地测试构建 `f32b923a` · 未升版、未上传。源码基线为 12 月 26 日已有的 DSPCore 0.3.0 工作副本，不是线上同版本的 0.2.0 适配版。设计决策和已确认的静态图在工作区 `0.MOD设计目标/DarkFogWorkshop/黑雾工坊优化-设计计划书.md`。2026-12-29 追加提示可读性修复（构建 `9295aeb6`，见文末）。

## 改动与边界

- 每个未满材料格有独立算力。开启累积时结转不足一颗矩阵的进度，按实付矩阵发放额度；增产在付款时计入。濒满时按缺口限制需求，已付余款不因堵塞丢掉。关闭累积时依然逐帧取整，可能出现只消耗不产出。
- 元数据按原版逻辑帧推进，每塔单独授权，不补扣关闭期间的费用。没有材料、材料全满或调试倍率为零时仍可单独补仓。普通塔只保留设置提示；悬停才生成明细，按住 Shift 看价格。
- 保持原配置 22 键、四组、默认价格、塔名、原型和存档结构。真实消费仍走原版账号和成就记录。原来的自动复制到 `0.10.35 new` 的构建钩子已移除。

## 证据

| 项目 | 结果 |
|---|---|
| 独立 Release 重建 | 0 警告、0 错误。使用游戏 0.10.35.29659 的原始程序集及 TEST 的 BepInEx；独立 DLL 与测试引用件逐字节一致。 |
| 插件离线检查 | 50 项通过，0 失败。其中 2 项为可选的旧版对照。验证产耗统计、断料、满仓、增产、扩容、计时、模拟余额、换料与拆塔授权、语言切换及提示缓存。只用内存数据，不读档、不动账号。 |
| 新旧产量 | 3,600 帧，研究速度 1,500%，电磁矩阵、两个材料槽、原料充足、无增产：消耗 3,600 → 4,320，能量碎片 1,800 → 2,160，核心素 300 → 360。该场景消耗和产量均增加 20%。 |
| 普通塔开销 | 同一 .NET 8 进程，1 万座第 1 格非矩阵的塔，首次遍历分配 4,416,184 → 0 字节。每轮 100 万次访问，交替执行 7 轮，中位数 31.52 → 6.23 ms。只测插件物流后处理，不代表 Unity 帧率或所有存档。 |
| 导入工具 | 8 项临时目录测试通过，含并发修改拒绝、未知文件保护、替换失败回滚、等待最新包。界面线程、弹窗时机和版本字面量静态检查通过。 |
| 本地导入 | 01:08:43 等待器完成导入，TEST 条目 `TTenYX-DarkFogWorkshop` 为 `enabled: true`、`onlineSource: false`。五件套与 cache、plugins 逐文件一致；`r2_import_evidence`、`r2_entry_sanity`、`r2_offline_deploy_check` 均一致。 |
| 启动 | TEST 的 `LogOutput.log` 第 150–153 行出现 `Loading [DarkFogWorkshop 1.1.7]`、`DSPCore settings page registered: 22 options in 4 groups.` 和 `ready; build=f32b923a`。没有据此判定真实按钮或兑换已通过。 |

### 产物与备份

- 测试包 `dist/DarkFogWorkshop-1.1.7.zip`，156,477 字节，SHA-256 `4f9114df74d52bf7b172127cb9967a8ea08d7bea5f817576a3f1099772888134`。
- DLL 58,368 字节，SHA-256 `a9a67426a2eb0fedb996f3bac557f3fb160bcc1ee8df728e3dba10976172604d`。启动标记取 MVID，不是哈希前缀。
- `dist/TTenYX-DarkFogWorkshop-1.1.7.zip` 是留存的旧发布包，不要用它导入或替换。通用 `release_check` 按文件名排序会取旧发布包，因而报 DLL 不一致。只带本轮测试包、复制原构建和元数据到临时目录复验，`ok=true`；三方核验也显式指定本轮包。
- 缓存 `%APPDATA%/r2modmanPlus-local/DysonSphereProgram/cache/TTenYX-DarkFogWorkshop/1.1.7`，档内目录 `%APPDATA%/r2modmanPlus-local/DysonSphereProgram/profiles/TEST/BepInEx/plugins/TTenYX-DarkFogWorkshop`。
- 工作区 `.work/DarkFogWorkshop-TEST/auto-deploy.log` 记录队列和完成结果；替换前的 11 个文件保存在 `.work/DarkFogWorkshop-TEST/backups/20261227-010843-e3d342c7bce94a3d99597a7e7d2be312.zip`。回退时只恢复该包目录和该条目，不整份覆盖后来已被其他模组更新的 `mods.yml`。

## 复现与待验

在项目根目录运行，`DspManaged` 指向游戏 `DSPGAME_Data/Managed`，`BepInExCore` 指向 TEST `BepInEx/core`。编译需要原工作区现有的本地 DSPCore 0.3.0 引用。不要用旧的单 DLL 部署脚本。

```bash
props=(-c Release -t:Rebuild -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false -p:DspManaged="$DspManaged" -p:BepInExCore="$BepInExCore")
dotnet build tests/Checks/Checks.csproj "${props[@]}" &&
dotnet tests/Checks/bin/Release/net8.0/DarkFogWorkshop.Checks.dll &&
python -X utf8 -B tools/test_package.py &&
dotnet build DarkFogWorkshop.csproj "${props[@]}"
```

旧版对照可在 `dotnet …Checks.dll` 后追加基线 DLL 路径，仅接受 SHA-256 `97248da2a90ce4ebc7486ab3def792fdeaa48d4458595069a6cd8d10da9870b2`。只有确认独立构建哈希等于测试引用件后，才运行 `python -X utf8 -B tools/package.py --expected-sha256 <已验证的DLL哈希>`。此命令会自动排队导入 TEST，不是纯离线检查。

玩家正在使用游戏，本轮未另外启动或注入进程，不操作鼠标。以下未验证：

1. 打开空塔，悬停问号应显示设置方法。放入矩阵并设为需求，设置 3 格材料、填满其中 1 格，应显示「生产 2/3」。按住 Shift 再松开，确认提示切换、不同缩放下无裁切。
2. 第 1 格改为本地仓储，勾选补仓后点「取消」或按 Esc，应保持未开启。不要为测试在真实账号确认消费。异常查 `[Workshop UI]`、`[元数据]` 和构建标记。
3. 下次打开 R2 核对图标和版本，停用再启用，确认启用状态与插件文件同步。长期运行及与扩容模组共存未实测。

## 沉淀：下次改结算或界面时先看这里（2026-12-27）

### 账本与库存的判据

1. **一份已付额度，只给产生这份额度的槽。** 付款当帧锁定增产倍率；已付余额不能按下一批矩阵的喷涂等级重算，也不能随换料带走。只有实际扣掉的矩阵才发放额度；断供不借未来，全满不扣。见 [扣款与按槽结算](../DarkFogWorkshopPatch.cs#L161-L275)。
2. **开启累积时，余数属于矩阵，不属于某一帧。** 用每分钟算力做整数点运算，不先除成循环小数再向下取整；例如 7,200 × 15 的每分钟算力不能每帧先截成 50 点。每帧付完整颗后保留未满一颗的进度，供应不足时不能把整颗欠款当余数。热改矩阵单价必须清零旧价进度；关闭累积仍逐帧取整。见 [TakeMatrices 与单价失效](../DarkFogWorkshopPatch.cs#L161-L220)。
3. **接近满仓看剩余缺口，不只看有无空位。** 一格的余款已够填满时先兑现，不再收费；高速率不能先按全速扣一整批、再只装进最后一格。无空间时既不加额度，也不消耗已付余款。每槽余款按物品身份归属，换材料只清该槽，换矩阵或换库存数组清全部。见 [按缺口限制需求与交付](../DarkFogWorkshopPatch.cs#L190-L275)。
4. **增产是扣料侧的支付倍率，不是显示侧估算。** 付款时已锁定 `paid = take × price × bonus`；产出阶段不再乘当前增产倍率。`StationStore.inc` 是总点数，按原版整数拆分比例扣；测试同时核对库存、`inc` 与统计寄存器。
5. **元数据是独立、逐塔、可撤销的授权。** 不要求设了材料才补仓，产出全满或产出倍率为零也不应停补；第 1 格满或余额不足才暂停。授权至少绑定当前 `GameData`、工厂仍在 `data.factories[factory.index]`、`PlanetTransport`、塔对象及 `id/entityId`、库存数组、矩阵 ID、本地仓储条件；塔被回收后重用同一对象、清槽后又选回同一矩阵、换档、旧确认框点确认，都不能复用授权。见 [Matches 与 SetRefill](../MetadataRefill.cs#L23-L82) 和 [确认前的代次/引用检查](../UIStationWindowPatch.cs#L343-L419)。
6. **元数据只按当前逻辑帧结算，不补扣。** 每塔记录自己的 `LastTick` 与整数余数，在原版 `GameLogic.LogicFrame` 之后统一推进；暂停/切档不补。实际支付前重新读取原版可用额，先更新账号的星区消耗，再更新 `GameData.history` 的消耗及 `banAchievement: true` 标记，最后才入塔。任一记账异常撤销本塔授权。不要用渲染帧间隔推算补仓。见 [逐帧补仓](../MetadataRefill.cs#L123-L192)。
7. **界面显示的是当前条件下的预计值，不是实测吞吐。** 预计消耗只计还有空间的材料；补仓是否开启、矩阵是否满、余额是否可用分别显示，缺余额不自动等于停产。正常库存变化不能逐帧重建提示：按语言、配置、可生产槽数、材料身份/满仓和增产状态缓存；悬停才生成正文，Shift 用另一份价格表缓存。原生提示副本四边夹取；切换/关闭窗口清掉顶层画布上的旧提示。见 [WorkshopTip.Read / Body](../WorkshopTip.cs#L47-L185)。
8. **普通塔先走最便宜的拒绝路径。** 第 1 格不是科学矩阵、供应或未设需求且未授权补仓的塔，不取研究速度、不查弱表、不分配数组、不进入库存锁。真正处理时在锁内复核数组身份，材料需求计算、扣款、交付共用同一份库存视图。见 [物流后处理](../DarkFogWorkshopPatch.cs#L114-L156) 与 [锁内结算](../DarkFogWorkshopPatch.cs#L190-L275)。

### 可复用的测试做法

- **用真实游戏数据类，不启动 Unity。** `.NET 8` 测试宿主引用插件 DLL、游戏原始 `Assembly-CSharp.dll`、BepInEx/Harmony；`StationComponent`、`StationStore`、`PlanetTransport` 等纯数据对象用临时数组与 `RuntimeHelpers.GetUninitializedObject` 组装，只设需要的字段，配置写到临时 cfg，账号余额和星区账本是内存对象。不要把这个方法用于 `MonoBehaviour`/UnityEngine 对象或依赖引擎构造的对象。见 [Checks.cs](../tests/Checks/Checks.cs)。
- **旧版对照用独立 `AssemblyLoadContext`。** 只加载限定 SHA-256 的旧构建，反射调用它的物流后处理；不安装旧 Harmony，不混用新版的私有状态。同一进程交替计时，按轮次顺序反转消除部分缓存偏差。产耗与分配是可重复断言；耗时只是单机样本，不设成 MCP 门禁。见 [Baseline](../tests/Checks/Checks.cs#L316-L391)。
- **离线报告与二进制绑定。** 默认核心报告是 48 PASS / 0 FAIL：[offline-checks-f32b923a.txt](evidence/offline-checks-f32b923a.txt)。提供旧基线时额外跑 2 项对照，共 50 项：[with-baseline 报告](evidence/offline-checks-f32b923a-with-baseline.txt)。默认门禁不依赖旧 DLL，故只要求 48 项核心场景。报告不证明 Unity 界面、真实消费、存档或帧率。
- **只读复核入口。** MCP `dfw_fixture_evidence` 核对逐行计数、唯一 SUMMARY、必需场景、报告 `build` 与 DLL 托管 MVID 前缀；可选 `expected_build` / `expected_sha256` / `expected_pass`。它不运行测试、不写文件、不启动游戏。纯标准库解析 PE `#GUID`；报告格式仍是 `PASS <场景>`、`build=<MVID前8位>`、`SUMMARY PASS=N FAIL=0`。DLL SHA-256 仍为 `a9a67426…` 时，报告 `build=f32b923a` 与该二进制对应；如果重建后只是 MVID 变了，需要重新生成证据并更新本页和默认报告名，不能拿旧报告验新 DLL。

## 真机补充验收（2026-12-27 14:20）

上面的「未验证」是离线交付时的状态；本轮按小窗口快速隔离实机流程补齐了界面与运行回调。请求 `37d3deead22f43eca886d0f599e56bda`，PID 66744，low-mic 独立游戏副本、私有文档与 `X:\DarkFogWorkshop-Isolated\<请求>\` 私有目录，1600×900，未读取玩家存档或 TEST 档。新建私有内存和平世界（seed 20261227），用原版建塔 API 放置一座本地物流运输站并打开原版 `UIStationWindow`。探针只驱动原版悬停/点击回调，不调用插件的 UI 私有方法。

### 自动断言与实机结果

- `run-info.json`：`state=PASS`、`exit_code=0`、`exited_naturally=true`、`main_build=f32b923a`、`main_sha256=a9a67426…`；`protected_saves.unchanged=true`（1603 项，前后清单哈希相同）、`configs_unchanged=true`、`private_plugins_removed=true`。
- `selftest_round`（expected_build=f32b923a）`ok=true`：12 PASS / 0 FAIL，逐行一致；`ui_shot_check`：6/6 张 1600×900 整屏图可用。报告 SHA-256 `dcc40c76…`。
- 原生界面：空塔显示 `?`，悬停生成真正的 `UISimpleGeneralTip`（宽 424）；本地仓储+科学矩阵才显示「元数据补仓」且初始未勾选；有 3 种材料且 1 格已满时状态「生产 2/3」。中文、英文切换后状态分别为「生产 2/3」「Active 2/3」。按住 Shift 显示算力表，松开返回摘要；四边均在原版 `buttonTopTipTransform` 内，无裁切。
- 授权：点击补仓弹出原版确认框，标题「开启元数据补仓？」、按钮文案「取消」「确认开启」，正文含 600/分钟、空仓也补、影响本存档成就；点击取消后保持关闭。打开确认框后把第 1 格从电磁矩阵改为能量矩阵再确认，补仓仍关闭；恢复矩阵后重新确认才启用。启用后再点一次立即关闭、不弹新框、状态隐藏。
- 运行回调：在隔离进程的 `PropertySystem` 注入 60,000 点模拟元数据（仅内存；正式账号不参与）。启用后实际走 `GameLogic.LogicFrame` → 补仓：8 个逻辑帧窗口内消耗 1 点、可用余额 59990，原版星区消耗与 `GameData.history.propertyData` 同步增加；产品能量碎片从 1680 增至 1682。补仓 600/分钟大于电磁矩阵生产消耗 288/分钟，矩阵库存净增属预期。关闭后不再补仓；整轮共消耗 12 点模拟余额，真实账号未动。探针另强制 `GameSave.SaveCurrentGame` 返回失败并设 `dontSaveToLastExit=true`，无存档请求、无 `.dsv/.moddsv` 写入。
- 真实日志：`DarkFogWorkshop v1.1.7 ready; build=f32b923a`、`DarkFogWorkshop.Live ... outcome=PASS`；BepInEx/Player 日志无 `[Workshop UI]`、`Exception`、`Crash` 或错误标记。`r2_import_evidence` 与 `audit_test_deployment` 在实机后复核 TEST 仍为同一构建、enabled、cache/plugins 逐文件一致。

### 证据文件

- 原始报告与回执：[selftest.log](../tests/Live/out/37d3deead22f43eca886d0f599e56bda/selftest.log)、[run-info.json](../tests/Live/out/37d3deead22f43eca886d0f599e56bda/run-info.json)、[LogOutput.log](../tests/Live/out/37d3deead22f43eca886d0f599e56bda/LogOutput.log)。
- 整屏图：[空塔帮助](../tests/Live/out/37d3deead22f43eca886d0f599e56bda/empty-help.png)、[中文确认框](../tests/Live/out/37d3deead22f43eca886d0f599e56bda/confirm-zh.png)、[中文生产摘要](../tests/Live/out/37d3deead22f43eca886d0f599e56bda/enabled-zh.png)、[Shift 算力表](../tests/Live/out/37d3deead22f43eca886d0f599e56bda/prices-zh.png)、[英文摘要](../tests/Live/out/37d3deead22f43eca886d0f599e56bda/enabled-en.png)、[停用后](../tests/Live/out/37d3deead22f43eca886d0f599e56bda/disabled-zh.png)。
- 可复用探针：[LiveProbe.cs](../tests/Live/LiveProbe.cs)、[run_isolated.py](../tests/Live/run_isolated.py)、[DarkFogWorkshop.Live.csproj](../tests/Live/DarkFogWorkshop.Live.csproj)。只测隔离内存场景；不是玩家存档往返、真实账号余额、长时间性能或人工鼠标手感证据。
- 复跑命令（在 MOD 目录，先确保无其他 DSPGAME；一次请求只启动一次）：`dotnet build tests/Live/DarkFogWorkshop.Live.csproj -c Release -t:Rebuild -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false --no-restore`，然后 `python -X utf8 -B tests/Live/run_isolated.py --confirm-single-launch --sha256 a9a67426a2eb0fedb996f3bac557f3fb160bcc1ee8df728e3dba10976172604d`。失败轮次只留原始证据，探针修正后以新请求重跑；仅最终 PASS 轮计验收。

### 与原静态预览的差异与 R2 待办

- 原版确认框的实际按钮排布是「确认开启」在左、「取消」在右（与静态预览示意相反）；文案、危险提示和回调正确。`UIMessageBox` 的按钮 1 是取消，关闭/Esc 走按钮 1；按钮 2 才是确认，保留这一映射可避免关闭框意外消费。
- **R2 自己的界面往返尚未实测**：桌面访问的系统授权请求首次超时；用户明确允许重试后，CUA 的系统授权再次超时，仍未打开 r2modman，也没有用脚本绕过 UI。此前与实机后的只读 `r2_import_evidence` / `r2_entry_sanity` / `r2_offline_deploy_check` 均一致（1.1.7、enabled、5 个文件、名称/图标/版本齐全）；这只证明磁盘布局。需要在系统授权可用时打开 r2modman TEST，核对列表中的 DarkFogWorkshop 1.1.7 与图标，点一次停用再启用，并回读 `.old`/enabled 往返。

## 提示可读性修复（2026-12-29）

### 现象与根因

- 玩家截图反馈：悬停 `?` 的黑雾工坊提示文字发虚、重影，像被泛光糊住；补仓确认框的橙色警示行也有同样现象。
- 提示框沿用原版 `UISimpleGeneralTip`，标题和正文使用 `widget-text-alpha-5x` 材质（shader `UI Ex/Text Alpha`）。1.1.7 初版把标题/正文设为不透明近白 `(227,242,250,255)`、标题加粗，富文本颜色也全部用不透明 6 位十六进制（`#61D8FF`、`#FFAC72`、`#B0CAD9`、`#859FAF`）。在这个材质上，高亮不透明文字会触发明显泛光，笔画粘连。
- 原版提示的标题/正文只有约 50% 不透明度。实机对照（同一提示框、同一场景）显示：75% 不透明度字形清晰，85% 起出现明显泛光。故取 75%（`BF`）作为可读且不泛光的上限。

### 修改

- `WorkshopTip.cs`：`Blue/Orange/Green/Light/Dim` 统一带 75% 不透明度（`#61D8FFBF`、`#FFAC72BF`、`#8CE196BF`、`#B0CAD9BF`、`#859FAFBF`）。
- `UIStationWindowPatch.TipTemplate`：标题/正文改为 `(227,242,250,191)`，标题恢复原版常规字重（不再强制 Bold）。
- 补仓确认框警示行：`<color=#FFAC72BF>`。
- 未改布局、文案、交互和结算逻辑。

### 证据

| 项目 | 结果 |
|---|---|
| 静态预览 | [黑雾工坊-提示可读性修复预览.png](../../../0.MOD设计目标/DarkFogWorkshop/previews/黑雾工坊-提示可读性修复预览.png)（非 Unity／游戏内渲染；修复前泛光为示意）。 |
| 离线检查 | `Checks` 48 PASS / 0 FAIL（[报告](evidence/offline-checks-9295aeb6.txt)，`dfw_fixture_evidence` `ok=true`）；`tools/test_package.py` 8/8。 |
| 实机自测 | 请求 `894a840c09784a0a80ebc335a2a5d74a`，PID 21052，1600×900 隔离内存世界，`build=9295aeb6`，13 PASS / 0 FAIL。新增 `tooltip-style` 断言：标题/正文 alpha 0.749、标题 Normal、材质仍为 `widget-text-alpha-5x`，所有富文本颜色均为 8 位十六进制且 alpha 在 170–200。 |
| 画面 | [修复前后实机对照](evidence/tooltip-before-after-20261229.png)；[空塔提示](../tests/Live/out/894a840c09784a0a80ebc335a2a5d74a/empty-help.png)、[生产摘要](../tests/Live/out/894a840c09784a0a80ebc335a2a5d74a/enabled-zh.png)、[算力表](../tests/Live/out/894a840c09784a0a80ebc335a2a5d74a/prices-zh.png)、[英文摘要](../tests/Live/out/894a840c09784a0a80ebc335a2a5d74a/enabled-en.png)、[中文确认框](../tests/Live/out/894a840c09784a0a80ebc335a2a5d74a/confirm-zh.png)。标题、正文、蓝色标签、橙色警示均清晰可读。 |
| 存档与配置 | `run-info.json`：`state=PASS`、`exit_code=0`、`exited_naturally=true`、`protected_saves.unchanged=true`（1603 项，前后哈希相同）、`configs_unchanged=true`、`private_plugins_removed=true`。 |
| 本地导入 | `dist/DarkFogWorkshop-1.1.7.zip` SHA-256 `9dc08c75ff629881cdea1add267d681c8477e4b0c111753d8283dc08398f9836`；DLL SHA-256 `ed28416fb1ab322a1de213a4d87394f4b5066986d915d9965e57a0f3bb6b59dc`。TEST 条目 `TTenYX-DarkFogWorkshop` 1.1.7、`enabled: true`、`onlineSource: false`；`r2_import_evidence`、`r2_entry_sanity`、`r2_offline_deploy_check` 均一致。 |

### 未验证与复跑

- R2 自身的界面停用/启用往返仍未打开客户端核对（原因同上），只读磁盘布局一致。
- 复跑：先按上文重建 `DarkFogWorkshop.csproj` 与 `tests/Live/DarkFogWorkshop.Live.csproj`，再用 `python -X utf8 -B tests/Live/run_isolated.py --confirm-single-launch --sha256 ed28416f…`。
- 回退：本次部署前 TEST 的 5 个文件与 `mods.yml` 已备份到 `.work/DarkFogWorkshop-TEST/backups/20261229-085606-47403e2523ff489f9d806150d7c8263c.zip`。

## 选择器黑雾材料时有时无（2026-12-29）

### 现象与根因

- 玩家反馈：非黑雾模式存档里，物流塔槽位的「物品选取」有时看不到六种黑雾材料，过一会儿或重开窗口又能看到。
- 根因是 **DSPCore 0.3.0 的 PickerRuntime**：它在 `UIItemPicker.RefreshIcons` 上以 `Priority.Last` 后缀调用 `PickerRuntime.RefreshItemPicker`，把 `indexArray`/`protoArray` **整表清空重建**，再按 `showAll || ShowLocked || history.ItemUnlocked(id) || InventoryDisplay.HasItem(id)` 过滤。非黑雾存档中 5201–5206 的 `UnlockKey = -2` 未解锁；`showAll` 来自 `GameMain.sandboxToolsEnabled`，而 `UIItemPicker.Close()` 会把它清成 false。于是第一次打开（`showAll=false`）时，本模组旧 postfix（默认优先级 400）先补写，随后 DSPCore 的 `Priority.Last` postfix 整表重建把六种材料清掉；重开物流塔窗口等路径把 `showAll` 置 true 后又显示，表现为时有时无。
- 隔离测试此前只复制 DarkFogWorkshop 与探针，没有带 DSPCore，所以没覆盖到这条共存路径。

### 修改

- `DarkFogItemPickerPatch.RefreshIcons_Postfix`：加 `[HarmonyPriority(Priority.Last)]` 与 `[HarmonyAfter("org.dspmodding.dspcore")]`，排在 DSPCore 整表重建之后补写。
- 新增 `OnTypeButtonClick_Postfix`：在 `UIItemPicker.OnTypeButtonClick` 返回后（即内部 `RefreshIcons` 及其所有 postfix 都跑完之后）再补写一次，覆盖 `_OnOpen` 与「物品/建筑」页签切换，不依赖 Harmony 优先级。
- 仍只对 `UIStationStorage` 宿主、`currentType == 1` 生效；已存在的材料跳过，格位被占则顺延到最近空格；新增一次性 `[选物品]` 诊断日志（记录 `showAll` 与补写格位）。
- 未改 DSPCore；未改选物品窗口布局、文案与选择逻辑。

### 证据

| 项目 | 结果 |
|---|---|
| 隔离回归 | 请求 `795ffe5bd611449fbb86b6e96f8cb519`，`build=69c00e03`，14 PASS / 0 FAIL。私有 profile 现在复制 TEST 的 DSPCore 0.3.0 与 preloader；新增 `picker-darkfog` 断言：`showAll=false`、`currentType=1`、5201–5206 位于 `104/106/108/107/11/105` 且图标索引非 0。 |
| 无 DSPCore 对照 | 请求 `4de0150c535747e4943a10a21ef84573`，`DFW_LIVE_SKIP_DSPCORE=1`，同样 14 PASS / 0 FAIL、`picker-darkfog` 通过；证明软依赖缺失时仍能独立补显。 |
| 运行日志 | `LogOutput.log` 出现 `Loading [DSPCore 0.3.0]` 与 `[选物品] source=UIStationStorage currentType=1 showAll=False appended=[5201@104,5202@106,5203@108,5204@107,5205@11,5206@105]`。 |
| 画面 | [选物品窗口（隔离实机）](../tests/Live/out/795ffe5bd611449fbb86b6e96f8cb519/picker-darkfog.png)。 |
| 离线检查 | `Checks` 48 PASS / 0 FAIL（[报告](evidence/offline-checks-69c00e03.txt)，`dfw_fixture_evidence` `ok=true`）；`test_package.py` 8/8。 |
| 本地导入 | `dist/DarkFogWorkshop-1.1.7.zip` SHA-256 `e29d614376862f82c7e1062d18872696dea445ab2cd63813e57d70fbc0c1812f`；DLL SHA-256 `35781d3c9a692614ad5b3bc929ca9d8ae03f73b475199bb5ff9e5235a4f1a7a2`。TEST 条目 `TTenYX-DarkFogWorkshop` 1.1.7、`enabled: true`、`onlineSource: false`；`r2_import_evidence`、`r2_offline_deploy_check` 一致。 |

### 边界

- 隔离回归覆盖的是**非 sandbox、非黑雾模式**（`showAll=false`）的最坏路径；玩家当前测试档日志显示 `sandbox=True`、`showAll` 可能为 true 的路径未在实机重跑，但补写在 DSPCore 重建之后，`showAll` 两种取值都覆盖。
- R2 客户端里的停用/启用往返仍未实测（原因同上）。

## 整批入库、在途预留与站窗排版（2026-12-29 20:59）

本地 1.1.7，构建 `5847980b`，仅导入 TEST，未升版、未上传。按[设计计划书](../../../0.MOD设计目标/DarkFogWorkshop/黑雾工坊优化-设计计划书.md)第 4–10 轮和[预览 02](../../../0.MOD设计目标/DarkFogWorkshop/previews/黑雾工坊-生产与补仓-预览02.png)实施。用户明确选择**所有已开启塔跟随全局每塔速率**，未采用审查阶段的逐塔锁速建议。

### 机制与界面

- [批次试算](../BatchPlan.cs)供实际生产与界面共用。分别预留本地、远程正向订单，待发订单不抵消；第 1 格补仓也使用同一容量判定。预留已足不扣费、不积累欠款。按实际扣掉的各级矩阵计算加成。只有当本批整件都能入库时才扣料，容量不足的槽不拖停其他可生产槽；高速情况下，分段处理先装满的格子。
- 保留原版存档和现有 22 个配置键。关闭累积的严格逐帧取整不变，站名旁区分「本帧不扣料」和「只耗不产」。未满一颗的进度、未满一件的余款及补仓授权均不随存档恢复。此次解决的是单批已付整件因仓位不足而留在内存的问题，不是新增跨档账本。
- [站窗浮窗](../WorkshopTipLayout.cs)复用原版提示框，优先在站窗外停靠。生产与补仓分别显示；双栏算力表的两侧独立查价，不是行对行配方。确认框说明全局调速、独立消费和成就影响。中文、英文玩法见[使用说明](../README.md)。

### 验证

| 项目 | 结果 |
|---|---|
| 构建和离线回归 | 测试工程、独立 Release 和实机探针均为 0 警告、0 错误。测试引用 DLL 与独立构建相同。[85 项通过，0 失败](evidence/offline-checks-5847980b.txt)，含 6,000 组随机订单、混合增产、库存与点数守恒对照。打包导入脚本临时目录测试 8/8。 |
| 结算对照 | 80 个电磁矩阵、40 个增产点，单颗与两颗合批均得 85 个碎片。单颗宇宙矩阵需 60 格，余 59 格不扣，刚好 60 格扣 1 颗；4 级增产改为需 75 格。库存 4,000 加在途 1,000 已满时，3,600 帧不扣元数据；另用掉 100 个后只补 100 个。 |
| 隔离实机 | 请求 `3635628cf2e844e7bbe936159bd68098`，PID 8788，DSP 0.10.35.29659、DSPCore 0.3.0、1600 × 900，独立内存和平世界。 [17 项通过，0 失败](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/selftest.log)；[启动记录](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/LogOutput.log)有构建戳和 22 项注册。 |
| 保护与清理 | [回执](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/run-info.json)：自然退出、退出码 0，1,603 项受保护存档前后清单相同，配置未变，私有插件已清理。只使用内存模拟余额，整轮扣 11 点；合成在途覆盖期间 27 帧新增消耗 0、能量碎片增加 1。 |
| 画面 | 10 张整屏 PNG 均回读。中文摘要 392 × 300、英文 510 × 300、双栏算力表 424 × 244，距离站窗均为 12 个 UI 单位。英文标题、状态、矩阵名、补仓、产量、增产及中文容量／在途说明共 10 个区域通过对比像素检查。较早「更换矩阵后旧确认失效」用例的短时提示仍在部分截图右下角，后续重新确认已成功。 |

实拍：[中文摘要](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/enabled-zh.png) · [双栏算力表](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/prices-zh.png) · [英文摘要](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/enabled-en.png) · [待腾位](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/batch-zh.png) · [容量不足](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/capacity-zh.png) · [在途已足](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/inbound-zh.png) · [补仓确认](../tests/Live/out/3635628cf2e844e7bbe936159bd68098/confirm-zh.png)。

### TEST 导入与边界

- 测试包 [DarkFogWorkshop-1.1.7.zip](../dist/DarkFogWorkshop-1.1.7.zip)，165,104 字节，SHA-256 `1ba23875b0ffc2ae03906ed846b8e55be9a5211a5562c402222ba835bba9f90b`；DLL SHA-256 `73a0672faee5eae9ad8d63efde4f393ea83ab99cc4c1ea625abeb6e187dab0e8`。带作者前缀的原发布归档未覆盖。
- `TTenYX-DarkFogWorkshop`，`1.1.7`，`enabled: true`，`onlineSource: false`。自动导入请求 `7ed47dd170714fe7abd0d27ccf3b33f5` 于 20:59:43 完成。[自动导入日志](../../../.work/DarkFogWorkshop-TEST/auto-deploy.log#L13-L16) · [替换前备份](../../../.work/DarkFogWorkshop-TEST/backups/20261229-205942-7ed47dd170714fe7abd0d27ccf3b33f5.zip)。
- 缓存：`C:\Users\Administrator\AppData\Roaming\r2modmanPlus-local\DysonSphereProgram\cache\TTenYX-DarkFogWorkshop\1.1.7`。档内：`C:\Users\Administrator\AppData\Roaming\r2modmanPlus-local\DysonSphereProgram\profiles\TEST\BepInEx\plugins\TTenYX-DarkFogWorkshop`。包、缓存和档内五件套逐文件相同，条目、版本、图标与启用状态脱机检查一致。
- 本轮在途由探针设置订单字段，不是实际派船。未做真实账号消费、玩家存档读写、其他分辨率、TEST 全套模组重启、R2 客户端的停用／启用往返。下次打开 R2 时可核对列表图标与停启；实际 TEST 游戏启动后应见 `DarkFogWorkshop v1.1.7 ready; build=5847980b`。

## 原版折角浮窗与未解锁成就（2026-12-29 21:39）

使用[确认版静态预览](../../../0.MOD设计目标/DarkFogWorkshop/previews/黑雾工坊-折角与未解锁成就.png)中的折角毛玻璃效果。只对工坊的悬浮提示替换底图，按原版 `Prefabs/MessageBox VE` 的 `Window/Body`、`Body/border`、`shadow` 复用三层图形，独立材质采样实时模糊背景，不复制窗口控制器，不改全局提示。摘要和双栏算力表仍为 392 × 300、424 × 244，距离站窗 12 个 UI 单位。

打开确认框时按 `LDB.achievements` 的 `AllowUseProperty == false` 和原版 `AchievementState.unlocked == false` 双重筛选，名称用当前语言。只列已核实为未解锁的项，缺数据时明确提示。消耗元数据的记账逻辑未改，只有实际扣费才置成就限制标记。本档已受限时改用「已受元数据限制」，不误报新增限制。原版 29659 成就表 128 项，其中 7 项受限，具体名单以游戏运行时为准。

- [离线 91/91](evidence/offline-checks-e3994305.txt)；独立构建和两个测试项目均 0 警告、0 错误，打包工具 8/8。新增已解锁过滤、全部完成、已有标记、缺失状态、部分状态、英文界面等用例。
- [实机 19/19](../tests/Live/out/d3891d60f807477eaae75ccc5c0561c1/selftest.log)，[回执](../tests/Live/out/d3891d60f807477eaae75ccc5c0561c1/run-info.json)：1600 × 900，独立内存世界，10 张整屏可用。原版三层精灵、独立模糊材质、非射线、原模板未改及对齐均通过。隔离游戏当时读取的受限未解锁数为 0，弹窗正确不列名；在成就状态副本中另测仅剩 63、113 时只返回这 2 项，不改平台成就。副本结果是文本断言，不是实际账号的未解锁清单。仅使用模拟元数据；退出码 0，1,603 项受保护存档和配置清单未变，私有插件已清理。
- [生产摘要](../tests/Live/out/d3891d60f807477eaae75ccc5c0561c1/enabled-zh.png) · [双栏算力表](../tests/Live/out/d3891d60f807477eaae75ccc5c0561c1/prices-zh.png) · [补仓确认](../tests/Live/out/d3891d60f807477eaae75ccc5c0561c1/confirm-zh.png) · [空塔说明](../tests/Live/out/d3891d60f807477eaae75ccc5c0561c1/empty-help.png) · [英文摘要](../tests/Live/out/d3891d60f807477eaae75ccc5c0561c1/enabled-en.png)。部分截图中留有上一条失效确认用例的短时提示，随后重新确认已成功。
- TEST 本地导入 `TTenYX-DarkFogWorkshop` 1.1.7，`enabled: true`，`onlineSource: false`。缓存与档内目录同上。导入脚本于 21:39:42 完成，三方五件套逐文件一致。[日志](../../../.work/DarkFogWorkshop-TEST/auto-deploy.log#L17-L20) · [替换前备份](../../../.work/DarkFogWorkshop-TEST/backups/20261229-213941-882fe17151104a9fa82beea1e486bcc9.zip)。未升版、未上传。尚未重启完整 TEST 和核对 R2 客户端停用/启用。
- [安装包](../dist/DarkFogWorkshop-1.1.7.zip) 167,174 字节，SHA-256 `119acb1380ce80c3a8a75dff6d08be31e0e3f232d96b80cfad69d557abdcaa42`，主 DLL SHA-256 `9875f85978483a9f7b85a69ca385b3ae108fef2afa2f6824d586ec24bfc5e701`，构建戳 `e3994305`。

## 1.1.8 发布构建（2027-01-01）

用户确认目标版本 **1.1.8**、沿用现有 `icon.png`（256×256，SHA-256 `59a6b6ea…`），并要求发布到 Thunderstore 与 GitHub（推送 `main` + tag + Release 附 ZIP）。本轮只上传，不部署本机 TEST 档。

### 版本与文案

- 升版 1.1.8：`manifest.json`、`DarkFogWorkshop.csproj`、`thunderstore.toml`、`CHANGELOG.md`、`DarkFogWorkshop.cs` 的 `PLUGIN_VERSION`；同步 `tools/package.py` 的 `VERSION`、导入等待器/测试的 1.1.8 条目、`tests/Live/LiveProbe.cs` 与 `tests/Live/run_isolated.py` 的版本断言。
- `CHANGELOG.md` 新增 1.1.8 条目，并把 1.1.7 条目恢复为线上 1.1.7 的实际内容（DSPCore 0.2.0 适配）；`README.md` 的更新日志加 1.1.8 摘要。
- `.gitignore` 增加 `dist/`、`tests/**/out*/`、`tools/*.log` 等，仓库不提交构建产物与实机截图目录。

### 证据

| 项目 | 结果 |
|---|---|
| 独立 Release 构建 | 0 警告、0 错误。DLL 79,872 字节，SHA-256 `60263fac0398d1e04d158eb62b32e4a623abb7d21a7aecf66d8b12095dd6030a`，构建戳 `c5763c58`。 |
| 离线回归 | 91 PASS / 0 FAIL（[offline-checks-c5763c58.txt](evidence/offline-checks-c5763c58.txt)）；`dfw_fixture_evidence` 以 `expected_build=c5763c58`、`expected_sha256=60263fac…`、`expected_pass=91` 复核 `ok=true`。 |
| 打包与版本检查 | `tools/test_package.py` 8/8；`release_check.py --mod .` `OK DarkFogWorkshop 1.1.8`；`plugin_version_literals` `consistent`（`PLUGIN_VERSION=1.1.8`）。 |
| 隔离实机 | 请求 `687159a9d77e4e5d8d85255c99934445`，PID 52276，DSP 0.10.35.29659、DSPCore 0.3.0、1600×900、独立内存世界，[19 PASS / 0 FAIL](../tests/Live/out/687159a9d77e4e5d8d85255c99934445/selftest.log)；`main_build=c5763c58`，10 张整屏 PNG 可用。 |
| 保护与清理 | [回执](../tests/Live/out/687159a9d77e4e5d8d85255c99934445/run-info.json)：`state=PASS`、退出码 0、自然退出；1,609 项受保护存档前后清单相同、配置未变、私有插件已清理。日志出现 `Loading [DarkFogWorkshop 1.1.8]` 与 `DarkFogWorkshop v1.1.8 ready; build=c5763c58`。 |
| 发布包 | `dist/TTenYX-DarkFogWorkshop-1.1.8.zip`（与 `dist/DarkFogWorkshop-1.1.8.zip` 同字节），167,882 字节，SHA-256 `bcdce339341021926ac0902280e942239930347ebba815df658c15bda4ca6190`；包内 DLL 与独立构建逐字节一致。 |

本机 TEST 档未改动，仍为 1.1.7 构建 `e3994305`；上传结果见下方「发布记录」。

## 发布记录（2027-01-01）

- **Thunderstore**：`tcli publish --file dist/TTenYX-DarkFogWorkshop-1.1.8.zip --config-path thunderstore.toml` 输出 `Successfully published TTenYX-DarkFogWorkshop`。版本页 `https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/DarkFogWorkshop/v/1.1.8/` 与社区页均 200。
- **直链下载件**：167,882 字节，SHA-256 `bcdce339341021926ac0902280e942239930347ebba815df658c15bda4ca6190`，与本地发布包逐字节一致；包内 DLL SHA-256 `60263fac0398d1e04d158eb62b32e4a623abb7d21a7aecf66d8b12095dd6030a`。
- **GitHub**：发布提交 `a433fcfe1556b0009beeafbf4b5ea76085cced59` 已推送到 `TTenYX/TTenYX-DSPMods` 的 `main`（只改 `DarkFogWorkshop/` 下 37 个文件；`release_scope_evidence` `pass`）；tag `DarkFogWorkshop-v1.1.8` 指向该提交；[Release](https://github.com/TTenYX/TTenYX-DSPMods/releases/tag/DarkFogWorkshop-v1.1.8) 附件 `TTenYX-DarkFogWorkshop-1.1.8.zip`，下载件同为 `bcdce339…`。
- **审核状态**：Thunderstore 新版本通常先记 `unreviewed`，以版本页 200 与直链哈希为准；本版本页已 200。
- **未部署**：本机 TEST 档仍为 1.1.7 构建 `e3994305`；本次只上传，未改 cache/plugins。

# AutoMiner 0.5.0 Nebula 联机适配验收（2027-01-02）

本轮先完成离线实现与静态预览，随后在用户许可下完成隔离实机验收：单机隔离回归 PASS，Nebula 0.9.27.52 专服 + 客户端联机验证 14/14 PASS。版本保持 `0.5.0`，未部署 TEST、未打包、未上传。

## 范围与定稿

- 根因：AutoMiner 原实现用 `WorldOps.TopUp`/`TakeOne`/`SpawnPrebuild`/`ApplyReplacement` 直接改本地工厂，绕过 `BuildTool_Click.CreatePrebuilds`；Nebula 以该入口作为联机请求边界，因此客户端扣料/生成本地预建而服务端没有记录。不是 Alt+Q 队列问题。
- 安全路径：单簇小矿机/大矿机、Alt+Q 多目标队列、整星批量大矿机、自动补电、补齐电网、自动铺地基。只从本人手持/背包扣矿机、电塔与地基物品；不排白模、不从星球存货 TopUp。提交后核对回播（玩家/工厂/机型/位置/朝向/矿脉参数/filter/供料状态）与库存减少数，15 秒超时；不一致、断线、会话切换或异常时熔断停队列/批量并提示重连，不重发、不退款。
- 提交前失败（搜索超时、已有矿机覆盖等）仍按原队列规则跳过并继续。
- 自动补电/补齐电网与自动地基纳入联机：电塔分批提交（每批 ≤16 个节点，逐批确认）；自动地基通过补齐原版 `BuildTool_Reform` 状态后调用原版 `FlattenTerrainReform`/`SetSandCount`/等价 `Pay`，避免直接 `DoFlattenExecute` 误扣手持矿机；单机保留原快路径。
- 不兼容的 9 类功能（单点/批量拆旧替换、大矿机双机复用、恢复掩埋矿物、300% 调速、自动前往/自动补料、密铺当前采矿机、油井放置/旋转、轨道采集器、允许全球范围单点铺设）在联机中默认不生效，保存的配置值不变；显式启用/点击时弹原版确认框（文案：“当前{功能}功能可能与联机功能兼容性未验证，请谨慎使用”，按钮“取消 / 仍然启用”），确认后仅本次联机按单机逻辑执行。入口不隐藏、不置灰，界面带 `*` 标注；主面板与设置窗在联机态显示标注/等待服务器确认状态。
- 详见 [计划书 grill 节](../../../0.MOD设计目标/AutoMiner/计划书.md) 与 [设计与验收](设计与验收.md)。

## 静态界面预览

- [联机态界面预览](previews/nebula-mp-ui-preview-20270102.png)（1600×1667，非 Unity／游戏内渲染）：设置窗联机未验证项（默认不生效、带 `*`）、原版确认框示意、Alt+Q 队列“等待服务器确认本簇…”状态与脚注。
- SHA-256：`00fd1f7f9e027a3c791fd0caaf68c13ac3f0efc7d8cf68fa6bfd50f14ad2ad6f`。
- 本预览为实机前定稿示意；实机联机界面截图见下节，已由真实 Nebula 客户端截取。

## 构建与离线检查

- 构建：`dotnet build .\AutoMiner\AutoMiner.csproj -c Release -t:Rebuild "-p:DspManaged=..." "-p:BepInExCore=..."`，真实 0.10.35.29659 程序集，**0 警告 0 错误**。
- MVID：`305785e1`；`AutoMiner.dll` 494,592 字节，SHA-256 `8a03c3dfa98426ac9ea72351d5397c4ac83bae339a42d535702f4a203cc789cd`。
- 离线检查：`dotnet run --project .\AutoMiner\tests\AutoMiner.Checks.csproj -c Release "-p:DspManaged=..." "-p:BepInExCore=..."` → **`AutoMiner offline checks: 25145 passed`**（原版 Assembly-CSharp，无 Unity 场景）。
- `tests/AutoMiner.Checks.csproj` 已排除 `tests/Live/**`，避免联机探针源码与其 `obj` 生成文件被编入离线检查工程。
- 新增 `tests/Program.NebulaChecks.cs`：联机安全/旧路径规则矩阵、库存限额与电塔批次、熔断判定、回播匹配（矿机/电塔）、请求队列与重连、联机默认关闭/显式启用辅助逻辑、`FoundationWork` 原版改革状态路径、Nebula 无程序集引用与无手动扣料/退款/储物箱调用的 IL 断言，以及确认框文案/设置接线检查。
- 原有 25065 项单机/规划/界面/队列/电网断言全部保持通过；总计数 25145。

## 隔离实机验收（2027-01-02）

所有实机均在独立副本与私有文档/存档目录中执行，不写 TEST 主档、不改 TEST 配置、不部署 R2。游戏与 Nebula 版本：0.10.35.29659 / Nebula 0.9.27.52（Client 与 Dedicated Server）。测试期间发现外部 TEST 档有窗口活动，按规则等待其自然退出后才启动；未结束任何非本会话启动的 `DSPGAME`。

### 单机隔离回归

- 命令：`python tests/Live/run_isolated.py --confirm-single-launch --sha256 8a03c3dfa98426ac9ea72351d5397c4ac83bae339a42d535702f4a203cc789cd`
- 请求：`afcbb9710c574be398b71d762c50ac31`；构建 `305785e1`；探针 SHA-256 `a0bb4104344b418ba29626a85886c21b3f2b7c4edf9074e291dab164440b25dd`。
- 结果：**`SUMMARY PASS=78 FAIL=0`**；自然退出码 0；受保护存档 1609 项前后一致（清单 SHA-256 `ea7cf7571c252037b798ee139aeed31ec72c3fe96d7afff1f1d9104e78b1c54d`，无新增/变更文件）；受保护配置未变；16 张 1600×900 整屏截图。
- 覆盖：0.5.0 的队列、矿簇地图、详情、联机文案、批量、补电/电网与设置窗回归；结果见 [单机证据](evidence/single-live-20270102/selftest.log) 与 [回执](evidence/single-live-20270102/run-info.json)。

### Nebula 专服 + 客户端联机

- 环境：独立 `server` 与 `client` 两份游戏副本；私有 BepInEx profile 仅含 Nebula 0.9.27.52 及其依赖（ErrorAnalyzer / IlLine / LDBTool / DSP Mod Save / CommonAPI / NebulaAPI / BulletTime / NebulaCompatibilityAssist）与 AutoMiner 0.5.0 + `AutoMiner.NebulaProbe`；专服 `-nebula-server -batchmode -newgame 1234567 64 1`，客户端 1600×900、进程静音、窗口移出屏幕；环回端口 18469。
- 命令：`python tests/Live/run_nebula_isolated.py --confirm-single-launch --sha256 <主 DLL SHA-256> --probe-sha256 <探针 DLL SHA-256>`
- 请求：`ce168de9d61b4748aca0daa1875d97dd`；构建 `305785e1`；探针 SHA-256 `7f421144cbf2d0b8e5f5c37ba36a078fd7cb89819ceced3337ad00a68b173c69`；客户端构建戳 `build=305785e1`。
- 结果：**`SUMMARY PASS=14 FAIL=0`**。专服确认 `Listening server on port 18469`、`Game load completed` 后客户端连接；客户端大厅星图显示 `seed=1234567 stars=64 slider=32..64`（原版滑块范围 32–64），无 `LobbyResponseProcessor` 空引用。
- 逐项：

| 断言 | 结果 |
|---|---|
| 联机会话与 `NebulaPlacement.Active` | PASS；`Active=True`，星球 103、矿脉 595 |
| 个人库存注入（仅客户端测试夹具） | PASS；小矿机 30、大矿机 8、电塔 120、地基 4000 |
| 单簇小矿机（`OreWork.Start` → Nebula 提交） | PASS；请求 9 台，回播新增 9、背包/手持减少 9；`waitingSeen=True` |
| 单台大矿机 | PASS；请求 1 台，回播新增 1、库存减少 1 |
| 整星批量大矿机（`StartBatch`） | PASS；请求 2 台，回播新增 2、库存减少 2 |
| 自动补电（`PowerWork` 联机分批） | PASS；`committed=2 funded=2 white=0 nodesDelta=2 stockDelta=2 foundations=0`，无白模、无星球存货 TopUp |
| 联机兼容确认框 | PASS；默认关闭，弹框显示，关闭取消后仍为关闭 |
| 联机主面板 / 设置窗 | PASS；真实客户端中均可见，见截图 |

- 保护与清理：受保护存档 1610 项前后一致（清单 SHA-256 `efc107382cf6c653c5f376257d8efb9823562ce98d76ac0bb8e3afdb4070569d`，无新增/变更文件）；受保护配置未变；客户端 `audio_mute` 证据 `saw_session=True`、`verified_muted=78`、`last_error=null`；客户端自然退出码 0；专服为测试自启进程，客户端退出后由测试脚本结束（退出码 1 属预期）。
- 证据：[selftest.log](evidence/nebula-mp-live-20270102/selftest.log)、[run-info.json](evidence/nebula-mp-live-20270102/run-info.json)、[客户端日志](evidence/nebula-mp-live-20270102/client-LogOutput.log)、[服务端日志](evidence/nebula-mp-live-20270102/server-LogOutput.log)、[探针轨迹](evidence/nebula-mp-live-20270102/client-probe-trace.log)。完整目录另见 `tests/Live/out/ce168de9d61b4748aca0daa1875d97dd/`。
- 实机截图（1600×900，真实 Nebula 客户端）：
  - [联机兼容性确认框](previews/nebula-mp-warning-live-20270102.png)，SHA-256 `c34fd5a9f98d2d25dd82d7d63fbaf60b5761a1a695164592250890f5518da4c6`。
  - [联机主面板](previews/nebula-mp-panel-live-20270102.png)，SHA-256 `f68248ea8021f5ed42c1ad33f635bb9bc5f56e10dfbb908471ab7f813f7f88b9`。
  - [联机设置窗](previews/nebula-mp-settings-live-20270102.png)，SHA-256 `38ba16f2930359621acb6c768039dae2a2cc25cfcf2125f7b0c045d45aba302d`。

### 联机联调记录的报错与根因

首次专服启动使用了 `-newgame 1234567 1 1`（星数 1），随后又试过 20。原版 `UIGalaxySelect` 的星数滑块实际范围是 32–64（`OnStarCountSliderValueChange` 只在回调内夹取，滑块自身会把越界值拉回范围）。客户端收到大厅响应后：

1. `LobbyResponseProcessor` 设置 `galaxySelect.gameDesc` 并调用 `SetStarmapGalaxy`；
2. `UpdateUIDisplay` 把越界星数写入 `starCountSlider.value`，滑块夹到 32 并触发 `onValueChanged`；
3. 回调把 `gameDesc.starCount` 改为 32 并重入 `SetStarmapGalaxy`，新 GalaxyData 覆盖 `starmap.galaxyData` 时对旧对象调用 `GalaxyData.Free()`，`Free()` 把 `stars` 置空；
4. 外层 `UpdateUIDisplay` 继续遍历旧 `galaxy.stars`，在 `IL_013C` 的循环条件处空引用。

因此该 `UIGalaxySelect.UpdateUIDisplay` 空引用是**测试脚本传入非法星数**导致，不是 AutoMiner 联机逻辑或 Nebula 本体问题。测试脚本改用原版默认星数 64 后，客户端日志不再出现该错误；脚本同时增加“新游戏星数必须在 20–80 且客户端滑块范围内”的启动断言，探针额外记录 `slider=32..64` 与星数。

## 未验证与边界

1. 联机实机覆盖了整条 Nebula 提交/回播链路（单簇小/大矿机、批量大矿机、自动补电、库存扣减与回播核对）、联机兼容确认框和联机主面板/设置窗；**自动地基的联机路径**（`FoundationWork.TryLayMultiplayer`）、**补齐电网中需要地基的场景**、**Alt+Q 队列 UI 全流程与 15 秒超时/断线/会话切换熔断**在真实 Nebula 下未单独实机触发（前两者本轮 `foundations=0`；队列规则由离线断言与探针直接驱动 `OreWork.StartBatch` 覆盖）。上述边界仍按离线断言与代码核对为准。
2. 本轮为单客户端 + 专服；未测试多客户端并发抢矿、主机（非专服）模式、断线重连与长时间稳定性；未验证不兼容 9 类功能确认后实际执行的联机后果。
3. `NebulaPlacement` 通过反射读取 Nebula 0.9.27 的 `NebulaWorld.Multiplayer.Session`/`Factories`/`LocalPlayer` 等内部属性，并检查 `BuildTool_Common_Patch`/`BuildTool_Common_Transpiler`/`PlanetFactory_patch`/`Player_Patch` 的补丁名；Nebula 更新后若内部名变化会按设计暂停/拒绝，必须重新适配并实机验证。
4. 联机自动地基的联机实现保留原版 `BuildTool_Reform` 状态与 Nebula 同步包字段，但不调用私有 `DoFlattenExecute`（避免其无条件下扣手持矿机）；实机仍需确认 `FoundationBuildUpdatePacket` 的索引/样式/中心/沙土在服务端与其他客户端完全一致，且地基物品扣料与单机一致。
5. 不兼容功能经确认后按单机逻辑执行（直接本地扣料/改世界），未获得 PR #2 的联机安全保证；默认关闭时不影响安全路径。
6. 未做 R2 部署、打包、上传、版本号变更、changelog 变更；TEST 与公开 0.5.0 构建保持不变。单机隔离回归由共享围栏按进程静音运行；该回执未单列音频字段，Nebula 客户端回执有静音证据。

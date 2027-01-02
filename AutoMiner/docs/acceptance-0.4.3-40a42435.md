# AutoMiner 0.4.3 开发构建验收：矿簇形状与覆盖详情（40a42435）

## 构建与包

- 构建：`40a42435`（MVID 前 8 位），0.10.35.29659 真实程序集 `-t:Rebuild`，0 警告、0 错误。
- DLL：`bin/Release/netstandard2.1/AutoMiner.dll`，426,496 字节，SHA-256 `a3478b473154b6f1043c2f97c4b4c93ef72cce48ab4ec2164beab41fb2f987a5`。
- 完整包：[AutoMiner-0.4.3-dev-depositmap-40a42435.zip](../dist/AutoMiner-0.4.3-dev-depositmap-40a42435.zip)，2,422,532 字节，SHA-256 `fd223c8c5fc6866c4ff725a3198eb6863d5c8f2ae4dd45d5a6f9eb15d8879c5d`。
- 离线：`AutoMiner offline checks: 24525 passed`；新增 `Program.MapChecks.cs` 覆盖矿点三态、已建优先、待建预建参数（含大型矿机 2048 偏移）、油井、逐簇绑定、切平面方向与 1680/1600/918 布局。

## 隔离实机（1600×900）

- 请求号：`b42e15d90b8b4cc49f747adaeea35202`；`run-info.json` 的 `state=PASS`、`main_build=40a42435`、`main_sha256` 与构建件一致。
- 自测报告：`SUMMARY PASS=29 FAIL=0`，位于 [selftest.log](../tests/Live/out/b42e15d90b8b4cc49f747adaeea35202/selftest.log)。
- 新增关键断言：
  - `PASS live deposit map :: wide=True root=1544 table=870 pane=608x594 x=888 plot=576 points=6 states=0/0/6 title=铁矿脉 #01 tip=True`
  - `PASS live deposit map selection :: title=铁矿脉 #02 expected=#02 covered=0/0 selectedEdge=True`
- 整屏截图：[deposit-map-live-1600x900.png](previews/deposit-map-live-1600x900.png)（选中铁矿脉 #02 的实机画面）；原始留档 `tests/Live/out/b42e15d9.../live-deposit-map.png`、`live-deposit-map-selected.png`。
- 受保护存档清单 1603 项前后一致；配置未变；临时探针已移除。本轮只启动隔离副本，未读 TEST 主档。
- 只读复核：MCP `autominer_deposit_map_evidence` 对请求 `b42e15d90b8b4cc49f747adaeea35202` 返回 `consistent`（`build=40a42435`、`29/29`、`map_checks` 含宽屏/点数/三态/悬停与选中条证据、8 张截图哈希一致）；6 项离线单测通过。

## TEST 部署（2026-12-30 19:04）

- 静默等待器进程 54232 检测到游戏与 r2modman 均未运行后完成导入；`dist/auto-deploy.log` 记录 `verified`。
- 包、`cache\TTenYX-AutoMiner\0.4.3`、`profiles\TEST\BepInEx\plugins\TTenYX-AutoMiner` 六文件逐项一致，`r2_import_evidence` 为 `consistent`；`r2_offline_deploy_check` 为 `consistent`；`r2_entry_sanity` 为 `ok=true`。`mods.yml` 未改写，条目 `TTenYX-AutoMiner 0.4.3` 保持启用。
- 备份事务：`profiles\TEST\_deploy_backups\TTenYX-AutoMiner\20261230-190419-tng2ic_3`。
- R2 界面名称/图标与停用→启用往返未打开界面复验；TEST 启动日志未因本次部署而更新，构建加载证据来自隔离实机日志的 `build=40a42435`。

## 未覆盖边界

- 隔离沙盒没有已建矿机，整屏图只显示橙色「无矿机覆盖」；绿色已建、蓝色仅待建与矿机图标由离线数据断言和静态预览覆盖，未在实机画面中逐色核对。
- 1680 精确宽度只在离线布局与静态预览中验证；实机是 1600 屏下的 1544 自适应宽度。3200×1800 未跑。
- 悬停提示校验了原生 `UIButton.tips` 的 corner/title/text，没有用真实鼠标悬停截图；缩放/拖动按设计不支持。
- 气巨采集器列表回退 918 仅离线布局验证，未在实机气巨列表复测。
- 未上传 GitHub / Thunderstore，未改版本号。

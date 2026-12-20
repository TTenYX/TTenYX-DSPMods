# ItemExchanger 构建、打包与 TEST 部署

## 路径

| 用途 | 路径 |
| --- | --- |
| 工程 | `1.我的MOD\ItemExchanger\ItemExchanger.csproj` |
| 程序集 | `1.我的MOD\ItemExchanger\bin\Release\netstandard2.1\ItemExchanger.dll` |
| 完整包 | `1.我的MOD\ItemExchanger\dist\ItemExchanger-0.1.0\` |
| ZIP | `1.我的MOD\ItemExchanger\dist\ItemExchanger-0.1.0.zip` |
| 日志 | `%APPDATA%\r2modmanPlus-local\DysonSphereProgram\profiles\TEST\BepInEx\LogOutput.log` |
| R2 cache | `%APPDATA%\r2modmanPlus-local\DysonSphereProgram\cache\TTenYX-ItemExchanger\0.1.0\` |
| R2 插件目录 | `%APPDATA%\r2modmanPlus-local\DysonSphereProgram\profiles\TEST\BepInEx\plugins\TTenYX-ItemExchanger\` |

## 构建与离线检查

```powershell
dotnet build ItemExchanger.csproj -c Release -t:Rebuild
dotnet run --project tests\LogicChecks\LogicChecks.csproj -c Release
python tools\package.py
```

离线检查必须输出 `SUMMARY PASS=36 FAIL=0`；主工程必须 0 警告 0 错误。`package.py` 会从最新 Release DLL 生成五件套 ZIP，并核对 ZIP 内 DLL 与构建件逐字节一致。

## 部署

`tools\deploy_test.py` 只在 `DSPGAME.exe` 和 `r2modman.exe` 都退出后执行。它把 dist 完整包复制到 R2 的 cache 与 TEST 插件目录，并在 TEST 的 `mods.yml` 写入/更新一条 `name: TTenYX-ItemExchanger` 的 `installMode: managed` 条目。不要只复制 DLL。

## 主要补丁点

- `CargoTraffic.MonitorGameTick`：每轮监测器更新前后清空/冲刷生成队列，确保同一 tick 内先入账再扣点。
- `MonitorComponent.InternalUpdate`：prefix 暂存并抑制原版沙盒免费分支，postfix 恢复运算符后进入点数交易逻辑（消耗即时入账，生成入队）。
- `UIMonitorWindow._OnUpdate` / `RefreshMonitorWindow`：同步新勾选项、余额与普通存档下的原生控件显隐。
- `UIMonitorWindow.OnSpawnToggleClick` / `OnSpawnSwitchButtonClick`：进入模式时写入一次预设。
- `CargoTraffic.NewMonitorComponent` / `RemoveMonitorComponent`：新放置与拆除时清掉该实体的兑换开关状态。
- `ItemExchangerPlugin` 实现 `IModCanSave`，由 CommonAPI DSP Mod Save 负责每存档导入/导出。

## 回退

删除 TEST 插件目录 `TTenYX-ItemExchanger` 和 cache 目录，或把 `mods.yml` 中该条目标为 `enabled: false`（R2 方式为文件改名 `.old`）；原版监测器逻辑不改写，卸载后恢复原版行为。存档中的 MOD 数据由 DSPModSave 隔离保存。

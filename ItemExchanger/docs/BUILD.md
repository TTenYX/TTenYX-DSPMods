# Item Exchanger 构建与测试

## 离线构建

在项目目录使用已安装的游戏程序集和 BepInEx 引用。`DspManaged` 指向 `DSPGAME_Data/Managed`；`BepInExCore` 指向测试档的 `BepInEx/core`，同一档必须提供 DSP Mod Save 1.2.2。

```powershell
dotnet run --project tests/LogicChecks/LogicChecks.csproj -c Release
dotnet build ItemExchanger.csproj -c Release -t:Rebuild "-p:DspManaged=$managed" "-p:BepInExCore=$bepCore"
dotnet build tests/Live/ItemExchanger.Live.csproj -c Release -t:Rebuild "-p:DspManaged=$managed" "-p:BepInExCore=$bepCore"
python tools/package.py --no-auto-deploy
```

离线检查应为 `SUMMARY PASS=1462 FAIL=0`。压缩包位于 `dist/ItemExchanger-0.2.0.zip`，包含主 DLL、清单、图标、两份 README 和 CHANGELOG，不包含自测插件。`--no-auto-deploy` 不写测试档。

## 维护用隔离实机

使用 Windows `python.exe`，启动前确保没有正在运行的正式游戏。隔离围栏使用同一工作区中的共享运行器、独立 X 盘目录、原名测试存档及其同名边车。运行器不需要在 TEST 安装自测插件，也不会写入 TEST。

```powershell
python tests/Live/run_shop.py --confirm-single-launch --sha256 <主DLL的SHA256>
```

需通过 189 个检查（含 41 张整屏）、游戏自然退出、玩家存档与配置前后相同。只允许 DSP Mod Save、主插件和探针；DSPCore 不在隔离环境中加载。报告和截图保存在 `tests/Live/out/`，相同版本号下也应比对实际构建与压缩包哈希。

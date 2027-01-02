# 构建与离线检查

以下命令从 AutoMiner 的上级目录运行，使用 .NET 8 SDK。默认构建使用缓存或 NuGet 引用；正式交给本机测试的 DLL 应再直接引用本机原版程序集编译。

```powershell
dotnet build .\AutoMiner\AutoMiner.csproj -c Release
```

真实程序集路径按实际安装位置设置；以下是本机路径。检查工程不加载 Unity 场景、不启动游戏、不读写存档。

```powershell
$managed = 'D:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program\DSPGAME_Data\Managed'
$core = Join-Path $env:APPDATA 'r2modmanPlus-local\DysonSphereProgram\profiles\TEST\BepInEx\core'
dotnet build .\AutoMiner\AutoMiner.csproj -c Release -t:Rebuild "-p:DspManaged=$managed" "-p:BepInExCore=$core"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet run --project .\AutoMiner\tests\AutoMiner.Checks.csproj -c Release "-p:DspManaged=$managed" "-p:BepInExCore=$core"
```

## 校验器初始化检查

.NET 8 的离线检查使用 Cecil 读取真实游戏程序集。TEST 随附的旧 MonoMod 不能在 .NET 8 上复制该方法，不能据此判断游戏运行时。用 [MonoSmoke](../tools/MonoSmoke/run.py) 在独立 Python 进程中加载游戏自带 Mono，生成原版校验器，并执行空预览检查。此检查不启动游戏、不加载 Unity 场景；未绑定 Unity 原生调用的提示属于离线宿主限制，不代表完成了游戏内的碰撞或铺设验证。需要与游戏同为 64 位的 Python。

```powershell
$game = Split-Path (Split-Path $managed -Parent) -Parent
dotnet build .\AutoMiner\tools\MonoSmoke\AutoMiner.MonoSmoke.csproj -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
python .\AutoMiner\tools\MonoSmoke\run.py $game $core .\AutoMiner\bin\Release\netstandard2.1\AutoMiner.dll .\AutoMiner\tools\MonoSmoke\bin\Release\netstandard2.1\AutoMiner.MonoSmoke.dll
```

## 部署测试档

本地候选完成离线检查后，在 AutoMiner 目录执行 `python -X utf8 -B tools/package.py dist/AutoMiner-0.4.3-dev-<build>.zip --test`，用本轮构建戳替换 `<build>`。使用新文件名，不覆盖旧包。`--test` 会校验包、构建件和现有受管条目，随后用 `pythonw.exe` 启动[静默等待器](../tools/auto_deploy_after_exit.py)。不带 `--test` 只生成 ZIP，供离线夹具使用。

等待器使用进程内快照，不结束 DSPGAME。游戏自然退出且 R2 仍占用时，仅请求 R2 正常退出。导入前在共享锁内重新核对最新请求、进程和包哈希；新请求会替代旧请求。检查 [日志](../dist/auto-deploy.log) 的请求号和 `verified` 行，再以指定开发包路径复查 `r2_import_evidence`、`r2_offline_deploy_check`、`r2_entry_sanity`。若有 `FAILED`，先检查事务备份和安装锁，不直接删除锁。

先用 [package.py](../tools/package.py) 打包完整 ZIP，默认用 [Install-Test-R2.py](../tools/Install-Test-R2.py) 直写 TEST，不启动 r2modman。须已有与项目清单版本一致且启用的 `TTenYX-AutoMiner` 受管条目；脚本只刷新同版本完整包，不改 `mods.yml`。默认只预检，游戏和 R2 都退出后使用 `--apply`，再用 `--verify-only` 或 [只读 R2 核验](<../../../9.准则与参考/dsp-tools/README.md#L159-L193>) 回读。`--expected-sha256` 填 ZIP 的完整哈希，不是 DLL 哈希。

需要界面验收时再打开 R2，确认名称、版本、图标及停用／启用往返；未打开时标记待确认。游戏启动后另外核对日志的 `build=`，不要把磁盘核验当成加载证据。

本地包保留 [实机图](<../assets/autominer-ui.png>)。公开版的 [README](<../README.md#L3>) 使用固定 GitHub 提交的 HTTPS 图片直链；公开发布前按 [Thunderstore 的 Markdown 规则](https://wiki.thunderstore.io/mods/markdown-guide.md#images) 核验匿名访问和图片哈希。只把图放进 ZIP，公开 README 不会显示它。

如果把铺设键改回 `Q`，请避开 AutoPlaceMiner 的同键功能。不需要安装、移除或改动 UXAssist。离线检查覆盖单人与 Nebula 联机提交/回播/熔断断言，不启动游戏；隔离单机与 Nebula 联机实机步骤见下。技术取舍与真机测试步骤见 [设计与验收](设计与验收.md)。

## Nebula 联机（离线 + 隔离实机）

AutoMiner 软依赖 Nebula（`dsp.nebula-multiplayer`），不引用 Nebula 程序集。联机矿机与电塔只通过 `BuildTool_Click.CreatePrebuilds` 提交，由 Nebula 发请求/回播；回播后核对机型、位置、矿脉参数、供料状态与库存差额（`15` 秒超时），不一致即熔断。联机自动地基会补齐原版 `BuildTool_Reform` 状态后调用原版地形与沙土逻辑；电塔按每批不超过 `16` 个逐批确认，只使用本人手持/背包库存。联机默认不生效的 9 类功能需在确认框中显式启用，仅本次联机会话生效。相关断言在 `tests/Program.NebulaChecks.cs`，随 `dotnet run --project .\AutoMiner\tests\AutoMiner.Checks.csproj` 一起执行；无需安装 Nebula 或启动游戏。

隔离联机实机使用 `tests/Live/run_nebula_isolated.py`：在 `X:\AutoMiner-Isolated\<请求号>` 下复制独立的 `server` 与 `client` 两份游戏、私有 profile 与文档目录；专服 `-nebula-server -batchmode -newgame 1234567 64 1`，客户端 1600×900、静音并把自启窗口移出屏幕；只连接本地环回端口。先构建主插件与 Nebula 探针：

```powershell
dotnet build .\AutoMiner\tests\Live\NebulaProbe\AutoMiner.NebulaProbe.csproj -c Release "-p:DspManaged=<Managed>" "-p:BepInExCore=<BepInEx/core>"
python -X utf8 -B .\tests\Live\run_nebula_isolated.py --confirm-single-launch --sha256 <主 DLL SHA-256> --probe-sha256 <探针 DLL SHA-256>
```

`-newgame` 的星数必须在原版 `UIGalaxySelect` 滑块范围（32–64）内，请用默认 `64`。使用 1 或 20 会让客户端在 `UIGalaxySelect.UpdateUIDisplay`（`IL_013C`）触发滑块回调重入并释放正在遍历的 `GalaxyData`，产生 Nebula 的 `LobbyResponseProcessor` 空引用报错；脚本会对专服日志的星数做范围断言，探针记录 `slider=32..64`。首轮通过记录为请求 `ce168de9d61b4748aca0daa1875d97dd`（`SUMMARY PASS=14 FAIL=0`，构建 `305785e1`），带证据与截图见 [验收记录](acceptance-0.5.0-nebula-305785e1.md#隔离实机验收2027-01-02)。专服启动时对公网 IP 查询的超时警告不影响环回联机。

## 隔离实机自测

默认真机回归使用 `tests/Live/run_isolated.py`：它复制游戏和最小 BepInEx，在独立文档目录创建 1600×900 沙盒，仅加载 AutoMiner 与 `tests/SelfTest` 探针；不写 TEST 主档、不导入 R2。先构建主插件和探针（用本文件上面的 `DspManaged`、`BepInExCore` 属性），再执行：

```powershell
python -X utf8 -B .\tests\Live\run_isolated.py --confirm-single-launch --sha256 <主插件 DLL 的 64 位 SHA-256>
```

运行器只在没有 DSPGAME 占用隔离锁时启动一次；失败不会自动重试。结果在 `tests/Live/out/<请求号>/`：`selftest.log`、`run-info.json`、`protected-before/after.json`、整屏 PNG 与日志。0.5.0 Nebula 适配轮的单机隔离回归为 `SUMMARY PASS=78 FAIL=0`（请求 `afcbb9710c574be398b71d762c50ac31`，构建 `305785e1`）；历史轮次 `24771 passed`、`PASS=32` 见 [验收记录](acceptance-0.4.3-6f340578.md)。注意探针里 `ScreenCapture.CaptureScreenshot` 在帧末才抓屏：调用截图后同帧不要立即切换选中或关窗；重开面板用 `intent` 切换而非遗留 `RequestPanelOpen=true`。

无 DSPCore 快捷键回放已接入同一隔离探针：[快捷键验收](acceptance-0.4.3-6f340578-hotkeys.md)列出 54 项断言和输入边界。在核对热键的轮次可用 `--min-pass 54`，并核对三项动作的独立断言，不以总数代替结果。

需要「先隔离自测全绿、再自动导入 TEST」时，用 `tools/verify_then_deploy_test.py`，**不要**用 `package.py --test`（它只等游戏退出就直接导入，没有隔离自测门禁）：

```powershell
# 在 AutoMiner 目录下运行；外层可用 pythonw.exe 后台静默等待（内部自动改用 python.exe 拉 run_isolated.py）
python -X utf8 -B .\tools\verify_then_deploy_test.py `
  --zip .\dist\<你的包名>.zip --zip-sha256 <64位ZIP哈希> `
  --dll-sha256 <64位AutoMiner.dll哈希> --min-pass 32 --mode wait
# 回执在 tests\Live\deploy-runs\<时间戳>\status.json；也可加 --no-deploy 只自测不导入。
# 离线单测（在 AutoMiner\tools 下）：
python -X utf8 -B -m unittest test_verify_then_deploy_test -v
```

规则要点：`--mode wait`（默认）只等用户 `dspgame.exe` 自然消失 ≥3 次进程快照，绝不主动结束游戏；`--mode now` 检测到游戏在跑立即退出码 4。若必须先测而用户游戏正在运行，先经用户明确确认并用 `CloseMainWindow()` 正常关闭，再跑本脚本。`run_isolated.py` 只接受 `python.exe`（拒绝 `pythonw.exe`），脚本内部已处理。

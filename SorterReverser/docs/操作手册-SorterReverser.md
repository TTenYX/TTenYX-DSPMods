# SorterReverser 构建和自测手册

## 离线复现

需要 .NET 8 SDK、BepInEx NuGet 源或本地缓存。原生夹具还需要本机已取证的游戏程序集。可从 `1.我的MOD` 运行以下命令，不会启动游戏、部署插件或写入游戏档位：

```bash
bash SorterReverser/tools/check.sh
```

实装目录不在默认位置时，给 `DSP_MANAGED` 传入游戏 `DSPGAME_Data/Managed` 的绝对目录。例如：

```bash
DSP_MANAGED='D:/Program Files (x86)/Steam/steamapps/common/Dyson Sphere Program/DSPGAME_Data/Managed' bash SorterReverser/tools/check.sh
```

[离线入口](<../tools/check.sh>)执行 Release 强制重建、纯连接与故障注入、实装程序集夹具、自测插件编译和构建件哈希检查。所有检查成功才打印 `ALL OFFLINE CHECKS PASSED`。脚本最后会再以独立项目重建一次主插件，因为仅作为测试项目引用重建时可能留下不同的元数据镜像；**部署哈希以这次最终独立构建为准**。游戏程序集仅供本机测试，不随 MOD 分发。纯连接测试可单跑，不需要游戏安装：

```bash
dotnet run --project SorterReverser/tests/Checks/Checks.csproj -c Release
```

## 只读 MCP 探针（可选）

工作区根有 `tools/dsp-mcp/`：零依赖 Python MCP 服务，提供游戏哈希探针、存档清单/前后比对、BepInEx 日志诊断、资源字符串搜索四个只读工具。注册方式见 `tools/dsp-mcp/README.md`（写入 desktop profile 后需重启 DSH）。它不启动游戏、不写存档，验收与部署仍走本手册的脚本。

## 重新核对实装 API

游戏更新或程序集哈希不同时，先停止使用旧测试结论。确认游戏实际版本，再从 `1.我的MOD` 执行：

```bash
game='D:/Program Files (x86)/Steam/steamapps/common/Dyson Sphere Program/DSPGAME_Data/Managed/Assembly-CSharp.dll'
sha256sum "$game"
for type in PlanetFactory FactorySystem BuildTool_Inserter GameMain GameLogic GameThreadController ThreadManager WorkerThread InserterComponent InserterRenderer PowerSystem PlanetPhysics; do
    ilspycmd -o .work/sorter-reverser-static -t "$type" "$game" || exit 1
done
```

`ilspycmd -o` 生成 UTF-8 文件。Windows 直接重定向控制台输出时，非 ASCII 字符可能以控制台代码页写出，不能用于 UTF-8 文本工具。

## 丢弃模式配置

BepInEx 加载后在当前档的 `BepInEx/config/com.ttenyx.sorterreverser.cfg` 绑定 `[General]` 下的 `DiscardHeldCargoOnReverse`。默认值为 `false`。手工改文件后重启；不监视配置文件。若配置管理器在会话中改变已载入的值，旧确认失效，需重新点击面板。用隔离存档测试丢弃模式。

## TEST 档自测（今后默认）

用户自 2026-12-03 起要求以后直接用 `TEST` 档做游戏内自测。用[run-test-profile.py](<../tools/run-test-profile.py>)：

1. 确认没有运行中的 `DSPGAME`。
2. 运行 `python -B SorterReverser/tools/run-test-profile.py --main-sha256 <已部署主插件哈希> --self-sha256 <自测插件哈希> [--fixture-save]`。脚本会备份并把自测插件复制进 `TEST`，写入一次性 `RUN_TESTS` 标记，按 TEST 档正常启动游戏。
3. 自测插件在 `TEST` 内新建一次性沙盒世界（不读取玩家存档），每帧强制 `GameSave.dontSaveToLastExit = true`；跑完后脚本只关闭自己启动的窗口、删除标记，并比较常用存档清单。默认不写具名存档；显式 `--fixture-save` 会测具名存档保存与重载，自测把 `sorter-reverser-<请求号>.dsv/.moddsv` 建在真实存档目录，断言后删除，运行器再兜底删除 DSP Mod Save 迟到的边车并复核清单。

自测插件在 `TEST` 内常驻，但没有 `RUN_TESTS` 标记时会自我空闲，不会自动跑测试。隔离副本与受限令牌入口保留给需要额外写保护的场景。

## TEST 部署和真机自测

[部署脚本](<../tools/deploy-test.ps1>)只替换玩家 TEST 档的主插件，不启动游戏或写入自测标记。默认用 `-VerifiedRequest <通过的隔离请求号>`：脚本等待游戏退出，并校验运行结果、独立自测和主插件哈希、实际货流断言，以及具名测试存档的重载结果与 SHA-256；准备记录、证据缺项或重建后哈希变化都不会替换插件。旧原型的独立自测插件若是已识别的构建，会备份并停用；遇到其他版本或现有触发标记时停止。

没有隔离真机回执、但经用户明确要求交付候选时，可显式传 `-AcceptUnverifiedBuild -AcceptUnverifiedSha256 <构建哈希>`。此时脚本仍等待游戏退出、备份旧件并校验安装哈希，但输出 `DEPLOYMENT UNVERIFIED`，不会产生或伪造通过回执。该模式仅用于让玩家在专用测试档试用，必须在试用后补齐真机回归才能称为验收通过。

**不得用普通游戏工作目录做自动启动验证。** [首次启动记录](<test-deployment-2026-12-02.md>)已证明指定 TEST 的 Doorstop 不会隔离存档。需要隔离写保护时使用[隔离入口](<../tools/run-isolated-test.py>)；常规游戏内自测按上一节使用 `run-test-profile.py`。Steam 可以保持在线。

1. 运行 `python -B SorterReverser/tools/run-isolated-test.py preflight`。核对实装版本、真实档不可写门禁和受限进程探针；此步骤不启动游戏。
2. 运行 `python -B SorterReverser/tools/run-isolated-test.py prepare`。预期 `PREPARED`、`spawned=false`，并打印新的请求号。此步骤只做物理复制和写入预检；不复用旧请求、不创建游戏触发标记。重建导致 DLL 哈希更新时重新准备。
3. 可先用 `diagnose-gui --request <请求号>` 单独验证受限进程能创建并销毁隐藏窗口。它不启动游戏，不消耗请求，也不写自测标记。图形预检成功且获准后，用 `launch --request <本次请求号> --confirm-single-launch` 启动一次；启动器会在消耗请求前重新跑图形预检。用于玩家 TEST 交付的这一轮必须额外传 `--fixture-save`，以覆盖具名隔离存档重载。运行时隔离路径、主插件、自测、原版程序集哈希、进程及模块均须核对一致；不得用启动窗口、旧日志或单个 `FAIL=0` 代替本轮通过。
4. 收集 `status.json`、本轮自测报告及 Unity/BepInEx 日志。启动器同时在隔离证据目录保存常用存档的前后清单：比较路径、大小、修改时间和文件标识，根目录自动档还比较 SHA-256。访问预检会检查存档子目录和各级父目录的写入与删除权限，不修改其内容或 ACL。发现变化即停止，不自动覆盖恢复。使用 `verify-player-build --request <本次请求号>` 只读核实清单、回归报告和具名测试存档的哈希。通过后再运行部署脚本。不把独立自测插件加入分发包，不启动常用游戏。对备份的只读回退指引见[先前的部署记录](<test-deployment-2026-12-02.md#已部署>)。

若启动失败或出现原生崩溃，先归档本轮命令、PID 与日志，停止测试。[首次隔离启动](<logs/2026-12-03-isolated-startup.log>)未能完成 Windows 初始化；文本探针通过不能替代图形预检。当前[受限图形诊断](<logs/2026-12-03-restricted-gui-diagnosis.log>)仍未通过，不以普通令牌、本体启动或放宽常用存档写保护作回退。再次启动须另行确认。不自动重启、不改用无图形模式。普通断言失败时，只有报告证明隔离路径、请求、进程与程序集归属一致，而且未见原生崩溃，才会向本轮原版窗口发一次正常关闭；即使正常退出，结果仍为失败，不能部署。涉及本机先前的启动问题时，参见[本机启动事故记录](<../../../9.准则与参考/DSP沙盒启动-NahimicOSD读内存错误.md>)。

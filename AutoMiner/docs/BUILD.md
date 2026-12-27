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

## Nebula 联机检查

只运行联机相关的离线检查时，使用上面的游戏与 BepInEx 路径。检查无需安装 Nebula，也不启动游戏。

```powershell
dotnet run --project .\AutoMiner\tests\AutoMiner.Checks.csproj -c Release "-p:DspManaged=$managed" "-p:BepInExCore=$core" -- --nebula
```

实际联机另用隔离的 Nebula 服务器和客户端副本，客户端只装一份 AutoMiner。分别检查单簇小矿机、大矿机和整星大矿机批量补铺。核对两端成品、已供料预建、矿点绑定和本人库存差额。确认每个 `Request item=` 都有匹配的 `Confirmed item=` 后才提交下一簇。等待时停止批量，确认没有新增请求。待机甲数据同步后重新连接，再核对现场和库存。

## 校验器初始化检查

.NET 8 的离线检查使用 Cecil 读取真实游戏程序集。TEST 随附的旧 MonoMod 不能在 .NET 8 上复制该方法，不能据此判断游戏运行时。用 [MonoSmoke](../tools/MonoSmoke/run.py) 在独立 Python 进程中加载游戏自带 Mono，生成原版校验器，并执行空预览检查。此检查不启动游戏、不加载 Unity 场景；未绑定 Unity 原生调用的提示属于离线宿主限制，不代表完成了游戏内的碰撞或铺设验证。需要与游戏同为 64 位的 Python。

```powershell
$game = Split-Path (Split-Path $managed -Parent) -Parent
dotnet build .\AutoMiner\tools\MonoSmoke\AutoMiner.MonoSmoke.csproj -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
python .\AutoMiner\tools\MonoSmoke\run.py $game $core .\AutoMiner\bin\Release\netstandard2.1\AutoMiner.dll .\AutoMiner\tools\MonoSmoke\bin\Release\netstandard2.1\AutoMiner.MonoSmoke.dll
```

## 部署测试档

先用 [package.py](../tools/package.py) 打包完整 ZIP，默认用 [Install-Test-R2.py](../tools/Install-Test-R2.py) 直写 TEST，不启动 r2modman。须已有与项目清单版本一致且启用的 `TTenYX-AutoMiner` 受管条目；脚本只刷新同版本完整包，不改 `mods.yml`。默认只预检，游戏和 R2 都退出后使用 `--apply`，再用 `--verify-only` 或 [只读 R2 核验](<../../../9.准则与参考/dsp-tools/README.md#L159-L193>) 回读。`--expected-sha256` 填 ZIP 的完整哈希，不是 DLL 哈希。

需要界面验收时再打开 R2，确认名称、版本、图标及停用／启用往返；未打开时标记待确认。游戏启动后另外核对日志的 `build=`，不要把磁盘核验当成加载证据。

本地包保留 [实机图](<../assets/autominer-ui.png>)。公开版的 [README](<../README.md#L3>) 使用固定 GitHub 提交的 HTTPS 图片直链；公开发布前按 [Thunderstore 的 Markdown 规则](https://wiki.thunderstore.io/mods/markdown-guide.md#images) 核验匿名访问和图片哈希。只把图放进 ZIP，公开 README 不会显示它。

如果把铺设键改回 `Q`，请避开 AutoPlaceMiner 的同键功能。不需要安装、移除或改动 UXAssist。下列设计文档针对单人存档，联机检查见上文。技术取舍与真机测试步骤见 [设计与验收](设计与验收.md)。

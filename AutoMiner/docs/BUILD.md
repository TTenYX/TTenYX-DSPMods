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

先用 [package.py](../tools/package.py) 打包完整 ZIP，再用 r2modman「从文件安装」或 [Install-Test-R2.py](../tools/Install-Test-R2.py) 更新 TEST。脚本适用于 TEST 已有启用的 `TTenYX-AutoMiner` 受管条目时：默认只预检，`--apply` 用于关闭游戏并完全退出管理器后写入 cache 和 profile，`--verify-only` 再比较两处完整内容。`--expected-sha256` 填 ZIP 的完整哈希，不是 DLL 哈希。原 DLL 安装脚本仅留作历史参考，不用于本轮测试部署。

写入后重新打开 r2modman，在 TEST 核对名称、版本和图标，并做一次停用、启用。检查停用后不再加载、启用后还原，同时核对启动日志中的 `build=`。未进行上述往返只能记为包结构核验，不能记为部署验收完成。

如果把铺设键改回 `Q`，请避开 AutoPlaceMiner 的同键功能。不需要安装、移除或改动 UXAssist。测试针对单人存档，未验证联机同步。技术取舍与真机测试步骤见 [设计与验收](设计与验收.md)。

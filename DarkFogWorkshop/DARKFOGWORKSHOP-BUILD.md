# DarkFogWorkshop 编译 / 部署记录

## ⭐ 发布版与回退点

**对外发布版本 = 1.0.0**（`csproj` / `DarkFogWorkshop.cs` / `manifest.json` 三处一致）。

### 发布包

`DarkFogWorkshop\DarkFogWorkshop.zip`

| 文件 | 字节 | SHA256 |
|---|---|---|
| `DarkFogWorkshop.dll` | 33,280 | `B18FE8C1D02DCE15C1695B399233602FBFB6CD03982B0DA4CCC4EC59AB3E1283` |
| `README.md` | 14,422 | `4CEE8B7CC71B90B11BAB76CE6E4BCAE62446391050D84316FB46C6D8BC3D97B7` |
| `CHANGELOG.md` | 3,070 | `E798AA02A13B8F8BE07AC8F9F54EF39197B8F131D6EB6F13025E625AA0D7BB66` |
| `manifest.json` | 281 | `B86B2F7D845E023FB0FE04E56F89219E7F6AFE7FC2D1E14DE1044B59783E9681` |
| `icon.png` | 123,024 | `59A6B6EA888F4D7C302585A55A8BA6EBA0E96CEDAC01F295938374E10D6472F0` |

> ⚠️ **zip 自身的 SHA256 每次打包都会变**（`Compress-Archive` 会写入文件时间戳），
> 所以不要拿 zip 的哈希做长期校验 —— **以包内各文件的哈希为准**（上表，全部稳定）。
> zip 内文件数固定为 5，总大小 148,202 字节。

打包统一用脚本，不要手工压：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File DarkFogWorkshop\tools\build-package.ps1
```

脚本会编译、组装、**把文本文件统一按 LF 写入**（避免 git 检出的 LF→CRLF 让包内文件哈希对不上）、
并自检 Thunderstore 要求的根目录必需文件（`manifest.json` / `icon.png` / `README.md`）。

### 发布到 Thunderstore

**方式一：脚本上传**（需要 team token）

```powershell
# 先只校验，不上传
powershell -NoProfile -ExecutionPolicy Bypass -File DarkFogWorkshop\tools\publish-thunderstore.ps1 -DryRun

# 提供 token（二选一，脚本不会回显）
#   $env:THUNDERSTORE_TOKEN = '<token>'
#   或写入 DarkFogWorkshop\.thunderstore-token（已在 .gitignore）

# 真正上传
powershell -NoProfile -ExecutionPolicy Bypass -File DarkFogWorkshop\tools\publish-thunderstore.ps1
```

token 获取位置：<https://thunderstore.io/> → 右上角 **Settings** → **Teams** →
选中/创建团队 → 左侧 **Service Accounts** → 新建。
**不是**账号密码，是团队的服务账号 token。

脚本底层用 `tcli`（`dotnet tool install -g tcli`），命令等价于：

```text
tcli publish --file DarkFogWorkshop.zip --token <token> \
             --package-namespace TTenYX --package-name DarkFogWorkshop --package-version 1.0.0
```

**方式二：网页上传**

<https://thunderstore.io/package/create/> → 拖入 zip → 选 Team → 选 Community
（Dyson Sphere Program）→ 选 Categories → Submit。

> **首次上传前必须先有团队**：Settings → Teams → Create Team。
> 团队名即包的 namespace（此处置为 `TTenYX`）。
>
> ⚠️ Thunderstore 的包**不可删除**，只能弃用（Deprecate）；
> 版本号一经发布即被占用，重复发布同一版本会被拒。所以先跑 `-DryRun`。

### ⚠️ 打包脚本必须带 UTF-8 BOM（踩过）

`tools\*.ps1` 里都有中文。**Windows PowerShell 5.1 读取无 BOM 的 UTF-8 脚本时会按 GBK 解码**，
中文字节的字节里若出现引号字节就会把字符串截断，脚本**直接解析失败**（报 `TerminatorExpectedAtEndOfString`）。
`deploy.ps1` / `export-offline-feed.ps1` 都曾因此不可用。

新增或修改 `.ps1` 后务必确认首 3 字节是 `EF BB BF`；`pwsh`（PowerShell 7）不受影响。


> `manifest.json` 由 290 字节变为 281：内容是同样的 JSON，只是行尾由 CRLF 规范为 LF
> （git 提交时自动规范化）。**发布包的文本文件统一取仓库中的 LF 版本**，保证打包内容与仓库字节一致。

### ✅ 构建可复现（DLL 哈希不再漂移）

`csproj` 已加开关：

```xml
<IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>
```

**原因**：.NET 默认会把 git 修订号编进 `AssemblyInformationalVersion`，
于是 `ProductVersion` 形如 `1.0.0+472fdc3...` —— **每次提交都会改变 DLL 的 SHA256**，
换个 git 仓库或换个目录构建也会得到不同哈希（曾实测同源三个路径产出三个哈希）。

而本项目一直用 SHA256 校验部署产物与发布包，校验值因此会无谓漂移。
关闭后**任意检出、任意路径、任意 git 状态都产出同一个 DLL**（实测两路径同哈希 `B18FE8C1`）。
版本溯源改用 git 标签，见下。

> 排查过程：曾误判为「源文件绝对路径被编入」，实测 `DeterministicSourcePaths` 单独无效；
> 真正变量只有 git 修订号。用 `IncludeSourceRevisionInInformationalVersion=false` 即可，
> 无需 `ContinuousIntegrationBuild`。

### 源码仓库

<https://github.com/TTenYX/TTenYX-DSPMods>（公开）

- 布局：`TTenYX-DSPMods/DarkFogWorkshop/`，全部历史路径已前移到该子目录
- 分支 `main`，标签 `release-1.0.0` / `stable` / `v1.9.2-stable` / `v2.0.0` / `v2.1.0` / `v2.2.0`
- 本地工作副本：`01.我的MOD`（就是仓库根，`DarkFogWorkshop/` 为 mod 子目录）
- **提交者邮箱用 GitHub noreply**（`114628280+TTenYX@users.noreply.github.com`），
  避免公开全局 git 邮箱里的手机号
- 同级目录下的其它 mod、第三方 mod 与开发日志通过 `.git/info/exclude` **仅在本机**排除，
  不提交、也不出现在公开仓库

### ⚠️ 行尾：本地仓库设了 `core.autocrlf false`

否则 git 检出时会把 LF 转成 CRLF，工作区字节与仓库存储不一致，
导致打包出来的 `README.md`/`manifest.json` 大小与校验值对不上（踩过）。
保持 `false`，工作区即仓库字节。


### ⚠️ 打包布局：DLL 放 zip **根目录**是正确的（已用真实包验证）

不要去改成 `BepInEx/plugins/...`。DSP 的 Thunderstore 包实测有**两种合法布局**，
r2modman 两种都能正确装到 `BepInEx/plugins/<作者>-<Mod名>/`：

```text
# 布局 A（本 MOD 采用）—— r2modman 缓存里的真实包
CheatEnabler-2.4.5.zip : CHANGELOG.md / CheatEnabler.dll / icon.png / manifest.json / README.md
UXAssist-1.6.0.zip     : CHANGELOG.md / icon.png / manifest.json / README.md / UXAssist.dll

# 布局 B
starfi5h-CameraTools.zip : starfi5h-CameraTools/{CameraTools.dll,icon.png,manifest.json,README.md}
```

对照方法（无需联网，直接看 r2modman 缓存）：

```powershell
Get-ChildItem "$env:APPDATA\r2modmanPlus-local\DysonSphereProgram\cache" -Recurse -Filter *.zip |
  ForEach-Object { $a=[IO.Compression.ZipFile]::OpenRead($_.FullName); $a.Entries.FullName; $a.Dispose() }
```

### 发布前必查项（都踩过）

| 检查 | 判据 | 踩过的坑 |
|---|---|---|
| 版本号三处一致 | `csproj` `<Version>` = `PLUGIN_VERSION` = `manifest.version_number` | 曾因 `git checkout` 发散 |
| `manifest.json` **无 BOM** | 头 3 字节不是 `EF BB BF` | 曾带 BOM，Thunderstore 会拒 |
| `README.md` **无 BOM** | 同上 | 曾带 BOM |
| `icon.png` = 256×256 | `System.Drawing.Image` 读宽高 | — |
| `description` ≤ 250 字 | 当前 84 字 | — |
| DLL 程序集版本 | `GenerateAssemblyInfo` 必须 **true** | 曾设为 `false`，首版 DLL 显示 `0.0.0.0` |

> **写文件务必指定编码**：`[IO.File]::ReadAllText($p)` 在本机默认按 GBK 解，
> 会把中文读坏再写回。统一用
> `$u8 = New-Object System.Text.UTF8Encoding $false`，
> 读 `[IO.File]::ReadAllText($p,$u8)`、写 `[IO.File]::WriteAllText($p,$t,$u8)`。

> **验证 DLL 里的中文文案要用 UTF-16 且试两种对齐**：方法名/类型名在 `#Strings` 堆（UTF-8），
> 而**字符串字面量在 `#US` 堆（UTF-16）**，且该堆在文件中的起始偏移可能是**奇数** ——
> 只按偶数偏移解码会漏掉一半，产生"文案缺失"的假阴性。
> 两种对齐都比一遍：`Unicode.GetString($b)` 与 `Unicode.GetString($b,1,$b.Length-1)`。

---

`CHANGELOG.md` 与 `README.md` 的更新日志**只保留 1.0.0 一条** ——
本文件下方的 1.0.1~2.2.0 属于**开发过程中的内部迭代记录，仅供回溯，不对应发布版本**。

git 标签（现在位于 GitHub 仓库 `TTenYX-DSPMods`，本地已迁到 `01.我的MOD` 根）：

```
git checkout v2.2.0          # 开发终态：单列两列 + 无改名
git checkout stable          # = v2.1.0 = v1.9.2 布局（仍带改名功能）
git checkout v2.0.0          # 四列七行实验版（已放弃）
```

| 标签 | 内容 |
|---|---|
| `v2.2.0` | **单列两列 + 自动改名已移除**（= 1.0.0 发布版的代码状态） |
| `stable` = `v2.1.0` = `v1.9.2-stable` | 单列两列，带改名功能 |
| `v2.0.0` / `v2.0.1` | 四列实验（已放弃） |

源码 + DLL 快照：`.work\snapshots\DarkFogWorkshop-v1.9.2-20261007-232542\`

回退后需重新编译并部署：`dotnet build DarkFogWorkshop\DarkFogWorkshop.csproj -c Release`
再跑 `DarkFogWorkshop\tools\deploy.ps1`（或手动复制 DLL 到 plugins 目录）。

## 🗑️ 自动改名功能已完整移除

**本 MOD 不读写任何塔名。** 全工程 `ExtraInfo` / `MarkerName` / `nameInput` 相关调用为 0。

删除内容（共 **870 行**）：

| 文件 | 删除 |
|---|---|
| `DarkFogWorkshopConfig.cs` | `AutoRenameStation` / `StationName` / `LogActivation` 三个配置项 |
| `DarkFogWorkshop.cs` | `DEFAULT_STATION_NAME`、`StationName` 属性 |
| `DarkFogWorkshopPatch.cs` | 12 个改名相关方法（含跨工厂实体反查、主线程投递队列、重试节流）+ `State` 的 8 个字段 + 2 处调用点 |
| `UIStationWindowPatch.cs` | 改名队列、窗口塔名刷新、`SyncWindowName` |

用户机器上的 cfg 也已清理（旧键不会再出现）。若日后需要回顾这套实现，
`git show stable:DarkFogWorkshopPatch.cs` 可取回完整代码。

## ⛔ 四列（>2 列）已放弃（2.1.0 结论）

- 四列**能渲染**（`科学矩阵 / 算力 / 黑雾材料 / 算力` 都出现），
- 但**第 2 组无法独立成列**：实测其名称被并在"第 1 组数值"的段落里；
- 受控实验（四列等宽 250px、面板 1060px）也**未得到等距分开的四列**，
  说明 **>2 列时 `tableColWidths` 的映射规律与"像素累加"的理解不一致**。

**已放弃该方向**（玩家决定）。2 列时该机制工作良好，所以**结论只针对 >2 列**。


本文件记录 `DarkFogWorkshop` 这个 MOD 的固定工作流程（与 `9.准则与参考\MOD-BUILD.md` 的 PlanetFinder 流程同源）。

## 路径

| 用途 | 路径 |
|---|---|
| 源码 | `X:\戴森球计划\【MOD】修改仓库\01.我的MOD\DarkFogWorkshop` |
| 编译产物 | `DarkFogWorkshop\bin\Release\netstandard2.1\DarkFogWorkshop.dll` |
| Thunderstore 包 | `DarkFogWorkshop\DarkFogWorkshop.zip` |
| 部署目标（profile `0.10.35 new`） | `C:\Users\Administrator\AppData\Roaming\r2modmanPlus-local\DysonSphereProgram\profiles\0.10.35 new\BepInEx\plugins\TTenYX-DarkFogWorkshop\` |
| 游戏内 config（首次进游戏后生成） | 同 profile 的 `BepInEx\config\TTenYX.DSP.DarkFogWorkshop.cfg` |
| BepInEx 日志 | 同 profile 的 `BepInEx\LogOutput.log` |

## 命令

```powershell
dotnet build 'DarkFogWorkshop\DarkFogWorkshop.csproj' -c Release
```

- 游戏运行中（进程 `DSPGAME`）无法覆盖 DLL：会报
  `The requested operation cannot be performed on a file with a user-mapped section open.`
  这时编译本身仍会成功，只是部署失败。**关掉游戏**后重新编译，或运行
  `powershell -NoProfile -ExecutionPolicy Bypass -File DarkFogWorkshop\tools\deploy.ps1`
  （它会等游戏退出再复制，并做 SHA256 校验）。
- `csproj` 里的 `DeployToProfile` 目标会在编译后自动把 DLL / manifest / README / icon 复制到上面的部署目录。
- 游戏运行中（进程 `DSPGAME`）复制会失败，只出警告不报错；关掉游戏重新编译即可。
- 目标框架 `netstandard2.1`，依赖 `DysonSphereProgram.GameLibs` **0.10.35.29642-r.0**。

## 已知坑

### 0-D. ⚠️ `StationStore.inc` 是「增产点数总量」，扣矩阵必须按引擎算法等比扣（踩过，销毁玩家增产点数）

**症状**：启用黑雾工坊后，塔里缓存的矩阵**掉增产点数**。用传送带输入 4 增产点数的矩阵后，
等级从 4 直接掉到 1，而且每帧继续掉。

**原因**：旧代码把 `inc` 当成"和 `count` 同量纲的东西"来钳制：

```csharp
matrixSlot.count -= consumed;
if (matrixSlot.inc > matrixSlot.count)
{
    matrixSlot.inc = matrixSlot.count;      // ❌ 当成了等级/个数
}
```

但 `StationStore.inc` 是**增产点数总量**，不是等级、也不是个数：

```text
100 个各带 4 点增产的矩阵  ⇒  count = 100，inc = 400
```

于是 `inc(400) > count(99)` **恒成立**，只要矩阵等级 ≥ 2 就必然触发：
`inc` 被砍成 99 ⇒ 等级 `inc/count` 从 **4 掉到 1**，
**一次消耗就销毁 3/4 的增产点数**，且每帧持续销毁。

**判定依据（来自反编译源码）** —— 引擎 `AssemblerComponent.split_inc_level`
（`LabComponent` / `FractionatorComponent` / `PowerGeneratorComponent` 同名方法一致）：

```csharp
private int split_inc_level(ref int n, ref int m, int p)   // n=count, m=inc, p=消耗个数
{
    int num = m / n;                    // 每个物品的点数 = inc ÷ count
    int num2 = m - num * n;             // 除不尽的余数
    n -= p;
    num2 -= n;
    m -= ((num2 > 0) ? (num * p + num2) : (num * p));   // 按「每物品点数 × 消耗数」等比扣
    return num;                         // 返回值就是等级
}
```

`inc` 是总量这一点，从 `num = m / n` 求"每物品点数"、以及引擎多处
`storage[i].inc += inc` 累加，可以确证。另注：`Cargo.inc` 才是**位掩码**
（`kIncLevel1/2/3 = 1/2/4`），两者不要混。

**修法**：新增 `ConsumeMatrixWithInc(ref StationStore, int)`，逐字复刻引擎算法
（含余数补偿），保证 `inc ÷ count`（即等级）在消耗前后不变。

**验证**：对 `count ∈ [1,200]`、`level ∈ [0,10]`、余数 `∈ {0,1,5,17}`、
`consume ∈ [1,count]` 的 **884,400 组合法入参**逐一比对，
与引擎 `split_inc_level` **零差异**。
（`consume > count` 的越界入参引擎会返回负数 `n=-1, m=-1`，属引擎自身不会调用的路径；
本实现对此做 `Max(0, …)` 钳制，更安全。而 `consumed = Math.Min(wholeSpend, available)`
已保证入参永不越界。）

**教训**：从游戏数据结构里读字段时，**先确认量纲再参与运算**。
`inc` 看着像"等级"，实际是"点数总量"；把它和 `count` 直接比较必然出事。
凡是引擎自己也有的同类运算，**优先逐字复刻引擎实现**，不要自己重写。

### 0-C. ⚠️ 产出不能用「共享池 ÷ 材料种数」封顶（踩过，换便宜矩阵后永久卡死）

**症状**：玩家把第 1 格矩阵从贵矩阵（如宇宙矩阵 3000）换成便宜矩阵（如电磁矩阵 50）后，
**黑雾材料彻底不再产出**，而且已经付出去的累积算力永远花不掉。

**原因**：旧代码每帧把矩阵点数算成一个共享池，再按"配额占比"分给各槽位，用 `byShare` 封顶：

```csharp
double poolBefore = consumed * matrixPoints;        // 每帧重算，不结转
double share = poolBefore * (creditPerMaterial / totalBudget);  // = poolBefore / 材料种数
double allowed = Math.Min(share, pool);
double byShare = Math.Floor(allowed / effectiveCost);
if (want > byShare) want = byShare;                 // ← 卡死在这里
```

因为 `creditPerMaterial` 对每槽相同，`totalBudget = 种数 × creditPerMaterial`，
所以 `share = poolBefore ÷ 材料种数`。于是产出隐含要求：

```text
矩阵算力 ÷ 材料种数 ≥ 材料单价
```

| 矩阵 | ÷3 种材料 | 最便宜材料(50) | 结果 |
|---|---|---|---|
| 宇宙矩阵 3000 | 1000 | ≥ 50 | ✅ 正常 |
| **电磁矩阵 50** | **16.7** | **< 50** | ❌ **`byShare = 0`，永久卡死** |

**修法**：产出**只按各槽位自己累积的 `materialPartial[idx]`** 结算，删掉共享池与 `byShare`。
理由：`materialPartial` 就是该槽位的预算（每帧 grant 累积而来），
而矩阵侧消耗已由 `requiredPoints = 材料种数 × 每帧算力` 驱动，两边天然平衡，
不需要再多一个"池子"——两个账本反而制造了这个卡死。

**教训**：一个数值有两套账本（池子 / 累积额度）时，**两套账本的"是否结转"必须一致**。
旧代码池子每帧清零、累积额度却结转，二者必然错位。

### 0-A. ⚠️ 「每帧 × 60」是**每秒**，不是每分钟（踩过，少了 60 倍）

DSP 仿真 60 帧/秒，所以：

```text
每秒算力   = 每帧算力 × 60
每分钟算力 = 每帧算力 × 60 × 60 = 每帧算力 × 3600
```

**踩坑**：浮窗里写 `perMinute = perTick * 60.0` 并标注"分钟"，
实际显示的是**每秒**速率（玩家一眼就看出来了："你写的是每分钟，为什么看起来是每秒"）。

**约定**：代码里换算一律用常量 `TicksPerMinute = TicksPerSecond * 60 = 3600`，
不要手写 `* 60`。

**U 的口径现在是「每分钟」**（配置项 `MatrixPointPerMinute`，默认 7200），
因此 `CreditPerMinute() = U × Y × SpeedMultiplier` **不再乘任何帧率系数**；
内部逐帧结算用 `BudgetPerTick() = CreditPerMinute() / 3600`。

与更早的"每帧 U=2"等价：`2 × 15 × 3600 = 7200 × 15 = 108000 点/分钟`。

### 0-B. ⚠️ `GameMain.history.techSpeed` 是**倍率**，不是百分数（踩过，小了 100 倍）

```csharp
// GameHistoryData.cs
public int techSpeed;
// ModeConfig.cs —— 默认值
public int techSpeed = 1;          // 1 = 100%
// UITechTree.cs —— 面板显示
text = text + history.techSpeed.ToString("0%") + "\r\n";
```

`.NET` 的 `ToString("0%")` 会**把数值乘以 100 再加 `%`**，所以：

| `history.techSpeed` | 面板显示 |
|---|---|
| `1`（默认） | `100%` |
| `15`（研究速度 14 级） | `1500%` |

**结论：`techSpeed` 直接就是倍率，代码里必须 `return speed;`，
绝不能写 `speed / 100.0`** —— 写成 `/100` 会让研究速度的贡献小 100 倍。

**配套的口径约定**（改算力相关代码时务必遵守）：

- 内部倍率 `Y = history.techSpeed`（`15`）
- 显示用百分数 `Y% = Y × 100`（`1500%`）
- 面板文本写法：`每分钟算力 = U 7200 × Y 1500% = 108000`
  （读者把 `1500%` 当 `15` 算 ⇒ `7200 × 15 = 108000`，算术自洽）
- 配置项 `TechSpeedPercent` 的口径是**百分数**（`100` = 100%），
  所以只在"不用存档值"的回退分支里做 `/100`

### 1. 无外网时 NuGet 还原失败（NU1301）

本机当前访问不了 `nuget.org` 与 `nuget.bepinex.dev`。工程目录里的 `NuGet.config` 把包源指向本仓库的
`.work\offline-feed`（从本机 NuGet 缓存导出的 52 个 `.nupkg`），所以在离线环境也能还原。

包源里没有 `BepInEx.Core 5.4.17` / `BepInEx.PluginInfoProps 1.0.0`，会退到缓存里的
`5.4.21` / `1.1.0`（NU1603 警告，无影响）。**有外网的环境删掉这个 `NuGet.config`** 即可恢复上游源。

### 2. 会话沙箱默认写不了 profile 目录

`workspace-write` 模式下，profile 目录（在工作区之外）连新建子目录都会"访问被拒绝"，
**和该目录自身的权限无关**（`icacls` 显示 Administrator 在那里是继承的完全控制）。
部署那一步需要用一次「完全权限」(full access) 提权执行，之后：

```powershell
# 部署后校验：源与目标 SHA256 必须一致
Get-FileHash 'DarkFogWorkshop\bin\Release\netstandard2.1\DarkFogWorkshop.dll' -Algorithm SHA256
Get-FileHash "$env:APPDATA\r2modmanPlus-local\DysonSphereProgram\profiles\0.10.35 new\BepInEx\plugins\TTenYX-DarkFogWorkshop\DarkFogWorkshop.dll" -Algorithm SHA256
```

或者直接解压 `DarkFogWorkshop.zip` 到部署目录（手动部署通道）。

## 已部署版本

| 时间 | 版本 | SHA256 |
|---|---|---|
| 2026-10-08 | **1.0.0** | `228D1EFB40EA7D73404347CDB1E183E00F52222FA48526231345828B69D78642` ★ **首个发布版（对外唯一版本号）** |

> ⚠️ **版本号约定**：对外只发布 **1.0.0**（`csproj` / `DarkFogWorkshop.cs` / `manifest.json` 三处一致），
> `CHANGELOG.md` 与 `README.md` 的更新日志也只保留 1.0.0 一条。
> 下表的 1.1.0~2.2.0 是**开发过程中的内部迭代记录**，仅用于回溯，不对应发布版本。
> 代码注释里出现的旧版本号同样属于内部历史说明。

### 内部迭代记录（不对外发布）

| 日期 | 内部版本 | SHA256 / 说明 |
| 2026-10-07 | 2.1.0 | `3E3FBEA356C3E99E20E6194E0B764BF28EEAD62C2DF6D11FA30E1660DD0D301D` ★ 放弃四列，单列两列 |
| 2026-10-07 | 2.0.1 | `ED82A7428327902FA3665D320E1BBCDDB67A7FBB7F9CC342568AB37678CAF8BB`（四列宽度映射受控实验） |
| 2026-10-07 | 2.0.0 | `49D5122EBF18E4D2807B0F0F8C6429E765286E75CEC11AB18821C5B5B8150726`（四列七行，第2组未独立成列） |
| 2026-10-07 | **1.9.2** | `75861BF169912C769F1BBA2159A1B6A3301FE8D5E77156BFB0D452E34205E07E` ★ **稳定版（单列两列，显示完全正常）** |
| 2026-10-07 | 1.9.1 | `7116C7D773E0D5BA03CB74431F1889FF20E11F91F22F7ED4A41EA407CADD991B`（核心素未对齐） |
| 2026-10-07 | 1.9.0 | `B914CB44F16698BD0FFA4B605B5C7744DE978F422D9B6B78301BA7B7431D90AF` |
| 2026-10-07 | 1.8.1 | `30DD323611FDA4FB94C7CA891E1D1C4550021C804020D8EB55D9590D9B97066E`（仍靠空格凑宽度，未对齐） |
| 2026-10-07 | 1.8.0 | `3E4A47EA3BA61AAE5798883C42D805B13CD60C953267703FF762D446BEF4177F`（数值在左，非最终形态） |
| 2026-10-07 | 1.7.1 | `0E0BD0621D2974F1C3377ED1336D007A82EF8F59FEB0475826F2013292BE906D` |
| 2026-10-07 | 1.7.0 | `BB1ED79B31CC4716EEF45C50CBCCDA28709070039C3F4B04B70D0B53B4620EE2`（只改代码默认值，cfg 旧值未同步） |
| 2026-10-07 | 1.6.1 | `697507F2F454320A88995FE20CF4340CE1C5BBD7FF3FC4BAC2E5A44C09B913FD`（行距回归、列宽仍不生效） |
| 2026-10-07 | 1.6.0 | `9BD5745129F6BC7335C9FCFE95FC182D968A7C07CD11D634F3BAD115A5FEB914`（像素列宽过大，内容折行） |
| 2026-10-07 | 1.5.2 | `28C07A90831B204C6A1F8934E515F7ACCB415B01243987557477E39E6910C628`（四列仍不齐） |
| 2026-10-07 | 1.5.1 | `52CAA2CBE8FCC021FF95CA39470A9C255A63D571845CDFC2190A3D7F735687EE`（四列之和超出面板宽，更乱） |
| 2026-10-07 | 1.5.0 | `D64125A87C7EFB6B713B655966F6F24710918FCD4E5F7CED69C19DB6A55D9195` |
| 2026-10-07 | 1.4.6 | `ED382C2F4DC7859D308A03E37E7621E19370D72D244E7E102416844F33C8E7B7` |
| 2026-10-07 | 1.4.5 | `93E052B1291BB3377147464AED9A537C0B7A80F8AE6DACCACE92A29DFF76D37A` |
| 2026-10-07 | 1.4.4 | `45C22CABE6E5FF0F8E79FD66188C4C8398B74095243D5E5EC3E1CDE65896D659` |
| 2026-10-07 | 1.4.3 | `4719773D9D66A50834B369B0CB4B2D0331913CDF7AF108DEFAB85C38846EB5C3` |
| 2026-10-07 | 1.4.2 | `7DC95E372517410DFDF823AE17630B0DD0154B39F98B3C412C339BA85E2A03EB` |
| 2026-10-07 | 1.4.1 | `97C980928D7FF40A0DE996AACA8161DF0D1D422BC43DF056496B3EE11D5D0B64`（单位模型偏小，名称溢出） |
| 2026-10-07 | 1.4.0 | `0A674324BCAEA87421B8C493D2D5D0D83E1A343D813F592CE7FC7766440C3778`（列宽未计图标、改名无留痕） |
| 2026-10-07 | 1.3.9 | `ADFF862BE888EB89DA58CC7E950727477FB057BFA15D70A24E472D889C97B96F`（表格 API 仍未生效，原因见 1.4.0） |
| 2026-10-07 | 1.3.8 | `29FECC6F18EC2F52D18366EB71C440618BD3F39D4908169315D06EE4C9AEF603`（比例列宽太窄，长名称溢出） |
| 2026-10-07 | 1.3.7 | `243CD0FF261C2FD3493250C6B0AB68E2BCA4065BC6BDBA5B11A4CCDAA068260F`（`forceMonospace` 实测只对 ASCII 生效，未解决对齐） |
| 2026-10-07 | 1.3.6 | `4039B3200421716376451D65915CAA20CCFDD3F48AE30CF77864E70376AC29A5` |
| 2026-10-07 | 1.3.5 | `70FEFC593EFFCBFAFCD5F510E17C08D70AE51455A333EA91B26890025E966157` |
| 2026-10-07 | 1.3.4 | `24F778B959B455685EF13137E3F031EB86D731F22E05913811FB0782C21567FA` |
| 2026-10-07 | 1.3.3 | `DCBC3B3C130C103DA19E6F8F138DAA777A52C9D4F28CB2483EE036AEC0276C28` |
| 2026-10-07 | 1.3.2 | `953564DE25B0C9412204021AE5B234C870A33EFE2F2E7ACFFA1EE9A3DC2E56EC` |
| 2026-10-07 | 1.3.1 | `220B5091FEA126D83D6ABEE4EC75B6FCA0DED9EE5204CA504B85A354B4A12976` |
| 2026-10-07 | 1.3.0 | `878BF13F82844E30A49CD0CE43048C8DAD5B0A2F22AC9E6D354349CEE7D7CD4C` |
| 2026-10-07 | 1.2.9 | `7C8278956E85866B8C68FC2C69995FBF3FA61B00AE63DCA79254874683CB878D` |
| 2026-10-07 | 1.2.8 | `290F951D2EDB6728D33603D95BAA5B0B1B86341BC2AF7204071F0B4B4A3C2D14` |
| 2026-10-07 | 1.2.7 | `F6C308028664BB06971242B139F09384D3B7D2389C641A207E99F3B29D210EE2` |
| 2026-10-07 | 1.2.6 | `4FA249403CF2809F80C1202573F24600BDA9D98DA8558318D397A351022226E97` |
| 2026-10-07 | 1.2.5 | `3D9FE40932CA6A99E2DA39C703D4914F7E6A217533E8A6430A613D029D3C48EB`（会闪退，已由 1.2.6 取代） |
| 2026-10-07 | 1.2.4 | `EAA7819AD2A2FFC5F62D977AA34DC9B44A1C3E1E75AD9AA1318F63271DD4AC35`（严重回归：空塔被强制改名，已由 1.2.5 取代） |
| 2026-10-07 | 1.2.3 | `6F1D04574F54D5DBA3F95742C5CE0537F6C2AF8281DC682AFE1FF7F4B5EB5084` |
| 2026-10-07 | 1.2.2 | `A60C8BF06543FECE96B0A4CD2541BDA4211A88042E2AADA9D5FDD9907F85DEE9` |
| 2026-10-07 | 1.2.1 | `EF853B49E7A63D48F21F53268F0F9AEDD4082DC9604DBC42D4C27154809DE057` |
| 2026-10-07 | 1.2.0 | `B08BF6F0D22F3F7985CBF02B3C14E270C126A4A9A616BA23FF4E90C26890597D` |
| 2026-10-07 | 1.1.9 | `5CE5889AD78E5A215EB07189A2D3EB65AFCD576CA06D208978DBA99AB0E30918` |
| 2026-10-07 | 1.1.8 | `0E80F05685C0A301272553C937D20E9C6915EE2B96897FBAE7DF42719E67FC18` |
| 2026-10-07 | 1.1.7 | `514D38C36952ED6919B10F7D7202258EB5CAB06CF2B971F9152961ACBFDC7A82`（排版不合格，已由 1.1.8 取代） |
| 2026-10-07 | 1.1.6 | `1B124DFD9502361081559E4E7F821188C2A595CF1580C2355E7D74BFDE9D2A99` |
| 2026-10-07 | 1.1.4 | `5CE00410879143CE6B72059B7DE91DCD6A892B4044AAD94F94F403FB5726942D` |
| 2026-10-07 | 1.1.3 | `7550F8383BDD14BA9E41B3C520582D251CC897D670BA71462DE67CFAF15F4C1B` |
| 2026-10-07 | 1.1.2 | `498E997695CA11BACA81B40805CB1DB5EA98AF3C28F84E6857D232A69B148FF9` |
| 2026-10-07 | 1.1.1 | `50C8C5387649547B1FA03D9E3425EE1223901D67A8BB125517E2D5E4416ED603`（已被 1.1.2 取代，未实际使用） |
| 2026-10-07 | 1.1.0 | `B931557FEF8408EAAB543D88743DEDF3FC5F62E35B946F4EC335E63D0111132F` |
| 2026-10-07 | 1.0.4 | `A5488BC64177F28710A07F67F597EBEE25BF7EC453E39F91E17D762CCC732C9E` |
| 2026-10-07 | 1.0.3 | `4DFDC7148F8F3C705BF36D9D39DF565C41198DE97AFA990674E97D4783D57E18` |
| 2026-10-07 | 1.0.2 | `542CE3E1F774E10B61336F6A7BA53630B0E550E76364C24EEE62C060F523B8CB` |
| 2026-10-07 | 1.0.1 | `CB2A9CF8AA5E0EE0EB52A128815A91E4956375949B045DE243206F9227047F98` |
| 2026-10-07 | 1.0.0（内部） | `B73125D10EA65BDA2E435746BD3B002C383609728FF6044FEF441B368FF88B57`（开发起点，非发布版） |

## 算力结算规则（改这里之前务必先看）

**这是 1.0.2 兑换失效的根因，不要再改成"严格按本帧算力买不起就不兑换"。**

- 每帧算力 `credit = U × Y × SpeedMultiplier`。
- `credit >= 矩阵单价`：本帧能买几个买几个，**结余全部作废**（不结转）。
- `credit < 矩阵单价` 且 `AccumulatePartialPoints = true`（默认）：把 `credit` 累加进
  `State.partialPoints`，凑满 1 个矩阵就扣 1 个，**进度上限就是 1 个矩阵**，不囤积。
- 于是等效吞吐恒为 `U×Y` 点/帧，与 1.0.1 的实测吞吐一致。

为什么必须有那个零头累积：默认 `U=100`、`Y=94%`（该存档 `techSpeed=94`）时每帧只有 94 点，
而引力矩阵 1500 点、宇宙矩阵 3000 点。严格按本帧结算 ⇒ `consumed` 恒为 0 ⇒ 永远不兑换。
反过来若改成"买不起就直接送 1 个矩阵"，实测等效算力会从 94/帧暴涨到 1500/帧（16 倍白嫖），也不行。

数值验证（`U=100, Y=0.94, 引力矩阵 1500, 物质重组器 100`，模拟 1 分钟）：

| 模式 | 消耗引力矩阵 | 产出物质重组器 | 等效每帧算力 |
|---|---|---|---|
| 零头累积（1.0.3 默认） | 3.75/秒 | 56.25/秒 | 93.75 ✓ |
| 严格本帧结算 | 0/秒 | 0/秒 | 0 ✗ |
| 买不起就送 1 个 | 60/秒 | 900/秒 | 1500 ✗（16 倍） |

## 界面控件与塔名（改这里之前先看）

窗口里只有一个控件，挂在 `UIStationWindow.windowTrans` 上，锚点为右上角、轴心为左上：

| 控件 | 位置（见 `UIStationWindowPatch`） |
|---|---|
| `?` 提示控件 `dark-fog-workshop-help` | 右上角左移 `HelpRight = 48`，下移 `HelpTop = 49`（关闭按钮下方） |

- 提示控件克隆自 `UIRoot.instance.galaxySelect.sandboxToggle.transform.parent` 下的 `tip-button`
  （与 UXAssist 的 `AddTipsButton` 同一来源）；失败时退回 `galaxySelect.darkFogDetailBtn`，再失败才自绘。
  克隆后会清掉子物体上的 `Localizer` 键（否则它会把文字改回去），文字固定为 `?`；尺寸对齐 UXAssist 用 24×24。
- 它**只做提示**：`ResetButton` 里会 `onClick.RemoveAllListeners()` 并把 `button.interactable = false`，
  点击不弹任何东西；悬停走 `UIButton.tips`。
- **提示标题 = `DarkFogWorkshop.HELP_TITLE` = 「黑雾工坊DarkFogWorkshop」**（`const`，会被内联，
  所以反编译时看不到字段引用，这是正常的，不要以为没生效）。
- **提示正文 = `DarkFogWorkshopPatch.DescribeDetail(station)`**，排版为：
  「第 X 格：」单独一行 → 物品名 + 单位算力一行 → 消耗/生成速度一行；
  然后空行 → 科学矩阵算力表 → 空行 → 黑雾材料算力表。
  正文按 30 帧间隔刷新（`TipRefreshTicks`），避免每帧重建字符串。

  **对齐规则（改排版前必看）**：DSP 用等宽字体，**1 个汉字 ≈ 2 个半角字符宽**
  （实测 14pt 下汉字约 6px、ASCII 约 7px，实际约 1.17:1；按 2:1 补空格偏保守但不挤坏）。
  补齐**必须用 ASCII 空格**——全角空格宽度是 2，拿它补位会把列挤歪（1.1.7 就是这么坏掉的）。
  `TableRow()` 用 `DisplayWidth()`（`c > 0x2000 ? 2 : 1`）算宽度：名称补到 12 半角、数值右对齐 5 半角，
  实测每行恰好 19 半角宽，六行数值完全对齐。

  **提示框文字区很窄**：1.1.7 实测约 17 个半角宽就开始折行（这是"信息被拆成两行"的原因），
  所以列不能拉宽；1.1.8 把 `tips.width` 设为 `TipWidth = 330` 放宽，
  同时每行控制在 ≲ 50 半角（当前最长 32 半角）。

  数值口径：`perTick = U × Y × SpeedMultiplier`：
  - 第 1 格消耗速度 = `perTick × 60 / 矩阵单价`（每分钟，每种材料），再乘材料种数得合计。
  - 各材料生成速度 = `perTick × 60 / 材料单价`（每分钟）。
- 自动改名走 `PlanetFactory.ReadMarkerName / WriteMarkerName(entityId, name)`（与 `OnNameInputSubmit` 同一套存储）。
  原名记在 `State.savedName` 里，条件不再满足时还原。配置项 `AutoRenameStation` 可关闭，默认开。

## 排查"不兑换"的方法

配置项 `DiagnosticLog`（默认开）会让每座塔每 2 秒往 BepInEx 日志打一条 `[诊断]`，
里面写明**卡在哪一步**（未勾本地需求／第 1 格不是矩阵／第 2-4 格没材料／本帧算力为 0／已结算）
以及槽内存量、矩阵单价、本帧算力、消耗与产出。排查完把它改成 `false` 即可。

## 槽位满 / 配额公平（1.1.9 修复）

两个都是实测日志暴露出来的，改动前务必先读：

1. **材料槽位全满时不能扣矩阵。** 实测日志：
   `本帧消耗矩阵=1 产出=0`，三个槽位全是 `数量=10000/10000`（上限）。
   产出无处可放，但矩阵已经被扣掉 —— 纯浪费。
   现在只要 `roomyCount == 0`（所有活跃材料槽位 `max - count <= 0`）就**整帧跳过消耗**，
   连 `state.partialPoints` 都不推进。

2. **矩阵点数池必须按槽位等分，不能共享先到先得。**
   原先 `double pool = consumed * matrixPoints;` 是一个全局池，循环按 `s = 1..lastOutput` 顺序取用，
   于是第 2 格把池子吃光，第 3/4 格长期拿不到点数 —— 表现为"总是优先兑换第一个物品"。
   现在先算 `totalBudget = 活跃槽数 × creditPerMaterial`，每个槽位的份额
   `share = poolBefore * (creditPerMaterial / totalBudget)`，再 `allowed = min(share, pool)`。
   `consumed == 1` 时等价于每个槽位恰好拿到 `matrixPoints / 活跃槽数`，绝对公平。

   验证（`perTick=97`、宇宙矩阵 3000、3 种材料、模拟 1 分钟）：
   负熵奇点 58.17/秒、能量碎片 116.33/秒、物质重组器 58.17/秒，与各自理论值一致。

3. **进度上限**：`PartialCapUnits = 64`（槽位空着时最多攒 64 个材料的点数；满槽时只留 1 个）。
   实测出现过累积点数 340 万，就是长期堵塞且无上限导致的。

## 兑换结算（1.1.0：每种材料独立算力）

- 第 2/3/4 格**各拿一份** `perTick = U × Y × SpeedMultiplier`，`requiredPoints = perTick × 材料种数`。
- 矩阵不够时按 `available × matrixPoints / requiredPoints` 等比削减各槽位配额（不会前面的材料吃光配额）。
- 扣矩阵与花点数的**顺序不能反**：必须先 `storage[MatrixSlot].count -= consumed` 再花点数，
  否则本帧花的是上一帧的剩余点数池，产出会被算少（1.1.0 修掉了这个错，实测吞吐差 30 倍）。
- 零头累积（`AccumulatePartialPoints`）的等价吞吐 = 材料种数 × `U×Y` 点/帧。

验证过的手算结果（`U=100, Y=0.96`，引力矩阵 1500）：

| 材料种数 | 能量碎片 | 物质重组器 | 核心素 | 引力矩阵消耗 |
|---|---|---|---|---|
| 1 种 | 3.83/秒 | — | — | 3.83/秒 |
| 2 种 | 7.67/秒 | 0 | — | 7.67/秒 |
| 3 种 | 11.52/秒 | 0 | 0 | 11.52/秒 |

比例关系正确（2 种 = 2 倍、3 种 = 3 倍）；绝对数值偏小是因为探针里"矩阵点数池"的简化，
真正的吞吐由 `perTick × 种数 / 矩阵单价` 决定。

## 耗电（1.1.3 已完全移除，勿再实现）

**本 MOD 不再改动任何功率字段。** 1.1.0 实现过一版、1.1.3 全部删除（用户要求）。

留档备查（若以后真要重做）：真正被电力系统读的字段是 `PowerConsumerComponent.requiredEnergy`
（由 `StationComponent.SetPCState` 按充能比例算好），`station.energyPerTick` 只是显示值。
但**单位换算无法从程序集推出**（方法体被剥离），实测 3 种材料显示 180MW 与换算预期差 31 倍，
所以这条路的数值不可控——这是当初放弃的原因，不是代码写错。
已删除的配置项：`ExtraPowerPerMaterial`、`AbsoluteMaterialPower`、`PowerMultiplierPerMaterial`、`MaterialPowerWatts`。

## ⚠️ 线程安全（1.2.6 紧急修复闪退，最重要的一条）

**`PlanetTransport.GameTick` 在 DSP 里是多线程的。从它的 Postfix 里碰 Unity 对象会直接崩溃。**

实测崩溃现场（玩家报告"配置完物流塔一瞬间直接闪退"）：

```
Windows 应用事件日志：
  错误应用程序名称: DSPGAME.exe
  错误模块名称: UnityPlayer.dll
  异常代码: 0x80000003          ← breakpoint / Unity 内部断言
BepInEx 日志：
  [DarkFogWorkshop] [改名] 塔1 第 1 次：… 回读=[黑雾工坊] 成功
  ←—— 直接截断，没有任何异常栈：原生崩溃，不是可捕获的 .NET 异常
```

根因：改名成功后我在**工作线程**上反射调用了 `UIStationWindow.OnStationIdChange`
（它会操作窗口、InputField 等 Unity 对象）。

**必须遵守的两条规则**：

1. **线程闸门**：`Awake()` 必定在主线程，用它记录主线程 id
   （`UIStationWindowPatch.CaptureMainThread()` / `IsMainThread()`）。
   `SyncStationName()` 开头判断 `IsMainThread()`，不在主线程就**整段跳过**，
   只置 `state.renameSkippedOffThread`，下一帧主线程那次 tick 会补上。
   涉及 `GameMain.data.factories` / `entityPool` / `DigitalSystem` 的操作一律受此门保护。
2. **UI 操作必须延后到主线程**：工作线程只往队列里放一个 `stationId`
   （`RequestWindowNameRefresh`），真正的 `OnStationIdChange` 由
   `UIStationWindowPatch._OnUpdate`（主线程）里的 `FlushNameRefresh()` 执行。
   若当时窗口未打开或开着别的塔，**请求要保留**（不要丢弃），等用户打开该塔时再刷。

**判断依据**：日志被"干净截断"而没有异常栈 ⇒ 一定是原生崩溃，优先怀疑
"工作线程碰 Unity 对象"。可捕获的托管异常会带完整 `Exception` 栈。

## 问号提示的内嵌物品图标与配色（1.3.2 起）

### 📏 单位宽度实测表（1.4.2 标定，做列对齐时直接用这组数）

从游戏截图里逐段扫描亮像素量得（单位：**游戏内像素**）：

| 元素 | 实测宽度 | 折算（1 单位 = 1 半角 ≈ 7px） |
|---|---|---|
| 物品图标 | **≈ 28px** | ≈ 4 单位 |
| 汉字 | **≈ 13px** | ≈ 1.9 单位（不是 2） |
| 空格 | **≈ 7px** | 1 单位 |

**这几个数字是把列对齐的关键。** 之前几轮的失败都源于估错它们：

- 1.3.4 估成图标 22px / 汉字 14px / 空格 7px（字号整体估大）
- 1.4.0 忘了把图标宽度算进列宽
- 1.4.1 图标按 2 单位算（实际 4 单位）⇒ 名称溢出、数值列起点漂移

当前常量：`ColNameUnits = 15`、`ColValueUnits = 4`、`IconUnits = 4`、`ColGapSpaces = 2`。

**提示框尺寸**：四列表格总宽约 **780px**，所以 `TipWidth = 850`
（700 时面板装不下，第 6、7 行被切掉）。



图标约 22px ≈ **2 显示单位**，而不用图标时只需按汉字算。1.4.0 的 `ColNameUnits = 7`
只按名称文字算，于是「图标 + 5 个汉字」= 12 单位 > 7，**顶满列宽**，
数值被挤到紧贴名称（实测该行间隔剩约 6px，其它行约 27px）
—— 玩家反馈的"黑雾材料名称前面的空白太小"。

修法：`ColNameUnits = 12`，并在 `CellText` 里把 `IconUnits = 2` 计入宽度。

**教训：往单元格里插图标后，所有基于"字符宽度"的计算都要同步加上图标宽度。**
（这是第二次栽在同一件事上：1.3.3 是 `DisplayWidth` 忘了剔除图标转义，这次是忘了加图标宽度。）



### 文本系统只支持两种标签（重要限制）

`UIButton.tips` 的类型是 `TipSettings`，`UIItemTip` 用的是 **Unity 旧版 `Text`**
（不是 TextMeshPro）。IL 全量搜索后确认：**只有 `<color>` 与 `<size>`**，
没有 `<line-height>`、没有 `<sprite>`、没有 `<material>`。

**所以行距只能靠 `<size>` 撑行框**：每行前面放一个
`<size=(14×1.5)>\u2009</size>`（放大字号的 thin space，几乎不可见但能撑开行高）。

### 配色取色（IL 实证）

| 用途 | 取色 | 出处 |
|---|---|---|
| 生成（增产） | `#61D8FF` | `UIItemTip.SetTip` `"<color=#61D8FFc0>+"`、`UIReferenceSpeedTipEntry.Refresh` |
| 消耗（加速） | `#ff965e` | `UIReferenceSpeedTipEntry.Refresh` `"</color> / <color=#ff965ec0>"`、`UIMechaWindow.EnergyChangeString` |

### ⚠️ 对齐的真 bug：测量宽度不能把图标转义算进去

`DisplayWidth()` 原先把 `ItemLabel()` 返回的 `\key-;` 转义也按字符计数，
于是每行"看起来的长度"不同、补齐量不同 ⇒ **列参差不齐**。
修复：测量前先 `StripIconTags()` 剔除 `\...;` 再算宽度。
**凡是往文本里插图标，就必须同步修正宽度测量。**

（1.3.4 进一步改成按像素排版，见下面的"比例字体"一节。）

### ✅ 最终做法：**组内统一空格数 + 字符串级右对齐**（1.3.6）

1.3.5 的像素常量已经实测标定正确，但**"每行独立按像素取整"这个做法本身就会漂移**：
`round(有待补px / 空格宽)` 的舍入误差让同组内相邻两类名称的右边缘差出**一个空格（≈4px）**
⇒ 表现为"矩阵表像左对齐、黑雾表像右对齐"这种组间不一致。

1.3.6 改为按**字符数**在**组内统一**：

1. 组内取最长名称字符数 `L`，名称列宽固定为 `L + 2`；
2. 每行把「图标 + 名称」补齐到这个字符数 ⇒ **组内空格数恒定**，空格宽的误差被抵消；
3. 数值 `PadLeft(组内最大数值位数)` ⇒ 字符串级**右对齐**，`50` 与 `3000` 右边缘严格对齐。

**校验点**：`[排版]` 日志里**同组内每行的 `值右列` 必须相同**。

### ✅✅✅ 最终解法：游戏自带的**表格排版**（1.3.8）

1.3.7 的 `forceMonospace` **实测无效**（只让 ASCII 等宽，CJK 仍是 ASCII 的约 2 倍宽：
截图量得汉字≈21px、数字≈11px），所以按字符补齐依然对不齐
（`黑雾矩阵` 4 字 vs `物质重组器` 5 字 → 数值差约 20px）。

**决定性线索：游戏自己的指引布局文件。** 路径：

```
D:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program\Wiki\Tutorial\tutorial-14-zh.txt
```

喷涂机和增产剂那一页的表格原文（第 9–14 行）：

```text
{$Text|fontsize=14;linespacing=1.1;textalignment=0,1;color=#FFFFFF52;material=...;
       tablecolwidths=0.2,0.2,0.2,0.2,0.2;tablerowheights=30,30,30,30,30,30;
       tablehorzalignments=0,0,0,0,0;tablevertalignments=1,1,1,1,1;tablelinecolor=#00000000}
增产剂类型	增产点数	加速生产	额外产出	额外耗电
Mk.I	1	25.00%	12.50%	30%
Mk.II	2	50.00%	20.00%	70%
─	3	75.00%	22.50%	110%
Mk.III	4	100.00%	25.00%	150%
```

**规则：单元格用制表符 `\t` 分隔，列宽/对齐由 `tableColWidths` / `tableColAlignments` /
`tableRowHeights` / `tableLineColor` 属性交给引擎逐列排版。**
因为每列独立定位，**与"汉字宽度是 ASCII 两倍"完全无关**，才能真正对齐。

1.3.8 实现：算力表每行 `名称 \t 数值`；`UIButtonTip.SetTip` 之后设置

```csharp
text.tableColWidths    = new[]{ 0.62f, 0.38f };
text.tableColAlignments = new[]{ Text.HorzAlignment.Left, Text.HorzAlignment.Right };
text.tableLineColor    = new Color(0,0,0,0);   // 不画表格线（与游戏指引一致）
```

### ❌ 表格 API 在本提示框上**根本没生效**（1.4.0 查明并放弃）

1.3.8/1.3.9 设置的 `tableColWidths` / `tableColAlignments` 从未起作用。铁证：日志里
**从未出现**"已启用游戏自带表格排版"，也**没有任何异常** —— 即 `ApplyTipTable` 一次都没被调用。

原因是补丁挂错了地方。游戏的 `UIButton.SetTip` 有多条分支：

```csharp
if (tips.simpleGeneralTipPrefab != null && UIRoot.tipLevel >= tips.level && tips.corner != 0)
        → UISimpleGeneralTip.Create(...)      // ← 本提示框实际走这条
else if (!string.IsNullOrEmpty(tips.tipTitle) && ...)
        → UIButtonTip.Create(...)             // ← 我把补丁挂在 UIButtonTip.SetTip
else if (tips.itemId != 0 && ...)
        → UIItemTip.SetTip(...)
```

**`UIButtonTip` 不是被使用的那条路径**，所以补丁永不触发。
（教训：挂 Harmony 补丁前，先确认目标方法**真的会被调用** —— 可以像这次一样
用一条"进入即打日志"的语句验证，而不是假设。）

1.4.0 已删除该补丁，改为在文本层按显示宽度单位补齐。

### ✅✅✅✅ 真·最终解法：游戏表格模式（1.5.0）—— `tableRowHeights` 必须非空

**这是整件事的真正根因，前面 1.3.8~1.4.6 全部无效都是因为它。**

`UnityEngine.UI.Youthcat.TextGenerationSettings.get_useTable` 的 IL：

```text
useTable = (tableColWidths != null && tableColWidths.Length > 0)
        && (tableRowHeights != null && tableRowHeights.Length > 0)   ← 关键！
```

**两个数组都必须非空**，表格模式才启用。1.3.8/1.3.9 传的是

```csharp
text.tableRowHeights = new float[0];   // ← 空数组 ⇒ useTable 恒为 false
```

于是 `tableColWidths` / `tableColAlignments` 等**全部被忽略**，
表现就是"设了完全没效果"—— 而我当时以为是列宽数值不对，白白调了很多轮。

**1.5.0 的正确做法**（与游戏 `Wiki/Tutorial/tutorial-14-zh.txt` 完全一致）：

```csharp
text.tableColWidths    = new float[] { 150f, 60f, 150f, 60f };  // 四列
text.tableRowHeights   = new float[] { 24f,24f,24f,24f,24f,24f,24f }; // ← 必须非空！
text.tableColAlignments = new[]{ Left, Right, Left, Right };
text.tableLineColor    = new Color(0,0,0,0);
// 文本用制表符分列：名称 \t 算力 \t 名称 \t 算力
```

**教训（最重要的一条）**：`useTable` 这种"复合条件 gate"必须从 IL 里读全 ——
只看 `tableColWidths` 非空是不够的。任何"设了参数没反应"的情况，
**第一步就该去读那个参数被消费时的完整判断条件**。

### ⚠️⚠️ 改配置**默认值**不会影响已有 cfg（踩了两次）

**BepInEx 保留 cfg 里已有的键值**。只把代码里的 `config.Bind(..., false, ...)`
默认值改掉，**用户机器上的旧值依然是 `true`** —— 日志照旧输出。

**所以每次改任何配置项的默认值，都必须同时改用户机器上的 cfg**
（路径见本文开头的"配置文件"一节），否则用户看到的行为不会变。

1.7.0 就是只改了默认值 ⇒ 用户反馈"日志也还在"；1.7.1 直接改 cfg 才真正生效。

### 🎯 原版表格引擎的完整行为（1.9.0，IL 逐条读出，**最终依据**）

前面 1.3.8~1.8.1 共 11 个版本都在"用空格凑宽度"，方向就错了。
把原版链路读全后，事实是：

| 位置 | 行为 |
|---|---|
| `TextGenerationSettings.get_useTable` | `tableColWidths` **与** `tableRowHeights` 两者都非空才启用 |
| `TextGenerator.Populate` @IL_0ADD | `coords[0] = Round(bound.x)`；`coords[i+1] = coords[i] + tableColWidths[i]` —— **纯像素累加** |
| `TextGenerator.ChangeTableCell` | 用 `[coords[col], coords[col+1]]` 定位单元格；按 `h_alignment` 调整（右对齐 ⇒ 左边界左移 `(cellW−textW)/2`） |
| `TextGenerationSettings.GetColAlignment` | `col` 越界时**静默回退到 `textAnchor`**（数组长度必须 ≥ 列数） |
| `Populate` 宽度单位 | `> 1.001f` 像素绝对值；`≤ 1.001f` 比例 |

**关键结论：引擎本来就提供精确的按列定位**，列宽是纯像素、累加成列坐标。
**在文本里补空格等于重复实现引擎能力**，而且空格与数字宽度比不等于 2:1，
每多一位数字右移 ≈3px —— 这就是"怎么调都不齐"的根源。

**正确用法**（与原版指引文件一致）：

```csharp
text.tableColWidths     = new float[] { 140f, 80f };            // 像素绝对值
text.tableRowHeights    = new float[13];                        // 必须非空
text.tableColAlignments = new[]{ Left, Right };                 // 长度必须 = 列数
// 文本： "名称 + 4空格 \t 算力"   ← 制表符分列
```

**名称与数值之间的间隔**（1.9.1~1.9.2）：表格的左列是**左对齐、紧贴列左边界**，
所以间隔必须补在**名称与制表符之间**。

⚠️ **制表符是按位置对齐的，不是"永远跳到列边界"**（1.9.2 实测）：
名称内容不足时制表符会落在**列内较早的制表位**，后续数值就提前对齐。
实测数值左边缘：电磁矩阵 **314**、物质重组器 **313**、**核心素 236**（偏左 77px）——
`核心素` 是 3 字名（其它 4–5 字），就是这个问题。

**修法：所有行（含表头）的名称都补齐到同一个固定宽度** `NameFieldUnits = 24` 单位，
使每行制表位完全相同：

| 行 | 名称宽度 | 补空格 | 制表位 |
|---|---|---|---|
| 电磁矩阵 | 12u | 12 | 24u |
| 硅基神经元 | 14u | 10 | 24u |
| 核心素 | 10u | 14 | 24u |
| 表头 科学矩阵 | 8u | 16 | 24u |

**表格内空行**：要空一行必须插**只有制表符的合法表格行**（`TableBlankRow`），
不能插普通空文本行 —— 那会破坏表格的列结构。行数变化时 `TipTableRowHeights` 长度要同步。



把数值放在右列并**右对齐**时，填充宽度不能固定，必须满足：

```text
补空格数 + 数值位数 = 常数
```

实测对照（数值列固定 8 半单位 + 2 间隔）：

| 数值位数 | 补空格数 | 合计 |
|---|---|---|
| 2 位（`50`） | 8 | **10** |
| 3 位（`100`） | 7 | **10** |
| 4 位（`3000`） | 6 | **10** |

**之前几版都是"固定补齐空格"**（如补到固定单位宽），于是位数越多、右边缘越往右跑
（实测 `50`→364、`100`→367、`1500`→373、`3000`→376，每多一位 ≈3px）。
这就是"怎么调都不齐"的真正原因 —— **不是常量没调对，是公式形状错了**。

实现上把数值列宽定义成"半单位"（1 位数字 = 1 半单位 = 0.5 个中文字符宽），
用 `ValueColHalfUnits = 8` 固定列宽、数值左补空格，右边缘即恒定。



实测数据（从截图逐行量出数值的 x 范围，游戏像素）：

| 数值 | 右边缘 x | 位数 |
|---|---|---|
| `50` | 364 | 2 |
| `100` | 367 | 3 |
| `250` / `750` | 370 | 3 |
| `1500` | 373 | 4 |
| `3000` | 376 | 4 |

**每多一位数字，右边缘就右移约 3px** —— 说明"补进去的空格"与"数字"的宽度比
**不是**我假设的 1:2。因此：

- 想靠"CJK=2、ASCII=1 单位"补空格来把数值推到同一个右边界 ⇒ **永远差 3px/位**；
- 前几轮反复调 `ColValueUnits`（5→6→8→…）都是在错误前提下微调，不可能收敛。

**结论：改用"数值在左"的列顺序** —— 数字本身等宽，放左列后
**左边缘恒定**，与字体度量无关，结构性成立。

**教训**：当"调参"连续多轮都不收敛时，应当怀疑**前提本身**（这里是"空格与数字的宽度比"），
而不是继续调那个参数。



`Cell2` 里：
- 名称 → **右侧**补空格 ⇒ 左对齐；
- 数值 → **左侧**补空格 ⇒ 右对齐。

1.7.0 把数值也写成"右侧补空格"，得到的是**左对齐**（数字左边缘对齐、右边缘参差），
正是"看起来没对齐"的原因。**两个方向的差别只有一行，但结果完全不同。**



经过 1.3.8→1.6.1 共 8 个版本的反复验证，结论是：

- `useTable` 的启用条件是 `tableColWidths` 与 `tableRowHeights` **都非空**（IL 实证，确定无疑）；
- **但列宽设置不产生预期效果** —— 无论传**像素**（150/60/190/290）
  还是**比例**（0.62/0.2），表格都只按内容宽度排版；
- 且列宽之和偏大时会**折行**（实测「黑雾材料算力」被折成两行）。

因此 1.7.0 起**停用表格模式**，回到确定性做法：文本层按显示宽度单位补空格。
`tableRowHeights` 保持空数组，确保表格模式不被激活。

**教训**：一个 API 的参数"能设置成功"≠"产生预期效果"。
连续 8 个版本都没能让它按预期工作，就该**放弃该机制、改用可验证的方案**，
而不是继续微调参数。

### 🔬 行距只能用 `<size>` 标签（1.7.0 回归修复）

1.4.6 用 `<size=21>`（14 × 1.5）+ thin space 撑行高，**行距正常**；
后来改成 `Text.lineSpacing = 1.5f` 属性，**行距失效**。
1.7.0 已改回标签写法。**不要再改成 `lineSpacing` 属性。**



**教训**：用像素指定列宽时，必须知道"可用宽度"是多少 —— 而这个值我**始终无法确知**
（实测表格只占用面板 200px，但内容仍被折行，说明我算的可用宽度是错的）。
一旦像素之和超出真实可用宽度，引擎会压缩列并**折行**（「黑雾材料算力」被折成两行）。

**改用比例就没有这个问题**：`tableColWidths = {0.62f, 0.20f}` 表示
"名称列占可用宽度的 62%、算力列占 20%"，与面板多宽无关，天然不会溢出。

**通用做法：凡是"相对于容器尺寸"的排版参数，优先用比例（≤1）而不是绝对像素。**

### 🔬 如何验证表格模式真的生效：探针行

在提示文本里插入两行探针，一行**带制表符**、一行**不带**：

```text
[探针] 表格行[物品\t算力]
[探针] 普通行[物品 算力]
```

表格模式下前者按列排版、后者按自由流排版，**两者渲染宽度会不同**。
这比"看表格像不像"可靠得多 —— 之前几轮我都是靠肉眼判断，浪费了很多轮。



**四列并排在提示框里没有稳定解** —— 四列 + 图标 + 中文名称的宽度需求接近提示框上限，
一旦超出、引擎压缩列，右对齐的数值就各行漂移。1.4.0→1.5.2 共 6 个版本都在这个坑里。

1.6.0 改为**一张两列表（13 行）**，用同一套游戏表格机制：

| 项 | 值 |
|---|---|
| 列宽 | `{190, 70}`（合计 260px，面板宽 460） |
| 行高 | 13 × 24px |
| 行数 | 表头 1 + 矩阵 6 + 小标题 1 + 材料 6 = **13**（必须等于 `TipTableRowHeights.Length`） |

**经验**：表格列数越少，宽度预算越宽松、越容易对齐。
在空间受限的提示框里，**优先减少列数而不是压缩列宽**。

### ⚠️ 表格列宽之和不能超过面板可用宽度（1.5.2 教训）

1.5.1 把第 3 列加到 290（四列合计 560）后**比之前更乱**：引擎会压缩列，
右对齐的数值因此各行漂移。1.5.2 回到 `{190, 60, 190, 60}`（合计 500），
并把 `TipWidth` 提到 800 留足余量。

**调参顺序**：先保证"四列之和 ≤ 面板宽 − 余量"，再调单个列宽；
**一次只改一个变量**（1.5.1 同时改了列宽和行高，出问题时无法判断是谁造成的）。

### `tableColWidths` 的两种语义（IL 实证）



`UnityEngine.UI.Youthcat.TextGenerator.Populate`：

```text
if (tableColWidths[i] > 1.001f)  px = round(width);          // 绝对值（像素）
else                             px = round(剩余宽 × width);  // 比例（钳制 0..1）
```

**`> 1` 像素、`≤ 1` 比例。** 这条本身没错，只是所在的那条路径没被走到。



`UnityEngine.UI.Youthcat.TextGenerator.Populate` 的 IL：

```text
if (tableColWidths[i] > 1.001f)  px = round(width);          // 绝对值（像素）
else                             px = round(剩余宽 × width);  // 比例（钳制 0..1）
```

**即 `> 1` 视为像素、`≤ 1` 视为比例。** 1.3.8 误传比例 0.62/0.38，
名称列只有约 190px，装不下「图标 + 5 个汉字」⇒ 长名称溢出、把数值挤到右边
（玩家截图里 `硅基神经元`/`物质重组器` 的数值明显偏右）。
1.3.9 改为名称列 `210px` + 数值列 `100px`。

**排查技巧**：这类"比例/绝对值双语义"的参数，直接从 IL 里找门限常量最快
（这里是 `1.001f`）。

**注意**：`tableColWidths` 等属性在 IL 里是 `callvirt` 到属性 setter，
所以 DLL 里搜字符串找不到 `tableColWidths` —— 用 Cecil 看 MethodReference 才能确认。

### 找游戏排版能力该看哪里（重要）

- **游戏自带的布局/文本文件**：`<游戏根目录>\Wiki\Tutorial\*.txt`
  —— 这里有图鉴/指引每一页的原始布局，**是学习游戏 UI 做法的第一手资料**，
  比反编译更快（1.3.8 就是直接照抄这里的表格写法）。
- 反编译源码：`decompiled\Assembly-CSharp`（3157 个 .cs）
- 自定义 `Text` 类**不在** `Assembly-CSharp.dll`，而在 `UnityEngine.UI.dll`
  （用 Cecil 扫 dll 找带 `tableColWidths` 属性的类型即可定位）



前面所有尝试都在"比例字体里凑像素"，方向就错了。查游戏本体后发现：

**DSP 自定义了 `UnityEngine.UI.Text`**（在 `UnityEngine.UI.dll`，命名空间 `UnityEngine.UI`），
它远比 Unity 原版强，提供：

| 成员 | 用途 |
|---|---|
| **`forceMonospace`**（字段 `m_forceMonospace`） | **强制每个字符等宽** |
| `tableColWidths` / `tableColAlignments` / `tableRowHeights` / `tableRowAlignments` | 真正的表格 |
| `tableCellPadding` / `tableLineColor` / `tableLineTint` | 单元格内边距与表格线 |
| `lineSpacing` / `paraSpacing` / `wordSpacing` / `latinCharSpacing` | 行距与字距 |
| `wideCharStretch` / `latinCharStretch` | 字符拉伸 |
| `TextGenerationSettings.useTable` | 表格生成开关 |

游戏自己在 `TextParamParser` 里就是用这些属性（`SetTableColWidths` / `SetLineSpacing` …）
构建图鉴与指引手册里那些**对齐的表格**。

**所以正确做法是：给提示正文开 `forceMonospace`，然后按字符数补齐即可。**
字符等宽后，"按字符补齐" ≡ "按像素对齐"，一切像素估算都不需要了。

实现：`UIButtonTip.SetTip` 的 Postfix 里对本提示框的 `subTextComp` 设
`forceMonospace = true`，并把 `latinCharSpacing=0`、`latinCharStretch/wideCharStretch=1`、
`lineBreakSmartAdjust=false` 一起关掉（否则拉伸会破坏等宽）。
该 Text 属于提示框实例，**只影响本提示框**。

**⚠️ 但这两条路都走不通**：

1. `forceMonospace`（1.3.7 实测）只让 **ASCII 等宽**，CJK 仍是 ASCII 的约 2 倍宽
   （截图量得汉字≈21px、数字≈11px），按字符补齐依然对不齐。
2. `tableColWidths`（1.3.8/1.3.9 实测）**在提示框这条路径上根本没被应用** ——
   补丁挂在 `UIButtonTip.SetTip`，而实际走的是 `UISimpleGeneralTip`（见上一节）。

**最终采用**：文本层按**显示宽度单位**（CJK=2、ASCII=1，与实测 2:1 一致）补齐空格。

### 查这些能力用到的工具

- **游戏自带的布局文件：`<游戏根目录>\Wiki\Tutorial\*.txt`** ← 学习游戏 UI 做法的第一手资料
  （指引/图鉴每一页的原始布局都在这里）
- 反编译源码：`X:\戴森球计划\【MOD】修改仓库\decompiled\Assembly-CSharp`（3157 个 .cs）
- 自定义 Text 类**不在** `Assembly-CSharp.dll`，而在 `UnityEngine.UI.dll`
  （用 Cecil 扫 dll 找带 `tableColWidths` 属性的类型即可定位）
- **挂 Harmony 补丁前先确认目标方法真的会被调用**：加一条"进入即打日志"的语句验证，
  别假设（1.3.8→1.3.9 两轮就是栽在没验证这一点上）

### 实测几何（1.3.5 量得，供参考）

**教训：不要靠"推定字号"算像素，也不要逐行独立取整。**



| 量 | 实测 | 说明 |
|---|---|---|
| 物品图标宽 | ≈ 7px | 1.3.4 估成 22px，差 3 倍 |
| 汉字宽 | ≈ 9px | 4 汉字 ≈ 37px |
| 空格宽 | ≈ 4px | 10 个空格位移 ≈ 35px |
| 名称文字右边缘 | 各行**本来就齐** | 说明名称侧没问题 |
| **数值起点** | 原本漂移 **14px** | ← 参差不齐的真正来源 |

**结论**：问题不在"名称长短"，而在**补齐量算错**导致数值起点漂移。
修法是把「图标 + 名称」补齐到固定像素边界 `NameFieldRightPx`，再留固定间隔
`NameValueGapPx`，然后放数值。这样数值起点恒定，才是真正的两列。

度量脚本：`.work\measure.py`（裁剪提示框 → 逐行扫描亮像素 → 输出各段的 x 区间）。

### ⚠️ 对齐：这是**比例字体**，按字符数补空格永远对不齐（1.3.4 尝试，1.3.5 修正）

之前所有对齐尝试都建立在"等宽字体 + 1 汉字 = 2 半角"的假设上，**这个假设是错的**：

- 测量显示 **CJK ≈ 14px、ASCII ≈ 7px**（14pt），**比例是 2:1，但字体本身是比例字体**；
- 于是"把名称补到固定字符数"之后，**4 字名（结构矩阵）与 5 字名（电磁矩阵）
  的空隙宽窄不同**——肉眼看到的就是"参差不齐"（玩家两次反馈都指这个）。

1.3.4 改为**按像素排版**：

```
名称列左对齐（起点固定）
数值列右对齐到同一像素边界 ValueColumnRightPx
中间空格数 = (值列右边界 - 值宽 - 光标位置) / ASCII宽
```

并新增一次性 `[排版]` 日志，打印每行的
`名宽 / 有无图标 / 值宽 / 空格数 / 值右边缘px`，
**可直接核对所有行的"值右边缘"是否相等**，不用再靠肉眼看截图。

### 图标转义

**DSP 文本支持 `\图标键;` 转义来内嵌物品图标。** 证据是 locale 本身：

```
Locale/2052/prototype.txt:1302  指引条目18  使用“\\jzyjz1-;”制造\\lant-;
                                       ↑ 电磁矩阵        ↑ 传送带
```

`ItemProto.Preload` 的 IL 也印证了格式：

```
ldstr "#US" ...   →  iconTagString = "\\" + IconTag + ";"
```

**实现**：反射读 `ItemProto.iconTagString`（GameLibs 里该字段是空的，必须走真实 DLL；
反射失败时返回 null），带 `Dictionary<int,string>` 缓存（失败也缓存 null，避免每帧反射）。
**取不到图标就退回纯名字** —— 绝不因取图标失败而影响提示内容。

⚠️ 试过但**走不通**的路，不要重复尝试：

- 在 `Assembly-CSharp.dll` 里找图标键（`jzyjz1` / `lvt` / `zzt4` 等）→ **全部不存在**，
  这些键是运行时从资源加载的。
- 在 `resources.assets` 里纯字符串扫描 → 427MB 扫完只有噪音。
  **`IconTag` 是长度前缀的序列化二进制串，纯文本扫描取不到。**

## 自动改名（1.1.1 起改用 ExtraInfo；1.2.5 起门在调用方）

### 开关与可配置名（1.3.1）

- `AutoRenameStation`（默认 `true`）：**关闭后所有改名路径都必须停**。
  ⚠️ 光在"投递请求"处判断不够——1.3.1 之前主线程执行写入时**不检查开关**，
  已入队的请求仍会生效。现在 `SyncStationName`（投递前）与
  `ApplyStationRenameOnMainThread`（写入前）**两处都检查**。
- `StationName`（默认「黑雾工坊」）：改名写入的名字。因此
  `DarkFogWorkshop.STATION_NAME` 已由 `const` 改为读取 config 的属性 `StationName`。
- **本 mod 只对"名字为空"的塔改名**。已经被改过名的塔（无论谁写的）**不会还原或覆盖**——
  关掉开关只是"从此刻起不再改"，不会回滚历史改名。这是刻意的设计：
  无法区分"我们之前写的名字"和"玩家自己起的同名"，贸然还原会误伤自定义名。


⚠️ 第九个坑（1.3.0）：**`station.planetId` 不等于 `PlanetFactory.index`。**

1.2.9 投递主线程时带了 `station.planetId`，主线程用它取工厂：

```csharp
PlanetFactory factory = data.factories[planetId];   // ← 用错了 id
```

实测立刻报错：工作线程解析到实体属于 **`工厂 planetId=-1`**（`factory.index`），
而 `station.planetId` 是 **0**，于是主线程 `data.factories[0]` 找不到那座塔：

```
[改名] 主线程找不到塔3 的实体（planetId=0），跳过
```

**正确做法**：投递时**只带 `stationId`**，主线程用 `TryFindStationEntity(stationId)` 在
**所有已加载工厂**里按 `entityPool[i].id == i && e.stationId == stationId` 反查。
不要相信 `station.planetId` / `station.gid` 这类 id 能直接索引工厂数组。

⚠️ 第八个坑（1.2.9）：**"等下一帧主线程补上"是错误假设——必须投递到主线程队列。**

1.2.8 查明 `PlanetTransport.GameTick` **每帧都在工作线程**（装了 DSPOptimizations 等性能 mod）后，
采取的做法是"这次跳过、等下一帧主线程那次 tick 补上"。实测证明**下一帧同样在工作线程**：

```
[改名判定] 塔3 非主线程，暂不写入（实体 id=275，当前名=[]），下一帧重试
[改名判定] 塔3 非主线程，暂不写入（实体 id=275，当前名=[]），下一帧重试
   …（刷满整个日志，塔名始终为空）
```

1.2.9 的正确形态 —— **跨线程投递**：

1. 工作线程：只做**只读**判断（解析实体、读当前名字、比较），
   判定需要改名后把 **`planetId + stationId`（纯值类型，可安全跨线程）** 入队；
   `HashSet<int>` 去重，同一座塔只排一次。
2. 主线程：在 `UIStationWindow._OnUpdate` 里 `FlushRenameQueue()` →
   `ApplyStationRenameOnMainThread(planetId, stationId)`：重新解析工厂与实体、检查名字、写入、回读、请求刷新。

**关键点：不要跨线程传递游戏对象引用**（`StationComponent` / `PlanetFactory`），
只传值类型 id，到主线程再重新解析。UI 时机只有 `_OnUpdate` 可靠。

**通用教训合并**：安全门只拦"写"不拦"读"（1.2.8）；
而要真正完成写操作，必须在**真正的主线程时机**执行，不能靠"下一帧"这种时序假设（1.2.9）。

⚠️ 第七个坑（1.2.8）：**保护性 `return` 必须留日志，而且不要把"只读判断"一起拦掉。**

1.2.6 为修闪退加的线程闸门写成了：

```csharp
if (!UIStationWindowPatch.IsMainThread())
{
    state.renameSkippedOffThread = true;
    return;              // ← 静默返回：读名字、比较、记账全被跳过
}
```

`PlanetTransport.GameTick` 跑在非主线程 ⇒ 改名**每帧静默返回**，
表现为 `尝试=0/10` 且**一条 `[改名]` 行都没有**，
导致后面 1.2.5/1.2.6/1.2.7 三轮都在错误方向上找原因（先怀疑调用点位置，又怀疑缓存标志）。

1.2.8 的正确形态：**只把"写"延后到主线程，只读的判断照常执行**。

```csharp
bool offThread = !UIStationWindowPatch.IsMainThread();   // 不 return
// ...读实体、读当前名字、比较（只读，安全）...
if (offThread) { RenameDbg(...); return; }               // 只跳过写入
factory.WriteExtraInfoOnEntity(...);                     // 主线程才写
```

（1.2.9 进一步把"等下一帧"改成"投递主线程队列"，见第八个坑。）

**通用教训**：任何提前返回的保护分支都要有可观测的痕迹；
把"读/判断"和"写/副作用"分开，安全门只拦后者。

⚠️ 第六个坑（1.2.7）：**改名调用的位置很讲究——早了会误改空塔，晚了永远不改。**

正确位置：**在「第 1 格是本地需求的科学矩阵」+「第 2 格起确有黑雾材料」之后，
但在「本帧是否有产出 / 是否有空间」之前。**

| 放的位置 | 后果 |
|---|---|
| 提前到 `activeCount == 0` 之前 | 空塔/未配置的塔被强制改名（1.2.4 玩家实测投诉） |
| 放在"本帧真的兑换成功"之后 | 塔里配好材料但该帧还没轮到兑换时**永远不改名**（1.2.7 修的） |

判断依据应该永远是**"配置条件是否成立"**，而不是"本帧是否恰好产出了东西"。

⚠️ 第五个坑（1.2.5 修复的严重回归）：**"名字为空"≠"这座塔该改名"，门必须在调用方。**

1.2.4 为了修"状态回退后不再补写"，把判据写成"名字为空就补写"，
并且**在 `Tick` 的所有提前返回分支里都调用了 `SyncStationName`**
（槽位不足 / 未勾本地需求 / 第 1 格不是矩阵 / 本帧算力为 0 / 第 2 格起没材料）——
这些分支恰恰全是"不满足工坊条件"的情况。结果：**任何空白物流塔只要名字为空就被改成「黑雾工坊」**
（玩家实测："随便新建一个空白物流塔都强制改名了"）。

1.2.5 起：

- `SyncStationName` **全工程只有一个调用点**，位于
  "第 1 格是本地需求的科学矩阵 + 第 2 格起确有黑雾材料 + 还有产出空间"之后。
  空塔/未配置的塔**结构上不可能走到**。
- `SyncStationName` 内部只负责"比较并写入"，不再自行判断该不该改名：

  | 实体上的名字 | 动作 |
  |---|---|
  | `== 「黑雾工坊」` | 记账，不动 |
  | 其它任何非空名字 | 视为玩家自定义，**永不覆盖** |
  | 空 | 补写「黑雾工坊」 |
  | 读不到实体 | 直接 return，不猜不改 |

**教训：把"该不该做"的判断放在调用方（条件齐备处），把"怎么做"放在被调方；
被调方绝不能凭"目标状态缺失"就自行触发副作用。**

⚠️ 第四个坑（1.2.4）：**不要用缓存标志当"已完成"的判据——必须以实体上的实际名字为准。**

**塔名存储 = `PlanetFactory.ReadExtraInfoOnEntity` / `WriteExtraInfoOnEntity(entityId, text)`。**
这条已用**游戏本体的 IL** 直接核对（不再是靠 Multifunction 推断）：

```
UIStationWindow.OnNameInputSubmit   → PlanetFactory::WriteExtraInfoOnEntity   ← 游戏自己改名走这里
UIStationWindow.OnStationIdChange   → PlanetFactory::ReadExtraInfoOnEntity    ← 游戏自己显示名字走这里
```

调用 `WriteExtraInfoOnEntity` 的只有三处：`UIStationWindow.OnNameInputSubmit`、
`UIControlPanelStationInspector.OnNameInputSubmit`、`PlanetFactory.CreateEntityLogicComponents`。
`WriteMarkerName` 的调用方是 `UIMarkerDesc` / `BuildingParameters`（地图标记与建筑参数），与塔名无关。

`WriteExtraInfoOnEntity(id, text)` 的内部逻辑（IL）：

1. `id <= 0` 或 `entityPool[id].id != id` ⇒ **直接返回，什么也不做**（静默失败）；
2. 取 `extraInfoId = entityPool[id].extraInfoId`；
3. `extraInfoId <= 0` ⇒ `digitalSystem.NewExtraInfoComponent(EObjectType.Entity=0, id)` 新建组件；
4. `digitalSystem.extraInfoes.buffer[extraInfoId].info = text`。

2026-10-07 实测（1.1.3 阶段）：`[改名] 塔1 entityId=286 原名=[] → 「黑雾工坊」` 连打两次，
但立即回读仍是空 —— 后来查明是 `entityId=286` 那个槽 `pool[286].id=0`（空实体），
第 1 步静默返回。1.2.0 改为跨工厂反查后写入成功。
（当时的直写 `DigitalSystem` 兜底路径**已删除**：它绕过校验，写进没有实体挂靠的组件，读不回来。）

改名规则（`SyncStationName`，1.2.4 最终形态）：

- **状态驱动**：满足工坊条件（有材料）时，每 `RenameRetryTicks`(60) 帧
  **从实体重新读一次真实名字**（`ReadExtraInfoOnEntity`），按它决定动作，**不依赖任何缓存标志**：

  | 实体上的名字 | 处理 |
  |---|---|
  | `== 「黑雾工坊」` | 记 `renameSucceeded = true`，不再写 |
  | 非空且不是目标名 | 判定玩家自定义 ⇒ `nameIsManual = true`，停止自动改 |
  | 空 | **补写**「黑雾工坊」（塔怎么来的都一样） |

- 触发不再依赖"材料种数增加"（1.2.3 的修正）；也不要再加 `renameSucceeded` 之类的提前 `return`
  （1.2.4 的修正——那会变成过期缓存）。
- 写入后立即回读校验，并强制调用 `UIStationWindow.OnStationIdChange` 刷新窗口显示的名字。

窗口显示侧有同步：`UIStationWindowPatch.SyncWindowName` 把 `window.nameInput.text`
回填成 `ReadExtraInfoOnEntity` 的读回值（不一致才写）。两道必须保留的守卫：
`input.isFocused` 为真（玩家正在输入）时不回填，读到空值时不回填——
否则会把玩家刚打进去的名字覆盖掉（1.1.2 修的正是这个：当时同步读的是 `ReadMarkerName`）。

## 材料产出必须按槽位累积点数（1.1.6 修复，最重要的一条）

**症状**：只有能量碎片能产出，其它黑雾材料恒为 0 个，但矩阵照常被消耗。

**根因不是逻辑而是数值**：每帧每种材料的配额只有 `U × Y` 点。该存档 `Y=0.96` → **97 点/帧**，
而产出一个材料需要 `X × 材料算力` 点：

| 材料 | 单价 | `floor(97 / 单价)` |
|---|---|---|
| 能量碎片 | 50 | **1** ✅ |
| 黑雾矩阵 | 150 | 0 ❌ |
| 硅基神经元 / 物质重组器 / 负熵奇点 | 100 | 0 ❌ |
| 核心素 | 300 | 0 ❌ |

`Math.Floor` 恒为 0 ⇒ 除能量碎片外全部永远产不出。**矩阵侧早就有零头累积，材料侧漏了。**

**修法**：`State.materialPartial[]`（每槽位一个累积器，下标 = 槽位下标 − OutputSlotFirst）
+ `State.materialPartialItem[]`（记录该槽位当时是什么物品，换物品时清零）。
每帧 `materialPartial[idx] += creditPerMaterial`，产出时 `floor(materialPartial[idx] / 单价)`，
并从累积器里扣掉**实际花掉**的点数（会被矩阵池限制，所以按实际扣）。
关掉 `AccumulatePartialPoints` 则退化为"只用本帧配额"，就会复现上表全 0 的现象。

验证（模拟 1 分钟，`perTick=97`、引力矩阵 1500、3 种材料）：

| 模式 | 能量碎片 | 物质重组器 | 核心素 | 矩阵消耗 |
|---|---|---|---|---|
| 关闭累积 | 0/秒 | 0/秒 | 0/秒 | 0/秒 |
| 开启累积 | 116.3/秒 | 58.2/秒 | 11.6/秒 | 11.6/秒 |
| 理论值 | 116.4/秒 | 58.2/秒 | 19.4/秒 | 11.64/秒 |

## 诊断日志的坑（1.1.6 修正）

早期版本的 `[诊断]` 行每 2 秒才打印一次，而 `消耗矩阵` / `产出` 是**瞬时值**：
消耗是间隔触发的，采样永远落在"没消耗"的那一帧上，于是日志长期显示
`消耗矩阵=0 产出=0`，而玩家看到矩阵在掉 —— 一度把排查带偏。

现在这些字段只在**真正发生兑换**时打印，并新增 `VerboseLog`（默认开）逐槽位输出：

```
[槽位明细] 塔2 本帧消耗矩阵=3 产出=42 storage.Length=6 lastOutput下标=4
    第2格 itemId=5206 数量=100/10000 单价=50 累积点数=97 可换=1
    第3格 itemId=5203 数量=0/10000 单价=100 累积点数=197 可换=1
    第4格 itemId=5205 数量=0/10000 单价=300 累积点数=391 可换=1
```

## 材料槽位范围（1.1.1 引入，1.1.4 修正默认值）

**`OutputSlotLimit`（1.1.4 起默认 6）决定最后一个参与兑换的格号**：下标 = `OutputSlotLimit - 1`，
再夹到 `storage.Length - 1`，上限 `OutputSlotCapacity = 20`。第 1 格（矩阵）始终参与。

**这里踩过两次坑，改动前务必注意：**

1. 1.1.1~1.1.3 默认值是 4，含义是"最后一格 = 第 4 格"，即只处理下标 1..3。
   材料若放在第 5 格，它**照样被计入消耗**（`requiredPoints = 材料种数 × perTick`），
   却永远分不到产出配额 —— 表现为"矩阵消耗变快了，但某些材料就是不产出"。
2. **改了默认值还不够**：BepInEx 的 cfg 一旦生成就会保留旧值，`config.Bind` 的默认值不再生效。
   已实测到线上 cfg 残留 `OutputSlotLimit = 4`（还重复出现在两个分区里）。
   改默认值之后必须**同时改玩家的 cfg**（或删掉该行让它重建）。

## 自动改名（1.1.1 改用 ExtraInfo，1.1.4 修正 entityId）

**塔名存储 = `PlanetFactory.ReadExtraInfoOnEntity` / `WriteExtraInfoOnEntity(entityId, text)`。**
已用**游戏本体的 IL** 直接核对：

```
UIStationWindow.OnNameInputSubmit   → PlanetFactory::WriteExtraInfoOnEntity   ← 游戏自己改名走这里
UIStationWindow.OnStationIdChange   → PlanetFactory::ReadExtraInfoOnEntity    ← 游戏自己显示名字走这里
```

`WriteExtraInfoOnEntity` 的内部逻辑（IL）：

1. `id <= 0` 或 **`entityPool[id].id != id`** ⇒ **直接返回，什么也不做（静默失败）**；
2. 取 `extraInfoId = entityPool[id].extraInfoId`；
3. `extraInfoId <= 0` ⇒ `digitalSystem.NewExtraInfoComponent(EObjectType.Entity=0, id)` 新建组件；
4. `digitalSystem.extraInfoes.buffer[extraInfoId].info = text`。

**关键：不要用 `station.entityId` 直接写，也先别只查 `station.planetId` 那个工厂。**

游戏本体的 IL 给出了唯一可靠的不变式（`StationComponent.Init` 的最后一句）：

```
ldarg.s _entityPool ; ldarg.2(_id) ; ldelema EntityData ; ldarg.1(_entityId) ; stfld EntityData::stationId
```

即 **`entityPool[station.id].stationId == station.id` 必然成立**，而该实体的下标恰好是 `station.entityId`。
所以正确做法是：**在 `entityPool` 里找 `e.id == i && e.stationId == station.id` 的那一项**。

但 1.1.9 实测在自己的工厂里**匹配数为 0**，且 `pool[station.entityId].id == 0`（空槽）：

```
[改名] 塔2 反查实体失败：stationId匹配数=0 首个匹配下标=-1 station.entityId=276[id=0 protoId=0 stationId=0]
```

结论：那座塔的实体**不在 `station.planetId` 对应的工厂里**。
1.2.0 起 `ResolveStationFactory()` 遍历 `GameMain.data.factories` 全部已加载工厂去找，
并返回实体所在的工厂（`WriteExtraInfoOnEntity` 必须用**那个**工厂调用，不能用 station 自己的）。

⚠️ 一个反复踩的坑：**改名必须失败后重试，且重试不能用"只警告一次"当闸门。**

- 1.1.9 用 `entityWarningLogged` 挡住每帧刷屏 —— 结果**把重试也一起挡掉了**：
  新建塔时先放第 1 格、再放材料，第一次 `materialAdded` 触发时实体尚未注册完，
  改名失败后**永远不再尝试**。载入存档时实体已就绪，所以那条路一直是好的，
  于是表现为"载入存档能改名、新建塔不能"（玩家 1.2.0 实测）。
- 1.2.1 起：失败置 `state.renameFailed = true`，之后**每 `RenameRetryTicks = 60` 帧重试一次，
  上限 `MaxRenameAttempts = 10` 次**；成功即停（`renameFailed = false`，后续不再进入重试分支）。
  告警仍然只打一次，但**不再阻止重试**——这两件事必须分开。
- 每次尝试都写日志：`第 N 次：实体 id=… 原名=[…] 回读=[…] 成功/未生效`，
  成功后再强制刷一次窗口名。

⚠️ 第四个坑（1.2.4）：**不要用缓存标志当"已完成"的判据——必须以实体上的实际名字为准。**

1.2.3 引入了 `renameSucceeded`，并让它直接 `return`。实测立刻出现反例：

```
塔1 已改成功=是 自定义名=否 当前塔名=[空]     → 名称不符    ← 标志过期，永远不再补写
塔3 已改成功=是 自定义名=否 当前塔名=[黑雾工坊] → 已是目标名   ← 正常
```

塔1 的标志停在"已成功"，但实体上的名字被清空了（拆掉重建、或游戏重置了 extraInfo），
于是改名永久失效。**这正是玩家报告的"空塔手动配置物品后不改名"**。

1.2.4 起 `SyncStationName` 每 `RenameRetryTicks` 帧读一次实体的真实名字（`ReadExtraInfoOnEntity`），
按它分三种情况处理：

| 实体上的名字 | 处理 |
|---|---|
| `== 「黑雾工坊」` | 记账 `renameSucceeded = true`，不再写 |
| 非空且不是目标名 | 判定玩家自定义 ⇒ `nameIsManual = true`，停止自动改 |
| 空 | **补写**「黑雾工坊」（塔怎么来的都一样） |

教训合并成一句：**这类"让游戏状态达到某个目标"的功能，判据必须每次从游戏侧重新读取，
不能缓存成布尔标志。** 缓存只可用于跳过高开销操作，不能用于决定"是否还需要做"。

1.2.2 的日志同时给出了成功与失败两种现场：

```
（旧塔）材料种数=1 上次种数=1 当前塔名=[黑雾工坊] → 已是目标名      ← 之前改成功过
（新建塔）材料种数=1 上次种数=1 当前塔名=[空]     → 名称不符        ← materialAdded=false，改名代码从未执行
```

新建塔、拆掉重建、粘贴蓝图时，材料往往在**第一次 Tick 之前**就已经放好，
`activeCount` 从 0 直接变成 1 却没被 `Tick` 观察到，`materialAdded` 永远为 false ⇒ 改名一次都不跑。

1.2.3 起改为按 **"满足工坊条件且 `!state.renameSucceeded`"** 触发：

- 不再依赖材料种数变化，塔无论怎么来的都会补上改名；
- 成功后置 `renameSucceeded = true`，之后不再重复写；
- 玩家清空名字（`ReadExtraInfoOnEntity` 返回空）时，`nameIsManual` 复位，恢复自动改名；
- 仍保留"两次尝试间隔 ≥ `RenameRetryTicks`、最多 `MaxRenameAttempts` 次"的节流。

**结论**：这个功能的正确形态是"**状态驱动**"（尚未达成目标就补做），
而不是"**事件驱动**"（只在某个瞬间变化时做一次）。事件驱动的写法在
建塔/读档/蓝图/重建等路径上必然会漏。

1.2.2 实测日志 `回读=[黑雾工坊] 成功`，但玩家反馈"没生效"——原因在界面刷新那一侧：

- `RefreshStationWindowName()` 里原来有 `GetStation(window) != station` 的**引用比较**。
  核心逻辑传的是 `PlanetTransport.stationPool[i]`，`GetStation` 返回
  `transport.stationPool[window.stationId]`，正常是同一引用；一旦不是（热重载/切星/对象池重建）
  就会**静默 return**，什么都不做也没有日志。现已放宽为"窗口已打开即刷新"，
  并在跳过时也写日志说明原因。
- 另外窗口自己还有个兜底：`UIStationWindowPatch.SyncWindowName` 每帧把 `nameInput.text`
  回填成 `ReadExtraInfoOnEntity` 的读回值，同样受"玩家正在输入时不回填"的保护。

**排查入口**：`DiagnosticLog = true` 时，每座塔每 2 秒输出一行 `[改名状态]`（与兑换是否成立无关），
包含开关、材料种数（当前/上次）、是否被玩家自定义、失败标志与尝试次数、解析到的实体 id 与
工厂 planetId、实体上当前塔名、是否已是目标名。看这一行就能判断卡在哪一步。

另：直写 `DigitalSystem.extraInfoes.buffer[id].info` 的兜底路径**已删除**。
它绕过了 `entityPool[id].id == id` 校验，会往一个没有实体挂靠的组件里写字符串，
`ReadExtraInfoOnEntity` 永远读不回来——"成功"是假的。

## 运行时未验证项（待进游戏确认）

1. 各槽位材料是否都能正常产出（1.1.4 的 `OutputSlotLimit = 6`）。
2. 塔名是否被改成「黑雾工坊」；日志 `[改名]` 会写明 `实体 id=` 与回读值。
3. `?` 控件位置（当前 `HelpRight = 48` / `HelpTop = 49`）。
4. 克隆出来的控件外观与悬停提示是否正常（原生模板不可用时 BepInEx 日志里会有告警）。
5. `GameMain.history.techSpeed` 的实际倍率（该存档读到 96/97，即工具提示的 `100×0.96`）。

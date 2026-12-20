# TTenYX-DSPMods

《戴森球计划》（Dyson Sphere Program）的个人 mod 源码合集。

> 各 MOD 的成品 zip 在 `..\2.导出的MOD\`；设计目标/计划书在 `..\0.MOD设计目标\`；
> 本工作区总索引见 [`../README.md`](../README.md)。

## MOD 总表（版本以各目录 `manifest.json` 的 `version_number` 为准）

| Mod | 说明 | 版本 |
|---|---|---|
| [AutoMiner](AutoMiner/) | 单点/全星批量铺矿，原油萃取站旋转，自动补料与自动飞行 | v0.4.3 |
| [SorterReverser](SorterReverser/) | 已建成分拣器原地反转，保留槽口、落点与筛选 | v1.0.3 |
| [ControlPanelPlus](ControlPanelPlus/) | 物流总控面板优化 —— 展开/折叠、星图定位、设置复制粘贴、筛选交集、热键、非本地取放、槽位拖放 | v1.2.1 |
| [DarkFogWorkshop](DarkFogWorkshop/) | 黑雾工坊 —— 物流塔用科学矩阵自动产出黑雾材料 | v1.1.5 |
| [SmartWarningIcons](SmartWarningIcons/) | 智能警告图标 —— 缺原料红标 + 产物堆砌黄标 + 可配置矿脉枯竭 | v1.2.2 |
| [IconFix](IconFix/) | 图标选取面板可插入「图标+名称」文本码，Shift+左键快速插入/升级 | v1.0.2 |
| [BpFieldDragSort](BpFieldDragSort/) | 蓝图库属性行拖动排序 | v0.1.2 |
| [TextBoost](TextBoost/) | 设置内「文本字号放大」滑块 | v0.0.3 |
| [BpToolOpt](BpToolOpt/) | 蓝图工具 —— 分区折叠、检查器编辑、蓝图库便捷操作与单机重型功能 | v0.1.1 |
| [DashboardWeb](DashboardWeb/) | 把游戏内仪表盘以只读网页放到副屏或平板 | v0.1.0 |
| [ItemExchanger](ItemExchanger/) | 物品兑换器 —— 用流速监测器回收货物换点数，再消耗点数生成物品 | v0.1.0 |
| [BlueprintPasteTimer](BlueprintPasteTimer/) | 记录每次粘贴蓝图的建成耗时 | v0.1.0 |
| [QuickLaunchDSP](QuickLaunchDSP/) | 缩短登录前的开屏固定等待 | v1.0.0 |
| [HitchDoctor](HitchDoctor/) | 卡顿取证：帧时间、MOD/补丁耗时、GC、慢调用栈 | v0.2.0 |
| [TextTweaks](TextTweaks/) | 按界面和控件独立调整字号 | v0.1.0 |
| [AutoPlaceMiner](AutoPlaceMiner/) | 大型采矿机自动摆放 —— `Q` 自动找覆盖矿脉最多的位置/角度放置，`Alt+Q` 批量铺设，水中矿脉自动地基、掩埋矿脉恢复（Satroki 上游的本地 fork） | v1.3.1 |
| [SmartDustbin](SmartDustbin/) | 垃圾桶 —— 储物仓/储液罐/传送带标签按条件消耗物品 | v0.2.0 |
| [BetterWarningIcons](BetterWarningIcons/) | 警告图标 —— 原料不足图标、矿脉枯竭阈值。Raptor 上游的 0.10.34+ 本地修复 | v0.0.6 |
| [BlueprintBeltSaver](BlueprintBeltSaver/) | 蓝图省带 —— 短带合并为长带 + 徒手拉带用长带，蓝图窗口一键「长带优化」 | v1.0.4 |
| [BuildToolOpt](BuildToolOpt/) | 建筑工具/蓝图 UI 优化（starfi5h 上游的本地维护） | v1.2.0 |
| [BulletTime](BulletTime/) | 游戏速度控制（0.01F/s–10x）、战术暂停、预设档位热键、后台自动存档 | v1.6.0 |
| [DSP-StatsData](DSP-StatsData/) | 数值统计增强 | v2.0.5 |
| [DSP-TechTweaks](DSP-TechTweaks/) | 科技调整（含 CheatEnabler 兼容层） | v1.0.0 |
| [DSP_PlanetFinder](DSP_PlanetFinder/) | 行星查找器（上游 hetima 的本地分支，提过 [PR #26](https://github.com/hetima/DSP_PlanetFinder/pull/26)） | v1.3.2 |
| [DevOptions](DevOptions/) | 开发者选项，V1/V2/V3 三代并存（V3 为 `DSP-DevOptionsV3`） | V1 1.0.0 / V2 2.0.0 / V3 3.0.0 |
| [FXDSP](FXDSP/) | SkyeDrem 的 FXDSP（物品本位杠杆交易、建筑币兑换、物流交付平台），本目录含价格导出子目录 | 见 `FXDSP/DSPmod/FXDSP/` |
| [UITweaks-字体调整-未完成MOD](UITweaks-字体调整-未完成MOD/) | UI 字体调整（未完成） | v1.1.0 |

已发布到 Thunderstore（团队 `TTenYX`）的 11 个：AutoMiner、SorterReverser、ControlPanelPlus、DarkFogWorkshop、SmartWarningIcons、IconFix、BpFieldDragSort、TextBoost、BpToolOpt、DashboardWeb、ItemExchanger。

非 MOD 条目：`thunderstore发布流程/`（发布 SOP：`thunderstore发布流程/MOD发布流程.md`）、
`问题反馈/`（玩家问题反馈与 `已发布MOD审计-2026-12-15.md` 审计报告）。
DarkFogWorkshop 相关文档（`DARKFOGWORKSHOP-BUILD.md`、`DarkFogWorkshop-视频脚本.md`）
已归档到 [DarkFogWorkshop/](DarkFogWorkshop/) 内。

---

## DarkFogWorkshop 黑雾工坊

**用科学矩阵，自动化生产黑雾材料。**

不加配方，不加建筑，不改动任何原版数据 —— 只给已有的**物流运输站**加一条新产线。

### 生效方式

一座物流运输站满足以下条件时自动生效：

1. **第 1 格**放入**科学矩阵**（电磁 / 能量 / 结构 / 信息 / 引力 / 宇宙）；
2. 第 1 格设置为**本地需求**；
3. **第 2 格起**放入想产出的**黑雾材料**，一格一种。

触发条件要求「第 1 格是科学矩阵」且「第 1 格设为本地需求」，两者缺一不可。
条件不满足的塔完全不受影响。

### 生效后有游戏内提示

物流塔配置窗口的**关闭按钮正下方会出现 `?`**，**鼠标悬停**即弹出实时账本：
矩阵转化算力速度、每分钟算力、各槽位的消耗速度与转化速度、全部物品的算力对照表。

### 算力算法

```text
每分钟算力（点）      = U × Y
单种材料生成速率      = 每分钟算力 ÷ 该材料算力          （个/分钟）
矩阵消耗速率          = 材料种数 × 每分钟算力 ÷ 矩阵算力  （个/分钟）
```

`U` = 黑雾工坊初始算力（配置项 `MatrixPointPerMinute`，默认 `7200`）；
`Y` = 矩阵转化算力速度，默认取存档的研究速度。

完整说明见 [DarkFogWorkshop/README.md](DarkFogWorkshop/README.md)。

---

## SmartDustbin 垃圾桶

**把原版已有的开关变成垃圾桶，按条件消耗输入物品。** 无需前置 MOD，不写入存档。

- **储物仓**：小型/大型储物仓把「自动化输入限制」滑条拉到 0 时，消耗所有输入的物品——手动放入、分拣器、开采器、无人机，以及储物仓上方的传送带末端与四向分流器落料。
- **储液罐**：「输入」开关设为关时，消耗所有经传送带和手动注入的液体（只消耗液体类物品；固体货物照常通过）。
- **传送带**：给传送带设置图标标签信号 **SIGNAL-404** 后消耗经过的物品。标签数量 0（默认）= 全部消耗；填 N = 每统计周期（默认 1 分钟）消耗 N 个。速率按物品个数计、以整堆货物为单位扣减（一堆最多 4 个）。

消耗量计入产量统计的「消耗」。全部开关与统计周期可在 cfg 中配置并热生效。
完整说明见 [SmartDustbin/README.md](SmartDustbin/README.md)。

---

## 构建

需要 .NET SDK（目标框架 `netstandard2.1`）：

```powershell
dotnet build DarkFogWorkshop\DarkFogWorkshop.csproj -c Release
```

产物：`DarkFogWorkshop\bin\Release\netstandard2.1\DarkFogWorkshop.dll`，
复制到 `BepInEx\plugins\` 即可。各 MOD 的完整编译/部署规程统一见
[`../9.准则与参考/MOD-BUILD.md`](../9.准则与参考/MOD-BUILD.md)，
自动化自测见 [`../9.准则与参考/MOD-SELFTEST.md`](../9.准则与参考/MOD-SELFTEST.md)。

### ⚠️ 关于 `DysonSphereProgram.GameLibs`

该包是**从游戏本体派生的程序集**，不在 nuget.org 上（那里只有一个占位版本），
也无法随仓库分发 —— 所以本仓库**无法做到 clone 后直接编译**，这是 DSP mod 开发的常态。

要编译，需要本机已有该包（装过 DSP mod 开发环境的话，它就在 NuGet 缓存里）。
`NuGet.config` 已把项目下的 `offline-feed\` 列为可选包源，无外网时执行一次：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File DarkFogWorkshop\tools\export-offline-feed.ps1
```

即可把缓存中的 `.nupkg` 导出到 `offline-feed\` 做离线编译。
该目录已被 `.gitignore` 忽略，不会提交。

其余依赖（BepInEx、HarmonyX、UnityEngine.Modules、Mono.Cecil）均可从 nuget.org 还原。

### 部署（可选）

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File DarkFogWorkshop\tools\deploy.ps1
```

默认部署到 r2modman profile「0.10.35 new」；路径可用 `DarkFogWorkshop.csproj` 里的
`ProfileDir` 属性覆盖。当前基准 profile 为 `TEST`（见
[`../9.准则与参考/新建profile指导.md`](../9.准则与参考/新建profile指导.md)）。

---

## 目录结构

每个 MOD 一个独立目录，惯例内容：源码（`*.cs`）、`*.csproj`、`manifest.json`、
`README.md`、`CHANGELOG.md`、`icon.png`、`tools/`（部署/发布脚本）。

```text
1.我的MOD/
├── README.md                  本文件
├── DarkFogWorkshop/           黑雾工坊（源码 + tools/deploy.ps1 + tools/export-offline-feed.ps1）
├── SmartDustbin/              垃圾桶
├── ControlPanelPlus/          总控面板优化
├── BetterWarningIcons/        警告图标
├── BlueprintBeltSaver/        蓝图省带（src/ + docs/ + tools/）
├── BuildToolOpt/              建筑工具优化
├── BulletTime/                游戏速度控制
├── DSP-StatsData/             数值统计（含 build_and_deploy.ps1 / build_package.ps1）
├── DSP-TechTweaks/            科技调整
├── DSP_PlanetFinder/          行星查找器
├── DevOptions/                DevOptions V1/V2/V3 三个子工程
├── FXDSP/                     SkyeDrem FXDSP 本地维护 + FXDSP-价格导出/
├── IconFix/                   图标选取增强
├── UITweaks-字体调整-未完成MOD/  未完成，勿发布
└── thunderstore发布流程/       发布 SOP 与工具
```

## 许可

未附带许可证文件。如需授权他人使用、修改或再分发，请先补充 `LICENSE`。

## 环境

- 游戏版本 **0.10.35**
- **BepInEx 5**（x64）
- 目标框架 `netstandard2.1`

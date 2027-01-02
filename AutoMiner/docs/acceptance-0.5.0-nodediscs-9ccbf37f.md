# AutoMiner 0.5.0 验收：右栏矿点 32px 圆饼（9ccbf37f）

2027-01-01 · 本地 TEST 开发构建，未上传。公开 0.5.0 仍是先前发布件；本构建在 `8b23ade3`（Alt+Q 多任务队列、短桥接间距修复、HUD 逐条提示）之上只改右栏矿点标记，继续沿用 `0.5.0` 做同版本 TEST 开发验证。

## 一、需求与口径

- 用户反馈右栏矿点太小，希望是「一个圆饼贴着一个」；并问是否符合实际矿物碰撞。
- 实装核对（0.10.35.29659 源码与实装 `resources.assets`）：
  - 固体矿点碰撞预制体 `Ore/Prefabs/*-ore-1-cl` 使用 `SphereCollider`，半径 **0.5 m**、球心 y=0.4；`PlanetModelingManager` 绑定时不缩放。油井碰撞半径 1.5 m。
  - 原版按 2.1 m 单位步进生成矿点，节点最小临时距离² 0.85 → **最小中心距约 1.94 m**；常见 20–25 点/簇，簇半径上限约 12.6 m。
  - `VeinProto.CircleRadius = 1.0 m`（油井 1.5 m）用于悬停圆圈与射线拾取，**不是碰撞半径**。
  - 单个矿点实际是一组约 2.7 m 宽的矿石模型，相邻模型会重叠，所以实机矿簇看起来成片；这是外观，不是圆饼碰撞。
- **比例尺更正**：`DepositMapLayout.MaxScale = 20f`，本轮 1600×900 实机截图的 2 m 比例尺约 39px，地图约 **20px/m**。此前讨论用的尺度对照图误按 32px/m 绘制，其 32/64/86px 换算作废，以本条为准（该图仅留作讨论过程，不再作为实现依据）。按实际比例，真实碰撞直径 1 m ≈ 20px，最小中心距 1.94 m ≈ 39px（相邻碰撞边到边余约 19px），选中圈直径 2 m ≈ 40px，矿石模型约 2.7 m ≈ 54px。
- 用户决定：「先做32x，未来可能改成64x」。本轮按**固定 32px 圆饼**视觉尺寸实现，不随地图比例缩放：在约 20px/m 下相当于约 1.6 m 直径，大于真实碰撞（1 m）、小于选中圈（2 m）；最小中心距处本体间约余 7px、含深色外沿约余 3px，形成接近贴靠的观感。它是用户指定的视觉尺寸，**不宣称严格等于碰撞投影**。后续改 64px 只需调整 `NodeDiscDiameter` 一个常量，外沿、命中区与图例尺寸由它派生。

## 二、实现

- [DepositMapLayout.cs](../src/DepositMapLayout.cs)：`NodeDiscDiameter = 32f` 为唯一尺寸源；当前派生 `NodeRim=2f`、`NodeVisualDiameter=36f`、`NodeHitDiameter=40f`、`NodeLegendDiameter=14f`、`NodePickRadiusSquared=18²`。若改为 `64f`，自动得到外沿 4px、外径 72px、命中 76px、图例 18px。图例标签与计数的间距使用新图例尺寸，420 最小栏宽仍留有足够宽度。
- [NativePanel.DepositMap.cs](../src/NativePanel.DepositMap.cs)：
  - 删除 `diamondSprite`；`StateSprite` 只返回实心圆 `dotSprite`（已建、无矿机覆盖）与空心环 `ringSprite`（仅待建覆盖），三态统一圆形。
  - 矿点绘制改为 32px 圆饼 + 36px 深色外沿，命中按钮 40px；图例圆点从 10px 增至 14px。颜色保持绿 `(140,225,150)`、蓝 `(126,196,255)`、橙 `(255,177,103)`。
  - 新增 `MapPointHitFilter`：按 20px 半径的圆形命中区判定，避免 40px 方形按钮的四角互相遮挡；`MapMinerHitFilter` 的矿点优先阈值从旧 10px 命中的 92 改为 36px 外沿的 18²=324，矿机徽标靠近大圆饼时仍由更近的矿点获取悬停提示。
- 矿点位置、投影、三态数据、覆盖轮廓、矿机图标、计数与悬停提示文案均未改；不碰铺设、电网、队列、自动前往或存档逻辑。
- [README.md](../README.md) 中英三态说明同步为圆饼（绿实心圆 / 蓝空心圆 / 橙实心圆）。

## 三、离线与隔离实机

- 离线：引用 0.10.35.29659 正式程序集重建主件与探针，**0 警告、0 错误**；**`25065 passed`**（新增 7 项：32px 常量及派生尺寸、窄栏图例间距、无菱形字段、`StateSprite` 仅 dot/ring、存在 `MapPointHitFilter` 等）。
- 主 DLL：464,384 字节，SHA-256 `ac4888afa921cce7282bad3db112475cb727b3ab7386639fb74d3fcf94f60e35`，构建 `9ccbf37f`。
- 探针：130,560 字节，SHA-256 `5402473af3097d90f93144366b0af6408179ac83c38feeba63f5d63a9a159ff2`。
- 1600×900 静音隔离实机：请求 **`fc94d33421bf4335b70663c5ad806f13`**，[原始断言](../tests/Live/out/fc94d33421bf4335b70663c5ad806f13/selftest.log) **`PASS=78 FAIL=0`**。只读 `autominer_live_evidence` 返回 `consistent`（8 项绑定检查通过，`report_sha256=5210ab264562ad3a1302f2d0058be5a1d9571ccdd5f29d7b6d6c8af657c27f5e`）；`run-info.json`：自然退出、`exit_code=0`、配置未变、临时探针已清理；1,609 项受保护存档未变（清单哈希 `8872de07...`）；完成时间 `2027-01-01T13:33:17.356+00:00`。
- 新增/更新断言：
  - `live deposit map node discs :: circleStates=True discs=True legend=True dot=32 rim=36 hit=40 legendDot=14 shapes=2 legendShapes=AutoMinerMapDot/AutoMinerMapRing/AutoMinerMapDot`：三态颜色仍为 1/1/18；已建与无矿机使用实心圆，仅待建使用空心环；矿点 32px、外沿 36px、命中 40px、图例 14px。
  - `live deposit map tri-state` 的精灵种数由 3（含菱形）变为 2，三态颜色、真实夹具绑定、矿机图标与计数仍全部通过。
  - 实机图：[deposit-node-discs-live-9ccbf37f.png](previews/deposit-node-discs-live-9ccbf37f.png)，1,318,188 字节，SHA-256 `38400b2018438641e9b6bd2d0cc278129520740ecbbda3567b5d0c1032b69e4d`。右栏显示 20 个 32px 圆饼（1 绿实心、1 蓝空心、18 橙实心），彼此接近、图例同为 14px 圆点。
- 回归：Alt+Q 队列（重复忽略、第二目标入队、面板运行态与三按钮禁用、超时跳过进度、停止清空、两目标自动补电完成）仍全部通过；短桥接 `ab=23.00 ac=21.15 bc=4.96`、`power merge`、HUD 逐条提示等也全部通过。

### 验证边界（如实记录）

- 隔离实机是私有内存沙盒与受控夹具（1 已建 / 1 仅待建 / 18 无矿机的三态与真实矿点盘面）；三态逐色、尺寸、图例与圆形精灵均已核对，但**未用真实鼠标逐点悬停**验证 `MapPointHitFilter`；离线仅断言其存在与半径常量，实机弹窗内容未逐点验证。
- 本轮只实现并验证 32px；64px 方案未构建、未截图。改为 64px 时需同步离线断言中的预期值并重新实机验收。
- 32px 为固定视觉尺寸，不随地图比例变化；窄栏或大跨度矿簇中圆饼可能互相贴靠或重叠，这是该固定尺寸的预期取舍。严格碰撞投影（约 20px）或选中圈口径（约 40px）本轮未采用。
- 完整 TEST 24 包同装运行、R2 界面停用/启用往返仍未验证；本轮未启动玩家存档或 TEST 游戏。

## 四、打包与 TEST 导入

- 完整开发包：[AutoMiner-0.5.0-dev-nodediscs-9ccbf37f.zip](../dist/AutoMiner-0.5.0-dev-nodediscs-9ccbf37f.zip)，2,440,128 字节，SHA-256 `ca4920b9da9fa2ce11e41c5350962149f43e0535f5de9d5ad8539d40628fec47`；6 个文件，包内 DLL 为 `ac4888...`、README 为 `1fac5295...`。
- 2027-01-01 21:33:43–46，自动部署器完成直写导入并 `verified`，见 [自动导入日志](../dist/auto-deploy.log#L22-L24)；备份事务 `...\profiles\TEST\_deploy_backups\TTenYX-AutoMiner\20270101-213346-thvx30fz`，`pending-test.json` 已不存在。
- `r2_import_evidence` 为 `consistent`（ZIP/cache/TEST 6 文件逐字节一致、版本 `0.5.0`、条目启用）；`r2_offline_deploy_check` 为 `consistent`（窗口无占用、AutoMiner 6 文件复制且无缺/多/差异）；`r2_entry_sanity` 为 `ok`。`mods.yml` 未改写（SHA-256 `13ae3b9fed657cdac5f3028efe740db528af6cdfbb8c463f2336e39967bd9b29`），`online_source: true`，实际 DLL 已是本地开发构建 `ac4888...`。
- **未上传** Thunderstore、未 push GitHub、未打标签、未改公开 `dist/AutoMiner-0.5.0.zip`（仍为 `850ef208...`）或发布树；R2 界面名称/图标与停用→启用往返待用户下次打开确认，下次启动 TEST 才加载新构建。

# DashboardWeb 前端规格（v1）

> 2026-12-15 晚修订：实现已改为原版预设字段卡、统一 UI 单位与动态画布；具体口径与证据见 `docs/测试记录-0.1.0.md` §5.5。本文件保留为首版契约与历史参考。

目标：在游戏外浏览器里复刻《戴森球计划》原版仪表盘的观感与信息密度，数据来自 MOD 的只读 HTTP 接口。
本文件是前端的唯一契约来源；JSON 字段以 `docs/contract/snapshot-sample.json` 为准。

## 交付文件（只写这些路径）

在 `K:\戴森球计划\【MOD】修改仓库\1.我的MOD\DashboardWeb\` 下：

- `src/Assets/index.html`
- `src/Assets/app.css`
- `src/Assets/app.js`
- `docs/contract/serve.py`（本地预览用：把 `src/Assets` 当静态目录，`/api/v1/snapshot` 返回 sample JSON，`/api/v1/icon?ref=...` 返回占位图或 404）
- `docs/contract/screenshots/*.png`（自测截图）

不要改 `src/*.cs`、csproj、manifest 等 C#/打包文件；不要新增前端框架或外部依赖。

## 运行环境

- 现代 Chromium / OBS 浏览器源；允许 ES2019、fetch、AbortController、CSS Grid。
- **禁止任何外部网络资源**（字体、CDN、图标库、图片外链）：全部自包含。系统字体栈即可。
- 页面由 MOD 内嵌资源伺服，路径恒为同源根 `/`；接口相对路径 `/api/v1/snapshot`。
- 语言：默认中文；`?lang=en` 时英文。文案用 `data-i18n` 或 JS 字典，不要硬编码两套 DOM。

## 接口

### `GET /api/v1/snapshot?page=<pageId>&history=1`

- 返回 `snapshot-sample.json` 同结构。`page` 省略时服务端用当前/第一张有效页。
- `pages[]` 是页目录；`page` 是当前页；`cards[]` 是该页图表。
- 轮询建议：连接成功后每 1 秒一次；上一次完成后才发下一次；切换页签立即请求并丢弃旧响应（AbortController + 序列号双重校验）。
- `state`: `menu`（未进存档）| `waiting`（进档中）| `running` | `paused`。
- 卡片 `state`: `ready` | `pending` | `stale` | `unsupported` | `empty`。
- 卡片 `data.refState`（生产卡）：`ready` | `pending` | `stale`，只影响参考速率的显示状态。
- 错误：HTTP 非 200 时显示离线状态，保留上次画面但醒目标注“离线/最后更新”；不要清空数据。

### `GET /api/v1/icon?ref=<kind>:<id>`

- 返回 PNG 图标（游戏原版物品/科技图标）。404 或解码失败时前端回退为类型字形（内联 SVG）。
- `ref` 形如 `item:6002`、`tech:1001`、`type:AstroPower`。同一卡片多个元素可复用同一 URL（浏览器缓存）。

## 版式

### 顶栏（固定）

- 左：标题「星区仪表盘 / DASHBOARD」+ 连接状态点（已连接/离线/等待游戏）。
- 中右：采样时间（相对时间，如「2 秒前」）、`导出本页 JSON` 按钮、`全屏` 按钮、局域网提示（若快照无该字段则隐藏）。
- 下面一行是页签：显示 `pages[].name`，当前页高亮；点击切页。页签过多时横向滚动/收缩，不换行破版。

### 内容区

- **桌面**：按 `grid`（格数）绝对定位：容器 `aspect-ratio: grid.x / grid.y`，每张卡片 `left = pos.x/grid.x`、`top = pos.y/grid.y`、`width = pos.w/grid.x`、`height = pos.h/grid.y`（百分比），格间距约 0.6% 留缝。这样复刻游戏里图表的位置与长宽比。
- **窄屏**（< 900px 或 portrait）：放弃绝对定位，按 y→x 顺序堆叠为单列/双列，卡片高度自适应。
- 背景：深蓝近黑（约 `#0a1420`）+ 极淡网格线；卡片为半透明蓝黑面板（约 `#123049` 60–75% 透明度）+ 1px 冷色描边 + 很轻的内高光，圆角 6–8px。

### 卡片通用

- 标题行：`name`（主标题，浅蓝白），右侧小徽标：`参考待刷新`（amber）/`计算中`（灰蓝）/`暂不支持`（灰）；卡片 `locked` 时标题左侧出现小锁图标。
- 标题左侧：图标（`icon` 字段，48–56px；1x1 卡片更小）。无图标用类型字形。
- 数值：等宽数字（`font-variant-numeric: tabular-nums`），大号浅白；单位用小号灰蓝；参考值小号灰。
- 颜色沿用游戏：生产/正向 = 青蓝 `#6fdcff`，消耗/负向 = 橙 `#ffb37a`，参考 = 灰 `#9fb3c8`，警告 = `#f5c26b`，错误 = `#ff7b7b`。
- 数字格式按游戏 KMG：绝对值 < 10000 原样（千分位）；≥10000 用 k/M/G/T/P/E，保留 3 位有效数字（如 `1,017,617` → `1.02M`，`1693775` → `1.69M`）。速率后缀 `/ min`。
- 卡片尺寸自适应：
  - `h == 1`：紧凑。标题一行；内容一行：主数值 + 参考（若空间允许）；宽度 ≥2 时右侧放迷你柱状历史图。
  - `h >= 2`：详细。标题一行；下面 2–3 行指标（生产/消耗/参考，或按类型）；右侧或下方放历史柱。
  - `w == 1`：只显示主数值与图标，标题可截断。

### 各类型渲染

`type` 字段决定渲染器；`data` 字段见 sample。所有类型都必须有兜底：未知类型显示名称 + `暂不支持此图表`，不能空白或报错。

1. `itemProduction`：图标 + 物品名；生产（青）、消耗（橙）、参考（灰）；`isTotal` 为 true 时单位为空、数值为累计总量，且不显示“参考速率”作为比率（可显示“参考速率”仅当 `refState` 非 pending）。`h>=2` 时补：进口/出口速率、进口/出口储存区、仓库数、垃圾数。历史柱：`history.product` / `history.consume` 两组叠放（生产在上、消耗在下或双色并排），按 `history.peak` 归一化；无历史时不显示柱区。
2. `power`：发电量/耗电量为主数值，副行显示放电、充电、护盾、累计；单位 W（KMG 后加 W）。
3. `tech`：科技名 + 进度条 + 百分比 + 剩余时间（mm:ss）+ 上传速率（Hash/s）。
4. `dyson`：发电量为主值；副行太阳帆/节点/框架/壳层，计划/已建 SP、CP；光度与充足率。
5. `storage`：物品名 + 总量/容量进度条；`h>=2` 时列出 `items[]` 前几行（名称 + 数量）。
6. `transport`：`rows[]` 物品吞吐列表（名称 + KMG/min），底部显示飞船/运输机/运输船工作比（若有）。
7. `resource`：`rows[]` 列表：名称 + 数量（矿脉显示矿脉数 + 储量 KMG）。
8. `veinGroup`：`rows[]`：矿脉坐标/数量/采集数/掩埋。
9. `atField`：护盾能量/上限进度条 + 伤害阻挡 + 覆盖/填充率。
10. `singleMonitor`：流量值/上限 + 周期 + 通过状态（通过=青、未通过=红）。
11. `singleProducer`：设备名 + 产物列表 + 进度；`working` 影响状态色。
12. `singleStorage`：容量 + 物品列表。
13. `warning` / 其他：`unsupported` 样式，显示 `note`。

## 交互

- 页签切换：本地立即高亮，再请求 `?page=`；失败回退并提示。
- 导出：把**当前显示的**那份快照（不是重新请求）下载为 UTF-8 JSON，文件名 `dashboard-<pageName>-<yyyyMMdd-HHmmss>.json`。
- 全屏：`document.documentElement.requestFullscreen()` / 退出。
- 键盘：`←` `→` 切页；`F` 全屏；`Esc` 退出全屏。
- 记住上次页签（localStorage），但服务端页目录变化后要校验存在。

## 自测要求

1. `python docs/contract/serve.py` 起本地服务（默认 127.0.0.1:8842）。
2. 用浏览器打开：桌面 1600×900、1280×720 各截一张；另截一张 800×1000（窄屏堆叠）。
3. 验证：无 console 错误；页签切换后卡片变化（serve.py 可对 `page=p2` 返回第二页数据——sample 里两张页的卡片已混合，请按 `page` 过滤 `cards[].id` 前缀 `p1-` / `p2-`）；导出按钮下载文件；离线状态（停掉 serve.py）显示离线但保留画面。
4. 截图存 `docs/contract/screenshots/`，并在完成后报告：文件清单、截图路径、已知取舍。

# DashboardWeb

在副屏或平板上打开浏览器，就能看你游戏里配好的仪表盘：不用切回游戏、不用一直开着仪表盘窗口，也不用在网页里重新选物品和统计区间。

## 中文

### 这是什么

游戏里的仪表盘（`P` 打开的「分析面板」）已经保存了你的页签、图表和统计项。本 MOD 读取这些数据，通过只在本机运行的只读网页服务展示出来：

- 网页按原版仪表盘的位置和长宽排列图表，配色、数值缩写与游戏一致；
- 卡片字段按原版模板显示：16 格为生产/消耗 + 参考，32 格增加进出口储存区、仓储数量、垃圾数量，40 格再增加进出口速率；只有原版带历史图的卡片才显示柱图，柱图上下分轴并保留完整 60 个时段；
- 字号、图标和间距随游戏画布等比换算；在游戏设置中调整「UI 布局高度」后，网页画布大小、留白和卡片比例会同步变化；
- 电力统计显示发电/耗电结构环图与明细，研究统计显示剩余时间、上传速率和研究历史曲线；
- 第 3 页完整覆盖：仓储细则五行、研究三档、电力四档（含三态供电环）、戴森球四档（含 60 列历史柱、层环示意图、供电率圆环与 9 行明细）；
- 第 4 页资源统计三档：1×1 文本列表、2×2 横条（含油/气/海洋底栏）、3×4 点阵图（单星系）或柱状图（全星系组数超限时）；支持当前储量/正在采集/尚未采集三种模式；
- 支持 `displayTypeParams`：研究版面、电力图表/版面、戴森球监控对象与速率模式、资源模式都按游戏内实际选择显示；
- 页签独立切换：网页跟游戏内的页签无关，你可以继续在游戏里看别的页；
- 关闭游戏内仪表盘后，网页仍然显示；
- 「导出本页 JSON」可保存当前画面的原始数据，方便自己做看板或 OBS 叠层。

不修改游戏、不改存档、不写统计配置；只读。

### 快速开始

1. 装好 MOD 后启动游戏并进入存档（服务默认已开启，只监听本机）。
2. 在副屏浏览器打开 `http://127.0.0.1:18440/`。
3. 页面顶部页签对应你游戏里的仪表盘页；点一下即可切换。
4. 如果打不开，看 `BepInEx\LogOutput.log` 里是否有 `DashboardWeb: listening on ...`，以及 `BepInEx\config\TTenYX.DashboardWeb.cfg` 的 `Enabled` 是否为 `true`。

界面示意（用真实存档快照渲染，非游戏内截图）：`docs/screenshots/web-p1-1600x900.png`、`docs/screenshots/web-p2-2560x1440.png`。

如果日志里没有这一行，先看同目录的 `BepInEx\config\TTenYX.DashboardWeb.cfg` 是否存在、`Enabled` 是否为 `true`。

### 平板（局域网）访问

默认只监听本机，平板打不开是正常的。要允许平板访问：

1. 在 `TTenYX.DashboardWeb.cfg` 里把 `ListenAddress` 改成 `0.0.0.0`（或你的内网 IP），保存后重启游戏；
2. 首次启动会自动生成访问令牌，日志里会打印 `LAN token: ...`，也可在 `BepInEx\config\DashboardWeb.lan-token.txt` 查看；
3. 在平板打开 `http://<电脑内网IP>:18440/?token=<令牌>`。

- 只建议在可信家庭网络使用；不要做端口映射或开放公网。
- 换电脑/换网络后若打不开，先确认防火墙是否放行该端口，以及电脑与平板是否在同一网段。

### 配置项

`BepInEx\config\TTenYX.DashboardWeb.cfg`：

| 节 / 键 | 默认 | 说明 |
|---|---|---|
| `Server/Enabled` | `true` | 是否启用网页服务（改后重启生效） |
| `Server/Port` | `18440` | 监听端口 |
| `Server/ListenAddress` | `127.0.0.1` | 绑定地址；局域网需改为 `0.0.0.0` 或内网 IP |
| `Server/AccessToken` | 空 | 非本机访问令牌；留空自动生成并写入配置文件 |
| `Server/RefreshMs` | `600` | 有浏览器在看时，游戏侧采样间隔（毫秒） |
| `Server/IncludeHistory` | `true` | 是否附带历史柱数据 |
| `Server/HistoryRefreshMs` | `3000` | 历史柱采样间隔（毫秒） |
| `Server/ReferenceRefreshMs` | `30000` | 参考速率批次结束后的最小间隔（毫秒）；越大越省 CPU |

### 资源占用

- 没有浏览器在看时，不构建页面快照，也不排队参考速率批次。
- 浏览器标签页隐藏或最小化时停止轮询；恢复可见时立即刷新一次。
- 参考速率由原版批次计算；每批结束默认等待 30 秒再排下一批，期间沿用已有参考值。
- 暂停游戏时不重扫历史柱和电力/研究明细；继续游戏后自动恢复。
- 浏览器端复用已有图表节点，只更新变化的文本和柱图路径。

### 支持的图表

第一版覆盖：

按游戏 `ChartPresets` 全量预设清单（12 类 45 个看板预设）取卡片默认/最小/最大格数，卡片尺寸不再写死；预设清单见 `docs/contract/presets.json`。

已按游戏**全部 12 类 45 个看板预设**重绘（原生 SVG 卡片；尺寸取自 prefab / 预设清单）：

- 物品生产（1×1 / 2×1 / 3×2 / 4×1 简略·详细 / 5×2）
- 电力（1×1 / 2×1 / 3×1 / 3×3，含结构环图与明细）
- 研究（1×1 / 2×1 / 3×1，含历史曲线）
- 戴森球（1×1 / 2×1 / 4×3 / 4×5）
- 仓储（1×1 / 2×1）
- 资源（1×1 / 2×2 / 3×4 点阵图，另支持被拉高后的 8×32 / 16×32 / 24×32）
- 物流（1×1 / 1×1 利用率 / 2×1 / 2×1 利用率 / 3×2）
- 行星护盾（1×1 简略 / 1×1 详细 / 2×1 / 2×3 / 3×2）
- 矿脉（1×1 / 1×1 点阵图 / 2×1 / 2×2 位点图）
- 生产设施（1×1 / 2×1 / 3×1）
- 储物仓（1×1 / 2×1 / 3×1 堆叠条）
- 流速器（1×1 / 2×1 / 3×2 流量图）

`singleFractionator` / `singleEjector` / `warning` 在游戏预设清单里没有看板预设（`presets[]` 为空），所以没有对应卡片。

版式取自游戏 UIChart prefab 的 RectTransform 几何与 `Refresh()` 分支。物流、护盾、矿脉、单设备生产/仓储、流速器这几类没有拿真机截图逐张核对，按 prefab+源码重建；装饰性图形（戴森球层环、行星护盾球体、流量图）是近似画法。

### 兼容性

- 仅依赖 BepInEx 5.4.17。
- 与 DashboardOverhaul 兼容：页面重命名、排序、复制页、自定义样式与 1×1/2×1 参考速率版面都能读取；参考速率版面会按「生产 + 参考」显示。
- 与 LiveStreamAssist 等其它开启监听端口的 MOD 默认不冲突（本 MOD 用 18440）。

### 已知限制

- 参考速率由游戏原版的额外统计批次计算；冷读档后需要几秒，网页先显示「计算中 / --」，随后变为有效值。历史柱、电力明细和研究历史也会先显示「正在采集」再补齐。
- 网页是只读视图，不能在网页里改游戏里的图表或统计项。
- 游戏暂停时数据保持不动，参考值会标记为「待刷新」。
- 卡片大小按游戏内的迷你格（例如 152×80）等比缩放；建议副屏使用 1600 宽及以上，窄屏（平板/手机）会自动改为双列或单列堆叠。
- 若画布超出当前窗口，网页保留完整画布并允许滚动，不会为了塞下而缩小或裁掉卡片。
- 第一版用真实存档快照验证了表 1、表 2 总的卡片与历史柱，以及 1600×900、2560×1440、800×1000、390×844 等窗口；第 3、4 页的原生卡片已用真机快照 + 浏览器回放验证，其它类型仍需在对应存档中确认。
- 戴森球 4×5 的层环示意图来自 `layersBufferData`（每层 6 段累积扇区）；若读不到图层数据会退化为「按总进度」的简化环。

## English

Open a browser on a second screen or tablet and see the dashboard you already configured in game — without opening the in-game dashboard window.

### What it does

- Mirrors page tabs, chart names, positions and sizes from the in-game dashboard.
- Uses the game's field layout for each card preset: 16-grid cards show production/consumption and reference, 32-grid add storage counts, and 40-grid add import/export rates. History bars appear only on cards that have them in game, with a shared midline and all 60 time buckets.
- Text, icons and spacing scale with the game's logical UI units. Changing the UI layout height in game settings resizes the web canvas and its margins.
- Power cards show generation/consumption rings and a breakdown; research cards show remaining time, upload speed and a research history curve.
- Uses the same values and KMG number formatting as the game.
- Independent page selection: the web page does not change the in-game page.
- Works while the in-game dashboard is closed.
- "Export page JSON" downloads the raw data for custom dashboards or OBS overlays.
- Read-only: no game or save changes.

### Quick start

1. Start the game with the mod and load a save.
2. Find `DashboardWeb: listening on http://127.0.0.1:18440/` in `BepInEx\LogOutput.log`.
3. Open `http://127.0.0.1:18440/` on your second screen.

### LAN / tablet

Default is loopback only. To allow a tablet: set `ListenAddress` to `0.0.0.0` (or your LAN IP), restart, then open `http://<pc-ip>:18440/?token=<token>` using the auto-generated token from the log or `BepInEx\config\DashboardWeb.lan-token.txt`. Use only on a trusted network.

### Config

`BepInEx\config\TTenYX.DashboardWeb.cfg`: `Enabled`, `Port`, `ListenAddress`, `AccessToken`, `RefreshMs`, `IncludeHistory`, `HistoryRefreshMs`, `ReferenceRefreshMs`.

### Supported charts

Item production (production/consumption, reference rates, import/export, storage counts, history), power (with generation/consumption rings and breakdown), research (with history curve), Dyson sphere, storage, logistics, resources, veins, planetary shield, flow monitor, single-machine production and single storage charts. Other chart kinds keep their slot and show "not supported yet".

### Compatibility

BepInEx 5.4.17 only. Works alongside DashboardOverhaul (renames, ordering, copied pages, custom styles and reference-rate layouts). Default port 18440 avoids LiveStreamAssist's 18080. The listener defaults to loopback; see the Chinese section for LAN/tablet setup.

### Limitations

Reference rates depend on the game's own extra-statistics batches and can take a few seconds; history bars, power breakdown and research history also appear after the first sampling pass. The page is read-only. If the canvas is larger than the window it stays intact and scrolls; it is never shrunk or cropped to fit.

### Resource use

- No page snapshots or reference-rate batches are built while no browser is watching.
- Polling stops while the browser tab is hidden or minimised and resumes immediately when visible.
- After a reference-rate batch, the next one is queued no sooner than `ReferenceRefreshMs` (default 30 seconds); existing values stay visible.
- Pausing the game skips history and power/research detail rescans; they resume when the game resumes.

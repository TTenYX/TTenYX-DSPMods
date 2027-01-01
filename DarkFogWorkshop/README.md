# DarkFogWorkshop 黑雾工坊

用物流塔把**科学矩阵**（糖）自动转化为**黑雾材料**。

需要 **BepInEx 5** · 适配游戏 **0.10.35** · 作者 **TTenYX**

---

## 这个 MOD 解决什么问题

原版拿黑雾材料只有两条路：击杀黑雾后拾取，或者手动用元数据兑换。前者有人不想开黑雾、也有人嫌卡顿；后者无法自动化，手动操作成本高。

装了这个 MOD，**往物流塔里塞矩阵，塔就会持续产出黑雾材料**，完全自动化；还可以用元数据自动补矩阵，彻底免维护。

## 玩法 1：把塔配成黑雾工坊

| 槽位 | 放什么 | 设置 |
|---|---|---|
| **第 1 格** | 六种科学矩阵之一 | 必须选 **本地需求** |
| **第 2 格起** | 一种或多种黑雾材料 | 供应 / 需求随意 |

设置好后，每个能接收下一批产物的材料槽独立生产。原料充足、产线畅通时，3 个材料槽各有一份算力，矩阵消耗也约为单槽的 3 倍。某格满仓只暂停该格，不会拖停其他能生产的材料。

> 另一种启动方式是第 1 格设为「本地仓储」并开启元数据补仓。只设为仓储、没有授权时不会生产；本地供应也不会触发兑换。

站名旁的「生产 2/3」表示当前 3 个材料槽有 2 个可生产。悬停右侧的 `?` 查看预计消耗、各格产量和暂停原因；按住 **Shift** 对照矩阵提供的点数和材料所需的点数，松开返回。两栏独立查价，不是逐行配方。空塔也可悬停查看设置方法。预计值按当前配置、增产和可用槽位计算，不是过去一分钟的实测值。

| 站窗提示 | 原因与处理 |
|---|---|
| 在途已足 | 工坊已为本地和远程运入的货物留位。出现新缺口或订单取消后自动恢复；尚未发出的货物不算空位。 |
| 待腾位 | 下一批整件产物放不下，暂不为这格扣料。例：默认价格下，单格用 1 个无增产的宇宙矩阵可换 60 个能量碎片，需要至少 60 个空位。 |
| 容量不足 | 即使清空这一格也放不下。请调高槽位上限，或换用单颗算力较低的矩阵。 |
| 待设置 | 第 1 格为本地供应。改为本地需求，或改为本地仓储并开启元数据补仓。 |
| 只耗不产 | 已关闭累积，单帧扣掉的矩阵不足以产出一件材料。建议开启「累积零头」。 |

### 可以兑换的材料

| 科学矩阵 | 单价 | 黑雾材料 | 单价 |
|---|---|---|---|
| 电磁矩阵 | 50 | 能量碎片 | 50 |
| 能量矩阵 | 100 | 黑雾矩阵 | 150 |
| 结构矩阵 | 250 | 硅基神经元 | 100 |
| 信息矩阵 | 750 | 负熵奇点 | 100 |
| 引力矩阵 | 1500 | 物质重组器 | 100 |
| 宇宙矩阵 | 3000 | 核心素 | 300 |

单价即算力点数，全部可在配置文件中修改。

## 玩法 2：用元数据自动补矩阵

不想手动补矩阵？让塔自己用元数据兑换：

1. 第 1 格放科学矩阵，槽位设为 **本地仓储**（注意：不是本地需求）。
2. 勾选站名右侧的「**元数据补仓**」，核对矩阵和速率，点「确认开启」。取消或关闭确认框不会扣款。
3. 默认每塔每分钟最多补入 **600 个**矩阵。先给在途矩阵留位，仅补剩余缺口。库存及在途数量已达上限或没有可用元数据时暂停；有缺口且余额足够时恢复，不追扣。补仓暂停不影响使用现有矩阵生产。

- **实际兑换会消耗账号元数据，不可撤销。** 确认框只列出游戏标记为禁止使用元数据且当前账号尚未解锁的成就。实际扣费后，当前存档将无法解锁这些成就；已经解锁的不会被收回。仅勾选、尚未扣费时不会新增限制。无法核对状态时会提示，不会把未知项列为未解锁。
- 即使没设置任何材料、材料全满或产出倍率为 0，补仓仍会独立进行。取消勾选立即停止，重新开启不追扣停用期间的元数据。
- 可与玩法 1 叠加在同一座塔：第 2 格起放材料并设供应，即形成「元数据 → 矩阵 → 黑雾材料」的全自动产线。
- **所有已开启的塔都跟随全局设置的每塔上限，调速无需逐塔重新确认。** 调高上限可能增加所有已开启塔的元数据支出。各塔独立计时，共用账号余额。未授权的塔不会自动开启。
- 只授权当前塔和第 1 格选定的矩阵。清空或更换矩阵、更改本地仓储模式、拆塔重建、读档或切档后需要重新确认。不增加自定义存档数据。

> 小贴士：物流塔槽位的「选择物品」界面里，六种黑雾材料会**直接出现**（原版需要拾取解锁后才显示），可直接选为供应物品。

## 产出速度怎么算

速度均按**每分钟**计，只有三个公式：

```text
每格每分钟算力 = U × Y × 产出倍率
满供时每分钟消耗矩阵数 ≈ 可接收下一批产物的槽数 × 每格每分钟算力 ÷ 矩阵单价
产出 1 个材料所需点数 = X × 该材料单价（最低 1 点，增产另计）
```

| 符号 | 含义 | 配置项 | 默认 |
|---|---|---|---|
| `U` | 基础算力（每分钟） | `MatrixPointPerMinute` | 7200 |
| `Y` | 研究速度倍率（%），自动读取存档 | `UseGameTechSpeed` | 存档值 |
| `X` | 兑换系数 | `ExchangeFactor` | 1 |

默认 `U = 7200`、`Y = 100%` 时，每种材料每分钟产出：

| 能量碎片 | 黑雾矩阵 | 硅基神经元 | 负熵奇点 | 物质重组器 | 核心素 |
|---|---|---|---|---|---|
| 144 | 48 | 72 | 72 | 72 | 24 |

升级游戏里的「**研究速度**」科技会按比例提高 `Y`，产量同比提升（`Y = 1500%` 时就是上表的 15 倍）。

### 增产剂加成

第 1 格的**矩阵喷过增产剂**时，同样的矩阵可以多产出材料，最高 +40%（增产等级 10）。混合不同等级时，按这次实际扣走的各等级矩阵分别计算加成。判断空位时也计入增产。

### 其他规则

- 材料槽位**全部满时不会扣矩阵**，避免浪费。
- 默认开启「累积零头」。只扣完整颗矩阵，扣款前检查本批能否入库。未满一颗的进度和不足一件材料的余款仅在当前游戏会话内保留，重新读档会清空。断料时不预支，换矩阵重置进度，更换材料只重置该槽的余款。
- 关闭累积后逐帧向下取整。单帧不足一颗矩阵时不扣，扣完后不足一件材料时可能只有消耗没有产出。
- 消耗与产出都计入统计面板。

## 配置

首次进游戏后生成 `BepInEx\config\TTenYX.DSP.DarkFogWorkshop.cfg`，**全部数值可改**。

- 安装了 DSPCore 0.3.0+ 时：在游戏内「设置 → 模组设置 → 黑雾工坊」查看并修改全部 22 项（通用 / 科学矩阵算力 / 黑雾材料算力 / 界面 四组，每项带一行简短说明），点原版「应用」后立即生效。
- 不用设置页或没有 DSPCore 时：直接修改 cfg，重启游戏生效；未安装 DSPCore 不影响玩法。

| 常用配置项 | 默认 | 说明 |
|---|---|---|
| `MatrixPointPerMinute` | 7200 | 基础算力 `U`，控制整体快慢 |
| `ExchangeFactor` | 1 | 兑换系数 `X` |
| `OutputSlotLimit` | 6 | 最后参与兑换的格号（2–20）；默认第 2–6 格 |
| `MetadataMatrixPerMinute` | 600 | 每座已开启塔的补仓上限（个/分钟） |
| `VerboseLog` | false | 排查「不产出」时开启逐槽位日志 |

配置文件中另有六种矩阵与六种材料各自的单价。

## 兼容性

- 不修改塔名、不改变塔的耗电功率、不修改游戏原型数据。
- 运输塔扩容类 MOD：未做运行时检测；本 MOD 只读写槽位，理论上兼容，`OutputSlotLimit` 需按扩容后的实际槽位数调整（未实测）。
- OrbitalRing：其共享仓储窗口发生数组越界时兜底放行，不会报错锁死。
- TowerFactory：未做运行时检测；两者都可能改物流塔数据，理论上互不干扰但未实测，遇到冲突请先停用一方。
- 只在物流塔槽位的选物品界面补显黑雾材料，其他界面保持原版。

## 强度说明（偏作弊向）

- 兑换不额外耗电，速率还会乘「研究速度」；点满研究后单塔产量可以远超原版黑雾产线。
- 元数据兑换可以直接把官方元数据余额转成矩阵，相当于绕过黑雾材料的获取门槛。
- 想降低强度：调低 `MatrixPointPerMinute` 或 `MetadataMatrixPerMinute`，调高 `ExchangeFactor`，或关掉元数据补仓。多人存档或平衡向玩法请先和同档玩家确认。

## 安装

1. 安装 **BepInEx 5**（x64）。
2. 把 `DarkFogWorkshop.dll` 放进 `BepInEx\plugins\`。
3. 启动游戏即可；用 r2modman / Thunderstore Mod Manager 安装则无需手动操作。
4. （可选）安装 DSPCore 0.3.0+ 后，可在游戏内「设置 → 模组设置 → 黑雾工坊」查看和修改配置；不安装也能照常使用。

## 更新日志

**1.1.8** — 每格独立算力与累积零头、元数据补仓、整批入库与在途预留、折角浮窗与未解锁成就提示；适配 DSPCore 0.3.0。

**1.1.3** — 重写说明文档，重点改为玩法与使用方式；精简更新日志。

**1.1.0** — 新增元数据自动兑换矩阵、选物品界面显示黑雾材料；兼容 OrbitalRing；修复矩阵未写入物流塔。

**1.0.1** — 修正依赖声明。

**1.0.0** — 首个发布版。

---

## English

**DarkFogWorkshop** turns a logistics station into a workshop that converts **science matrices** into **Dark Fog materials** automatically.

**Production:** put a science matrix in **slot 1** and set it to **Local Demand**. Select Dark Fog materials in **slots 2+**. Each eligible output slot gets its own budget. Hover **`?`** for setup, status and estimated rates under steady supply. Hold **Shift** for two independent price lists, not paired recipes. `OutputSlotLimit` is the last included slot number (default 6: slots 2–6).

**Space:** incoming shipments reserve space in both input and output slots. Pending exports do not create space. A slot that cannot fit the next batch of whole items waits without using matrices. Other eligible slots continue. If even an empty slot is too small, increase its limit or choose a lower-value matrix. At default prices, one unproliferated Universe Matrix needs 60 spaces when producing Energy Shards alone.

**Metadata refill:** set slot 1 to **Local Storage**, check **Metadata refill** and confirm. The global rate (default 600 matrices/min per station) applies to all enabled stations without asking again. Raising it can increase spending at every enabled station. Refill continues even without materials, with all outputs full, or at zero production speed. It pauses when stock and incoming shipments cover the limit or no metadata is available. Production can still use existing stock. Uncheck to stop immediately. There is no catch-up charge. Clearing or changing the matrix, leaving Local Storage, rebuilding the station or loading a save requires fresh authorization. No custom save data is added.

**Spending account metadata is irreversible.** The confirmation lists only achievements that are still locked and disallow metadata use. Spending prevents unlocking them in this save, but does not revoke unlocked achievements. Enabling refill without spending does not add restrictions. Unknown states are flagged, not counted as locked.

**Rates:** per-slot points/min = `U × Y × SpeedMultiplier`. Item cost = `X × base points`, minimum 1. `U` defaults to 7200 (`MatrixPointPerMinute`), `Y` follows **Research Speed**, and `X` defaults to 1 (`ExchangeFactor`). By default, fractional matrix progress and paid slot credit carry over only within the current session. Reloading clears them. Empty inputs earn no credit. Turning accumulation off rounds down each tick and may waste input. Change settings in `BepInEx\config\TTenYX.DSP.DarkFogWorkshop.cfg`. With optional DSPCore 0.3.0+, all 22 options are also available in **Settings → Mod Settings → Dark Fog Workshop** and take effect on Apply.

Proliferated matrices in slot 1 yield more output (up to +40%). Mixed batches use the actual levels consumed. The mod does not rename stations, change power usage, or modify game prototype data.

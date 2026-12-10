# 图标导出归档（icons-export）

- **生成时间**：2026-12-10 20:32（TEST 档，游戏 0.10.35.29659）
- **生成工具**：IconFix 1.0.1 导出工具（DLL build `deb47760`），落地星球后 F10 手动 ×2 + AutoDumpOnLoad 自动 ×1，三轮结果一致
- **规模**：706 行 / PNG 706 张（全部有贴图）/ 目录约 12 MB
- **剔除说明**：MOD 注册的残缺信号 301-306（黑雾系列，游戏数据无 IconTag/贴图）已按 2026-12-10 决定从表中删除；导出工具已改为自动跳过此类条目（无 IconTag 且无 IconPath 的信号），日志报「跳过无数据信号 N」。

## 文件

| 文件 | 说明 |
|---|---|
| `icons.tsv` | 全列机器可读（11 列，UTF-8 BOM，制表符分隔） |
| `icons.md` | 人读版总表（组 / ID / 显示名 / 两种码 / PNG 相对路径） |
| `png/` | 706 张图标 PNG（按导出时的 Sprite 原尺寸） |

## 列说明（tsv）

组别 · ID · 统一ID · SID · 英文名（原型原始字符串） · 显示名（游戏本地化后） · 纯图标码 · 带名称码 · 贴图尺寸 · PNG文件 · 备注

- **统一ID**：`SignalProtoSet.SignalId` 的统一信号 ID 空间——signal/item 原值、vein+12000、recipe+20000、tech+40000；`IconTag(统一ID)` 即游戏同款取码路径。
- **组别**：signal / vein / item / building / recipe / tech；building = 物品表 GridIndex 2xxx（选取器「建筑」页）。

## 备注语义（154 行空码均有解释）

| 备注 | 行数 | 含义 |
|---|---|---|
| `游戏数据无 IconTag` | 154 | 普通配方 148（图标=主产品图标，游戏只给 14 个替代配方定义了专属 r 前缀码）+ 隐藏原型科技 3301-3306 |

## 再生成

TEST 档读档落到星球后按 F10（cfg：`Export/Hotkey`，可改）；或保持 `Export/AutoDumpOnLoad=true`，读档 5 秒后自动导出。输出目录：`BepInEx/plugins/IconFix-Icons/`（每次导出清空重写）。

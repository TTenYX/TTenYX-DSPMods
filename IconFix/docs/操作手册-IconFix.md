# IconFix 操作手册

## §0 一页速查

```bash
cd 'X:/戴森球计划/【MOD】修改仓库/1.我的MOD'
# 构建（0 警告 0 错误）
dotnet build IconFix/IconFix.csproj -c Release
# 部署 TEST 档（dsp-tools 统一入口；游戏运行时退出码 3，不写文件）
python 'X:/戴森球计划/【MOD】修改仓库/9.准则与参考/dsp-tools/deploy.py' --mod IconFix --profile TEST
# 游戏内自测：部署 IconFix.SelfTest.dll + 写 RUN_TESTS 标记 → 启动 TEST → 读报告
#   标记目录: profiles/TEST/BepInEx/plugins/IconFix.SelfTest/
#   报告文件: 同目录 selftest.log（SUMMARY PASS=N FAIL=0）
# 发布自检（四处版本一致、包结构、包内 DLL = 构建 DLL）
python 'X:/戴森球计划/【MOD】修改仓库/9.准则与参考/dsp-tools/release_check.py' --mod IconFix --api
# 打包（zip 五件套：DLL manifest icon README CHANGELOG）
# 发布：tcli publish --file dist/<包>.zip --config-path thunderstore.toml --token <token>
```

- 通用取证：`9.准则与参考/dsp-tools/`（probe/log/gate/deploy/release_check）。
- 部署与发布完整规程：`9.准则与参考/MOD-BUILD.md`、`1.我的MOD/thunderstore发布流程/MOD发布流程.md`。

## §1 资产地图

| 文件 | 职责 |
|---|---|
| `src/IconFixPlugin.cs` | 入口、配置（IncludeNameWhenPick / ShiftClickInsertName / ShiftClickUpgradeIconInText / DebugLog）、`IconFixState.ApplyShift/EffectiveIncludeName`、文案 |
| `src/IconPickerPatches.cs` | Harmony 注册：3 个插入点 prefix 重写 + `OnTextTriggerClick` postfix ×3 + `UISignalTagPicker._OnCreate` 注入 |
| `src/IconTextUpgrader.cs` | 文本框内原地补名：`UpgradeAtCaret` 纯算法 + 三个 Handle（普通/富文本/标记落盘） |
| `src/PickerToggleUI.cs` | 勾选框 UI：克隆 displayUnlockBtn、`FixLabelRect` 左缘锚、点击切换 + cfg 落盘 |
| `src/IconHoverEnabler.cs` | 周期扫描 `TextEventTrigger`，开 enableIconHover + 直订 onTriggerClick 兜底 |
| `tools/deploy.ps1` | 旧版部署脚本（等游戏退出 → 备份 → 部署 → 校验）；日常优先 dsp-tools/deploy.py |
| `tools/make_icon.py` | 256×256 图标生成（蓝图风格 v2） |
| `media/1.0.0/` | 三个视频版本、双比例封面、标题简介文本 |
| `../.work` 同级自测工程 | `X:\...\【MOD】修改仓库\.work\iconfix-selftest\`（自测插件，不随 MOD 发布） |

## §2 判定映射（什么算过）

| 检查 | 通过标准 |
|---|---|
| 构建 | 0 警告 0 错误 |
| 部署 | 部署 DLL 与构建产物逐字节一致（用 `cmp`，勿用 sha256sum 字符串比对——反斜杠路径会加转义前缀误判） |
| 游戏内自测 | `selftest.log` SUMMARY FAIL=0（当前基线 28 项：补丁挂载 7、名称码格式 8、默认值 2、Shift 3、原地补名 8、勾选框注入+标签 2、hover 开关 1） |
| 发布 | `release_check.py --api` 全绿 + 版本四处一致 + 用户确认过图标与版本号 |
| 换配音 | `mod-demo-video` skill 的 check_video `--compare`：视频流哈希/包时间一致、解码 PCM 不同 |

## §3 坑清单（本项目实证）

1. **`TextTriggerBounds.index/iconId` 恒 0**：游戏给回调的定位数据不可信。文本内图标定位一律用 `InputField.caretPosition`（PointerDown 已更新），算法见 `IconTextUpgrader.UpgradeAtCaret`。
2. **`TextEventTrigger.enableIconHover` 默认 false 且无代码开启**：不开它，文本内图标点击事件整条链不触发（原版 Ctrl+查看详情同样受害）。`IconHoverEnabler` 每秒扫描兜底。
3. **onTriggerClick 订阅链有断点**：游戏只订在 UIInputField / UISmartInputField / UIMarkerDesc 三种包装，包装类内部仍可能不触发；MOD 直订 `Text.onTriggerClick` 兜底，与游戏订阅并行，同帧门控防双执行。
4. **克隆 Text 的右缘锚陷阱**：原版按钮文本是右缘锚+160 宽，改左对齐会从按钮外起排压住勾选框。`FixLabelRect` 统一改左缘锚、固定起点（checkbox 20 + 间隙 4）。
5. **带名称码不含纯码子串**（`\meik-;` 无 `\meik;`）：字符串替换天然防误配，重复点击安全。
6. **manifest description ≤256 字符**：Thunderstore 硬限制，中文也计数；首版发布被拒过一次。
7. **cfg 旧值不会被新默认覆盖**：改代码默认值后，须删旧 cfg 或告知用户手动改（R2 时删过一次；此后保留用户值）。
8. **游戏运行中锁 DLL**：部署用 dsp-tools/deploy.py（退出码 3 = 游戏在跑）或旧 tools/deploy.ps1（会等待）。
9. **自动 popup 截图不可靠**：选取器被「点击外部关闭」逻辑关掉；UI 视觉确认靠人工。
10. **换声验收**：视频流哈希 + 逐包 PTS/DTS 一致 + 解码 PCM 不同，三者同时成立才算换轨成功（`mod-demo-video` skill 的 check_video `--compare`）。
11. **CHANGELOG 版本行格式**：`dsp-tools/release_check.py` 用 `^##\s+v?<版本>` 提取版本号，必须写成二级标题 `## v1.0.0 (DSP-0.10.35)`；四级标题 `####` 会提取为 None 并报版本不一致。
12. **构建产物会被清理**：`bin/` 不入 git，发布自检前先 `dotnet build -c Release`；`release_check` 会在 DLL 缺失时报 PROBLEM（这是预期保护，不是误报）。

## §4 状态快照（2026-12-04）

- 1.0.0 已发布（Thunderstore + GitHub Release），TEST 档部署与构建一致。
- 视频三版 + 双比例封面已归档 `media/1.0.0/`；`mod-demo-video` skill 已沉淀流程。
- 遗留见 [准则与待办.md](准则与待办.md)。

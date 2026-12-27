# DarkFogTarget 0.1.0 验收记录与待办

## 2026-12-27 · 发布候选 6f81893b（隔离发布 worktree）

| 项目 | 结果 |
|---|---|
| 来源 | `origin/main` 的 `3a54ebe` 建隔离 worktree，只放入 `DarkFogTarget`；未夹带其他 MOD |
| 构建 | Release 0 警告、0 错误；`build=6f81893b` |
| 离线检查 | 36 项通过，0 项失败 |
| 隔离实机 | 通过：请求 `001c223ecccc436eacc83c4deac86821`，PID 71132，7/7 断言，4 张 1600×900 整屏截图；存档清单 1603 项前后一致，配置未变，探针已清理 |
| 发布包 | `dist/DarkFogTarget-0.1.0.zip`；`release_check --api` 通过；包名与 0.1.0 版本 API 均为 404（首发） |
| 状态 | 已发布：用户确认目标版本 0.1.0 与当前图标；已推送 GitHub main 并发布 Thunderstore；未创建 GitHub Release |

```text
ZIP SHA-256  6aa4a710e5d762a05d400c67d633b1dd942af0da80ef224504497ee62b247f39
DLL SHA-256  e43ada3d6301ed3ce1f165b8246f2653e605be0a3cb36e927ab167d24c754f70
```

## 发布结果（2026-12-27）

- GitHub：发布提交 `2d5705948ecc0a0a55ef65c876342b8db43ab5b1` 已推送到 `TTenYX/TTenYX-DSPMods` 的 `main`；`release_scope_evidence` 通过，25 个改动路径全部属于 `DarkFogTarget`。
- Thunderstore：`tcli publish` 返回 `Successfully published TTenYX-DarkFogTarget`；版本页与版本列表页 200，直链 200。
- 线上下载件：ZIP `6aa4a710e5d762a05d400c67d633b1dd942af0da80ef224504497ee62b247f39`、DLL `e43ada3d6301ed3ce1f165b8246f2653e605be0a3cb36e927ab167d24c754f70`，与本地候选逐字节一致。
- 发布台账已追加；未创建 GitHub Release，也未将候选包重新导入本地 TEST（TEST 仍是 `cb518439`）。

## 2026-12-27 · 本地测试构建 cb518439

| 项目 | 结果 |
|---|---|
| 游戏基线 | 0.10.35.29659，使用实装程序集 |
| 命名 | 由 HiveTarget 改为 DarkFogTarget；包 `TTenYX-DarkFogTarget`、GUID `com.ttenyx.darkfogtarget`、DLL `DarkFogTarget.dll`；目录、图标、README、测试和脚本同步更新 |
| 插件、离线检查程序、独立探针 | Release 构建均为 0 警告、0 错误 |
| 离线检查 | 36 项通过，0 项失败；含 4,096 组随机仇恨表与原版稳定排序加固定资格集合的对照 |
| 选择边界 | 同值顺序、末槽、失效设施、气态星球、异星系和本地兜底、无候选、满条未出兵、集结中变化；核心 builder state 0/1/2 隐藏、state 3 恢复、缺失 builder ID 隐藏 |
| 来袭边界 | 重读现有命令、命令去重、多目的地、仇恨变化、索引复用、撤退和结束清理 |
| 静态检查 | 版本字面量一致；主线程扫描 4 个源文件，无后台 UI 命中。ZIP 内 DLL 与受测构建逐字节一致 |
| 自动导入/迁移 | 06:46:34 首次迁移成功；06:53:40 换行规范化后重新打包覆盖并记录 `AUTO-DEPLOY OK`（最终 ZIP `ef4ae06c…`）。旧 `TTenYX-HiveTarget` 条目、cache、插件目录已备份并移除；TEST 的 `TTenYX-DarkFogTarget` 0.1.0 已启用，三方逐文件 SHA-256 一致 |
| 隔离实机 | 通过：请求 `59cba674dfda4ca0979144ab44c16d46`，独立副本 low-mic，7/7 断言，构建 `cb518439`；4 张 1600×900 整屏截图；受保护存档清单 1603 项未变、配置未变、探针已清理 |
| TEST 启动验收 | 12:27:48 TEST 启动，`LogOutput.log` 已加载 `DarkFogTarget 0.1.0`、`build=cb518439`；未见 `DarkFogTarget UI fallback` 或异常。13:29 退出前 `Hive monitor row attached` 未出现，本次未绘制到太空巢穴行；行级 UI 由隔离实机覆盖 |

```text
ZIP SHA-256  ef4ae06ceceb4dd23712582a8a5fa8fe3af31228511d588f3b22be40ff100af7
DLL SHA-256  f5763de47f37aed37ab976c4ac63a65914c4a24194e8b0ae4be8efcd55141ed6
```

## 改名迁移

- 部署包：`TTenYX-DarkFogTarget` 0.1.0；ZIP 为 `dist/DarkFogTarget-0.1.0.zip`。
- 旧包 `TTenYX-HiveTarget` 的 `mods.yml` 条目、`cache/TTenYX-HiveTarget/0.1.0` 和 `profiles/TEST/BepInEx/plugins/TTenYX-HiveTarget` 已从 TEST 移除；旧目录不再存在。
- 迁移备份：`profiles/TEST/_backups/TTenYX-DarkFogTarget/TTenYX-DarkFogTarget.bak-1798325194128605800.zip`（11 项，含 `mods.yml` 和旧 cache/插件文件）。旧 `_backups/TTenYX-HiveTarget` 保留历史备份。
- `mods.yml` 仍为 60 条；只有 `TTenYX-HiveTarget` 被替换为 `TTenYX-DarkFogTarget`，其余 59 条不变。
- 首次迁移在备份阶段因旧 cache 是嵌套目录而失败，未写入任何文件；修正备份逻辑后重试成功。

## 隔离实机证据（cb518439）

- 报告：`tests/Live/out/59cba674dfda4ca0979144ab44c16d46/selftest.log`，`outcome=PASS`、`SUMMARY PASS=7 FAIL=0`、`main_build=cb518439`、`main_sha256=f5763de47f37aed37ab976c4ac63a65914c4a24194e8b0ae4be8efcd55141ed6`。
- 进程：隔离副本 `X:\DarkFogTarget-Isolated\59cba674dfda4ca0979144ab44c16d46`，PID 62924，自然退出码 0；`configs_unchanged=true`、`private_plugins_removed=true`。
- 存档：受保护存档清单 1603 项前后一致，`changed_files=[]`；`selftest_round` 返回 `ok=true`，`ui_shot_check` 返回 4/4 张可用整屏截图。
- 截图：`forecast-zh.png`、`forecast-en.png`、`incoming-zh.png`、`incoming-en.png`（均为 1600×900）。
- 首次复跑请求 `a1bf506f625c4d1283408c9f2321283b` 的 7 项断言本身 PASS，但完成行写进 `Player.log`、未进 `LogOutput.log`，被验证门禁误判 BLOCKED；修正 `run_isolated.py` 后，请求 `59cba674dfda4ca0979144ab44c16d46` 通过。另一请求 `fba0dd7421ae44418370d6d6e66c132f` 因另一会话的 `BpToolOpt` 隔离 DSPGAME 正在运行而未启动，未触碰该进程。

## TEST 启动记录（12:27:48）

- DSPGAME PID 40048，使用 `profiles/TEST`；`LogOutput.log` 第 72–73 行：`Loading [DarkFogTarget 0.1.0]`、`DarkFogTarget 0.1.0 ready; build=cb518439`。
- 日志中未见 `DarkFogTarget UI fallback`、`DarkFogTarget` 异常或崩溃；旧 `TTenYX-HiveTarget` 的条目和目录仍不存在。
- 13:29 游戏退出前 `Hive monitor row attached` 仍未出现：该行只在黑雾监控面板第一次成功绘制太空巢穴行时写入。本次 TEST 启动没有绘制到太空巢穴行，不能据此声称 TEST 中的目标文字已目视验收。

## 历史构建（旧名 HiveTarget）

- `3d2bfbd2`：核心 builder 状态修复版，DLL `f24ca66259eae44ac5d667aaa6a862ca8493dcdb9e987113f0d68358296eca35`，ZIP `5b575ec3c37604f121a5797c32544063921e5a80541ba2e10275d536fe880c6d`，隔离实机请求 `74d96dab95a44cb683484032e04f1b4a`，7/7 通过。
- `27ff6bc3`：首版本地测试构建，DLL `f70521afa514a88d8c728741050db2bfa41116e698fe712e6085fea43c420df9`，ZIP `e5fc39aaa0695f12cd451d0cf4e41e8c7dfb15157cbd08ec0b72d06efdcaaf15`，31 项离线检查通过。

## 待验收

1. 在 TEST 中打开「太空黑雾巢穴」监控面板，确认 `Hive monitor row attached` 日志出现并核对「预计/来袭」文字；若出现 `DarkFogTarget UI fallback`，保留该行和异常栈。
2. 打开 R2 后核对新包名、图标和版本，并确认停用、启用往返。未执行此项时只记录磁盘状态。
3. 多巢穴、远程星系、长星名、悬停及滚动时的排版尚未实机覆盖；隔离实机只覆盖单座巢穴中英文「预计」转「来袭」。

## 2026-12-27 · 用户反馈与默认实机流程

- 用户确认本次实机“窗口比较小，自动快速载入存档测试并退出一气呵成，效果很好”，并要求以后需要启动游戏实测时默认沿用。
- 已沉淀到 `9.准则与参考/MOD-SELFTEST.md §13`、`windows-game-live-test-harness`、`dsp-mod-process`、`dsp-mod-dev` 和两级 `AGENTS.md`；操作细节见本目录 [操作手册-DarkFogTarget.md](操作手册-DarkFogTarget.md)。
- 准确口径：本次是新建内存战斗世界并自动退出，不是读旧档；需要验证固定档直载/存档往返时另走固定档流程。

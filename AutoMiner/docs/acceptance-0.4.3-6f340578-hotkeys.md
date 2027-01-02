# AutoMiner 0.4.3 验收：停用 DSPCore 后的快捷键

## TEST 实装与故障原因

- TEST 已启用 `TTenYX-AutoMiner 0.4.3`（构建 `6f340578`）。[完整包](../dist/AutoMiner-0.4.3-dev-uipolish-6f340578.zip)、R2 缓存与 TEST 插件目录的六个文件逐项 SHA-256 一致，无需重复覆盖安装。R2 界面停用／启用往返未操作。
- TEST 中 DSPCore 为 `enabled: false`，主插件和预加载器均为 `.dll.old`。递归检查 `plugins`、`patchers` 和 `core`，未发现可加载的 DSPCore DLL。上一次 TEST 启动早于停用，旧日志不作为停用后的实机证据。
- `[Keys]` 下 `Place = None` 早已有记录，是自动铺设不触发的确定原因。经用户确认，2026-12-31 22:40:28 仅把 `Place` 恢复为 `Q + LeftAlt`；另外两项及其余配置字节不变。`mods.yml` 未写入。[回执](../dist/auto-deploy.log#L8)记录配置备份及修改前后的哈希。
- ZIP SHA-256：`43e53a32ef6eb28a08b721257f8afadf5443c765d34f4aec5ec1c58ed2418f75`；主 DLL SHA-256：`f6205c4d9c6ae52a5628f5224b863cc59f9204a1b81984be3feee5bd9b60b4ae`。未升版、未上传。

## 验证方法

- 离线用实装游戏程序集跑过 24,771 项检查，部署工具另有 24 项单测通过。Mono 独立宿主能初始化私有原版建造校验器，未执行 Unity 场景。
- 隔离探针在私有内存沙盒用帧级键盘样本驱动真实 `LateUpdate`。焦点和光标命中由夹具提供，不发送桌面按键。检查面板可见性、矿机预建或实体、油站角度及所属油井，不把调用处理函数或日志出现当成通过。
- 铺设夹具用 4 个矿点的默认小矿机门槛，关闭拆旧、自动补料与补电；使用真实地图矿簇与原版建造校验。TEST 仍保留小矿机最低 11 点及原有拆旧设置。

## 首轮探针校正

- [首轮报告](../tests/Live/out/228e06a3db0b40d095eab939bbf6e3a2/selftest.log#L33-L57)保留 `50 PASS / 4 FAIL`：面板开关和录键已通过，`Alt+R` 进入旋转处理但未通过输入上下文校验，不能据此判定旋转已生效。
- 原探针注入了世界目标，但仍读取桌面指针的 UI 命中及物理左／右键；修正后只在探针中把这一组输入统一模拟为未点击、光标在世界地表，继续走 MOD 的真实地图、工具、弹窗与输入框等门控。
- 原版回收预建时会清空传入的参数数组；探针误把白模和后续实体共用一份数组，导致后续实体不再绑定该油井。改为分别创建参数数组，再以同井、同位置和朝向为断言。正式 DLL 未改。

## 复验结果

请求 `32ecdf60069a4a288bdff89dc569e76c`：[逐项报告](../tests/Live/out/32ecdf60069a4a288bdff89dc569e76c/selftest.log#L33-L55)、[运行回执](../tests/Live/out/32ecdf60069a4a288bdff89dc569e76c/run-info.json)。32 条原有回归与 22 条快捷键断言均通过，`SUMMARY PASS=54 FAIL=0`。隔离进程自然退出（退出码 0），受保护存档 1,611 项前后一致、配置未变、临时探针已清理。`autominer_live_evidence` 与 `selftest_report` 已按主 DLL 哈希及构建戳复核。

| 快捷键 | 验收结果 |
|---|---|
| `Ctrl+Q` | 左 Ctrl 打开可见面板，右 Ctrl 关闭；长按不重复切换，置顶不关闭。 |
| `Alt+Q` | 手持小矿机对准真实矿簇，开始原版校验和搜索；本用例在目标簇排入 5 台、覆盖 6 点。未绑定时同组合键不触发。 |
| `Alt+R` | 空手从普通视图旋转未接线白模和已建萃取站，各 90°；油井与位置不变。裸 `R` 不触发。 |
| 改绑 | 拒绝与现有 `Alt+R` 重复的绑定；新键在松开后提交并立即生效，旧键停止。仅修改沙盒内存，原配置未改。 |

本轮验证的是无 DSPCore 的单 MOD 输入处理及实际游戏动作，不等同于硬件键鼠、TEST 全部 MOD 并装或 R2 界面停启验证。BpToolOpt 的手植旋转也可用 `Alt+R`，未做同装同场景冲突复验。大矿机／油站的 `Alt+Q`、已供料绿模的 `Alt+R` 不是本轮独立按键用例。

### R2 路径和回退

- 缓存：`C:/Users/Administrator/AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/cache/TTenYX-AutoMiner/0.4.3`。
- TEST 插件：`C:/Users/Administrator/AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles/TEST/BepInEx/plugins/TTenYX-AutoMiner`。
- 若要撤销本轮键位，退出游戏后只把 TEST 的 `Keys/Place` 改回 `None`；若期间又修改了其他配置，不回滚整份配置。

# 测试矩阵与证据索引（0.1.0）

> 只写“哪一层能证明什么、怎么复跑、当前缺口”。具体断言文本见各报告。

## 1. 分层

| 层 | 手段 | 本次数量 | 能证明 | 不能证明 |
|---|---|---|---|---|
| L0 | 纯逻辑断言 `tests/Checks` | 40 + 3 布局 | 连接计划、事务/回滚、提交门、配置、面板布局算术 | 游戏内绑定状态 |
| L1 | 实装程序集夹具 `tests/NativeChecks` | 18 | 29151 原生 API 语义、序列化、派生字段可写性 | Harmony 补丁后的真实调用链、UI |
| L2 | 游戏内自测插件（隔离副本） | 37 项 / 19 项真机 | 真实建造、按钮、弹窗、货流、筛选、回滚、带变量、存档重载 | 真实档/其他模组组合 |
| L3 | TEST 档自测（普通启动） | 18 项；含装配机货流 21 项；含存档 19/22 项（29642/装配机复验） | 真实 profile、真实存档目录、退出档抑制、测试档清理 | 玩家手感与长期游玩 |
| L4 | 玩家手动 | 通过（2026-12-04） | 位置、悬停、点击、确认、反向运输、复原 | 全设备矩阵、极端布局 |

## 2. 真机断言标签（当前通过）

`NATIVE_BUILD`、`NATIVE_FORWARD_FLOW`、`UI_CANCEL_UNCHANGED`、`UI_REVERSED`、`REVERSE_BATCH_1`、`REVERSE_BATCH_2_FILTER`、`UI_TWO_REVERSALS_RESTORE`、`RESTORED_FORWARD_FLOW`、`DEFAULT_WAIT_CANCEL`、`LIVE_ROLLBACK_AFTER_DISCARD`、`LIVE_DISCARD_COMMIT`、`LIVE_DISCARD_REVERSED_FLOW`、`BELT_NATIVE_FIXTURE`、`BELT_BOX_TO_BELT_1/2`、`BELT_BELT_TO_BOX_1/2`、`BELT_TWO_REVERSALS`、`PRIVATE_SAVE_RELOAD_FLOW`。

原生夹具另覆盖：分拣器等级/堆叠拒绝、跨桶索引、供电成员、序列化往返、装配机端点选择、特殊端点拒绝、蓝图数据不变式等（见 `tests/NativeChecks` 源码）。

## 3. 复跑命令

```bash
# L0 + L1 + 构建（不启动游戏、不写 TEST）
bash SorterReverser/tools/check.sh

# L2 隔离真机（需先 prepare；产生独立副本与请求号）
python -B SorterReverser/tools/run-isolated-test.py prepare --isolation low-mic
python -B SorterReverser/tools/run-isolated-test.py launch --request <id> --confirm-single-launch --fixture-save --isolation low-mic
python -B SorterReverser/tools/run-isolated-test.py verify-player-build --request <id>

# L3 TEST 档（游戏需先退出；脚本会自己开关一次游戏）
python -B SorterReverser/tools/run-test-profile.py --main-sha256 <已装主插件> --self-sha256 <自测> [--fixture-save]
```

## 4. 证据索引

| 证据 | 文件 |
|---|---|
| 隔离真机 37/19 | `docs/logs/2026-12-03-live-regression-report.log`、`...-pass.log` |
| TEST 档 36/18 | `docs/logs/2026-12-03-test-profile-selftest.log` |
| TEST 档存档重载 37/19 | `docs/logs/2026-12-03-test-profile-fixture-report.log` |
| 装配机货流（29642） | `docs/logs/2026-12-05-assembler-report.log` |
| 按钮标签版 / 亮蓝版 | `docs/logs/2026-12-03-test-profile-tag-button-report.log`、`...-button-color-report.log` |
| 玩家验收 | `docs/acceptance-0.1.0-live-candidate.md` |

## 5. 已知缺口（未覆盖，不得宣称通过）

- 蓝图复制/粘贴后反转状态、卸载 MOD 后读档、存档升级。
- 单线程/多线程对照、不同帧率、暂停/加速。
- 全部等级与堆叠科技、特殊设备（研究站、轨道采集器、物流站）端点。
- 与其他 MOD 的组合（TEST 档多模组只是共存，不是兼容矩阵）。
- 极端布局：贴边、多夹取、斜向带、交叉带。

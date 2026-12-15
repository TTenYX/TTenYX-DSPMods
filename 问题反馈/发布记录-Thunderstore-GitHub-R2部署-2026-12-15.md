# 发布记录：Thunderstore 发布 + GitHub + R2 部署（2026-12-15）

## 0. 口径

- **发布 = 上传到 Thunderstore**（用户可在 r2modman 里在线下载/更新）。
- **部署 / 导入 = 写 r2modman 本地 profile**（cache + plugins + `mods.yml`）。
- 本记录两件事都已做：先发布 Thunderstore，再把同一份包部署到 R2 TEST 档。

## 1. Thunderstore 发布

| MOD | 版本 | 线上页面 |
|---|---|---|
| AutoMiner | 0.4.3 | https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/AutoMiner/ |
| SorterReverser | 1.0.3 | https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/SorterReverser/ |
| ControlPanelPlus | 1.2.1 | https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/ControlPanelPlus/ |
| DarkFogWorkshop | 1.1.5 | https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/DarkFogWorkshop/ |
| SmartWarningIcons | 1.2.2 | https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/SmartWarningIcons/ |
| IconFix | 1.0.2 | https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/IconFix/ |
| BpFieldDragSort | 0.1.2 | https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/BpFieldDragSort/ |
| TextBoost | 0.0.3 | https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/TextBoost/ |

- 工具：`tcli 0.2.4`，`tcli publish --file dist/<包>.zip --token <token>`；8 个全部返回 `Successfully published`。
- 令牌：`thunderstore发布流程/.thunderstore-token`（`auth/validate` 返回 200 OK；不落盘、不回显）。
- **线上回读核验**：`api/experimental/package/TTenYX/<Name>/` 的 `latest.version_number` 均为上表版本；下载线上 zip 与本地 dist 逐字节 SHA-256 全部一致（8/8 PASS）。

### 包 SHA-256（本地 dist = 线上下载）

| MOD | ZIP 字节 | SHA-256 |
|---|---|---|
| AutoMiner | 192,007 | `fc316a724f886d9755c7336466953d6bfe4d578e58acb15333f2b5510bb0a723` |
| SorterReverser | 91,738 | `d5365aa637c802826797c90a514d4968b330055d7dee0cd8118e26e0ebb8f5b2` |
| ControlPanelPlus | 77,232 | `5cb3098b5aa32d9a4758ea97a516f7d8871d1dde96ffffe3be97435b8380a7c4` |
| DarkFogWorkshop | 149,466 | `64e03ad9e9d3b2989aa8cc6b60e76717872b27b68c82f055fc62549e3ecc63ee` |
| SmartWarningIcons | 98,569 | `98098ffeb2af3105a3d27e8e41928609f80fa6eb9635b0eaebff7974f0ec2c51` |
| IconFix | 21,766 | `693a6d1c38279b084f87647e8f4b8fa464f014b36fc432a37d66f417129a2e26` |
| BpFieldDragSort | 24,964 | `4f95791bf4b766d43ecc62e89cefecd76c8b785760a1a86031cb7bbad67fac97` |
| TextBoost | 37,736 | `fb8f711b1f6f6319541d39f60287659d4ed1f5773fc1e5c258790d5af6d8f707` |

包内五件套：DLL / `manifest.json` / `icon.png` / `README.md` / `CHANGELOG.md`；SmartWarningIcons 另含 `assets/*.png`。

## 2. GitHub

| 项目 | 值 |
|---|---|
| 仓库 | `TTenYX/TTenYX-DSPMods` |
| 分支 | `main` |
| 提交链 | `6b2f37c`（代码/包）→ `7bc3507`（发布文档）→ `4a218f7`（DarkFogWorkshop 运行时版本修正）→ `48eb4dd`（加载验证记录）；最终 HEAD 以 `git ls-remote origin refs/heads/main` 为准 |
| 范围 | 8 个 MOD 目录 + 根 `README.md` + `问题反馈/` 报告；未包含其他 WIP 目录与 `bin/obj/dist` |

## 3. R2 TEST 档部署（本地导入）

- 根：`%APPDATA%\r2modmanPlus-local\DysonSphereProgram`
- cache：`cache\TTenYX-<Name>\<version>\` 8 个全部写入。
- profile：`profiles\TEST\BepInEx\plugins\TTenYX-<Name>\` 8 个全部写入；SorterReverser / TextBoost 由 `.old` 停用改为启用。
- `profiles\TEST\mods.yml`：8 条版本正确、`enabled: true`、`onlineSource: false`、`installMode: managed`；DarkFogWorkshop 为新增条目。
- 逐文件核验：ZIP / cache / profile 三方 SHA-256 一致（8/8）。
- 备份：`1.我的MOD/.work/r2-deploy-20261215-140319/`（`mods.yml` + 原插件目录）。
- 部署时 r2modman 与游戏均未运行；部署后未启动 r2modman。

## 4. 检查与实机加载

| 项目 | 结果 |
|---|---|
| 8 个 MOD `-t:Rebuild` | 0 警告 0 错误 |
| AutoMiner 离线检查 | 20549 passed |
| SorterReverser Checks / NativeChecks | 42/43（T00 沙箱 ACL）/ 18 PASS |
| SmartWarningIcons 自测 | SUMMARY PASS |
| TextBoost ABI | PASS=226 FAIL=0 |
| 版本四处一致（release_check） | 8/8 一致 |
| 发布后从 R2 TEST 加载 | AutoMiner 0.4.3 / SorterReverser 1.0.3 / ControlPanelPlus 1.2.1 / DarkFogWorkshop 1.1.5 / SmartWarningIcons 1.2.2 / IconFix 1.0.2 / BpFieldDragSort 0.1.2 / TextBoost 0.0.3 全部版本正确，无我们的补丁异常 |

## 5. 已知限制 / 未做

1. **SorterReverser 1.0.3 的「确认即清空」未做实机点击验证**：离线与原生检查通过，实机自测夹具已同步，但本轮未启动完整自测。
2. **UI 交互项**（TextBoost 设置行、Bp 握把、IconFix 勾选框、ControlPanelPlus 面板、DarkFogWorkshop `?` 提示）只验证加载/钩子，未做真实点击截图。
3. ControlPanelPlus / IconFix / SmartWarningIcons / TextBoost 仍引用 BepInEx 5.4.20，运行时有 `wrong version` 警告（TEST 为 5.4.17），不影响加载。
4. R2 只部署了 TEST 档；其他档位与线上无关。
5. Thunderstore 包已上线，无法撤回版本；后续修正只能发更高版本。

## 6. 术语纠正

上一轮把「发布到 R2」误做成「本地导入 R2」。正确口径：

- **发布** → Thunderstore（本记录第 1 节）。
- **部署 / 导入** → R2 profile（本记录第 3 节）。

## 7. 补充：SorterReverser 1.0.4（2026-12-15）

- **触发**：用户实机截图反馈反转按钮与原版「设置过滤器」按钮存在色差，且悬停方向反了（原版变亮、反转按钮变暗）。
- **修复**：按钮底色改为直接复制原版标签 `Image.color`；悬停改为同色系变亮（×1.12），按下轻微变暗（×0.92）。不再使用手写亮蓝。
- **实机自测**：TEST 档 `run-test-profile.py` **PASS**，`SUMMARY PASS=41 FAIL=0`（live_pass=23），包含新增的 `DEFAULT_DISCARD_WARNING`、`LIVE_DISCARD_COMMIT`、`LIVE_DISCARD_FILTER`、`LIVE_DISCARD_IMMEDIATE`；测试机装配器/传送带全部通过。自测日志：`SorterReverser/artifacts/selftest-20261215-1.0.4.log`。
- **发布**：Thunderstore `TTenYX/SorterReverser/1.0.4` 已上线；线上下载包与本地 dist SHA-256 一致 `112cc68fa55c7ddcc528b14878210e1dd54c5d04338c3468a149db85fee3c38a`（91,904 字节）。
- **部署**：R2 TEST 档 cache/profile 已替换为 1.0.4（五件套逐文件哈希一致），`mods.yml` patch=4。

# 发布记录：Thunderstore 首发（2026-12-20）

## 0. 口径与确认

- 本轮「发布」= 公开到 Thunderstore，r2modman 可在线下载。
- 用户在发布前确认：三个 MOD 统一按 **0.1.0** 发布，并使用展示的三个图标。
- 未做 R2 本地部署；未创建 GitHub tag / Release（本轮未另行授权）。

## 1. Thunderstore

| MOD | 版本 | ZIP 字节 | 包 SHA-256 | DLL SHA-256 | 版本页 |
|---|---|---:|---|---|---|
| BpToolOpt | 0.1.0 | 154,034 | `136fcc82187337c35da24e3c23518a01c8e9448847b435bb9c4e425e02ca3df2` | `484513c3659169c19ed672ffd48b97ff13649a242dc9916cdc1c5958229318bf` | [版本页](https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/BpToolOpt/v/0.1.0/) |
| DashboardWeb | 0.1.0 | 120,838 | `e8c7ce461889c4c9fc14d07daf7ce1cecf746bf2112b2d2e5047ec8cddb9fdf3` | `a02ee28fb3b8d97e55be921b958f3b4eb730ccbba067ebb5cbf1255a878d61eb` | [版本页](https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/DashboardWeb/v/0.1.0/) |
| ItemExchanger | 0.1.0 | 83,885 | `d3f13e1a18c8c526a4121e1a4b2927071baf15f038b5b18a5d3077df48c4149f` | `28a52f8a5fd0f8ef25f858154da8f06dc1a72e8d935a51382f882cc25ae2d2a6` | [版本页](https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/ItemExchanger/v/0.1.0/) |

- 工具：`tcli 0.2.4`；`tcli publish --file dist/TTenYX-<Name>-0.1.0.zip --config-path thunderstore.toml --token <token>`。
- 三次都返回 `Successfully published TTenYX-<Name>`；token 不回显、不入库。
- 发布后从 Thunderstore 直链重新下载：三个下载均 HTTP 200，ZIP 整包与本地 dist 逐字节一致（3/3）；三个版本页均 HTTP 200。
- 记录时及本轮收尾重试时 `api/experimental/package/TTenYX/<Name>/` 仍返回 404，属新包索引延迟；`thunderstore_latest_evidence` 因此为 `unverified`。本轮验收以版本页 200、直链 200、下载件 SHA-256 与本地 dist 一致为准。

包内容：

- BpToolOpt：`BpToolOpt.dll`、`manifest.json`、`icon.png`、`README.md`、`CHANGELOG.md`、`THIRD_PARTY_NOTICES.md`。
- DashboardWeb：`DashboardWeb.dll`、`manifest.json`、`icon.png`、`README.md`、`CHANGELOG.md`。
- ItemExchanger：`ItemExchanger.dll`、`manifest.json`、`icon.png`、`README.md`、`README.en.md`、`CHANGELOG.md`。

## 2. GitHub 源码

- 仓库：`TTenYX/TTenYX-DSPMods`，分支 `main`。
- 提交：`b018168d8e6810622fdabbb841b9d32df98f757a`（`Add BpToolOpt, DashboardWeb and ItemExchanger 0.1.0`）。
- 文档提交：`e17e40b5db0d56d5e39b0710e2a7619a55966a47`（README 与发布记录）。
- 范围：只新增 `BpToolOpt/`、`DashboardWeb/`、`ItemExchanger/` 三个目录，共 270 个文件；未夹带其他 WIP。
- 已推送并回读 `origin/main` 为该提交；未建 tag、未建 GitHub Release。

## 3. 发布前检查

| MOD | 构建 | 离线/自动化 | 版本一致 |
|---|---|---|---|
| BpToolOpt | Release Rebuild 0 警告 0 错误 | 自测 `PASS=13 FAIL=0`；IC2 e2e `fold-toggle` 6/6、`bptoolopt-verify` 32/32 通过 | manifest/csproj/toml/CHANGELOG/源码常量均 0.1.0 |
| DashboardWeb | Release Rebuild 0 警告 0 错误 | DisplayChecks `PASS 119`；web-checks、all-presets、page34、reuse、perf 脚本退出 0 | manifest/csproj/toml/CHANGELOG/源码常量均 0.1.0 |
| ItemExchanger | Release Rebuild 0 警告 0 错误 | LogicChecks `SUMMARY PASS=38 FAIL=0`；`itemexchanger_e2e_evidence` 返回 ok=true（consume/generate/save + 固定档重载） | manifest/csproj/toml/CHANGELOG/源码常量均 0.1.0 |

- 三个 MOD 的 `release_check.py` 均 OK（包内 DLL = 构建 DLL）。
- `plugin_version_literals` 三个 MOD 均 consistent。
- `release_ledger_check`：11 个 MOD、33 个版本，pass。

## 4. 本轮版本与打包配置改动

- ItemExchanger：按用户确认将对外版本号由本地原 1.0.0 统一改为 0.1.0；同步 `manifest.json`、`ItemExchanger.csproj`、`CHANGELOG.md`、`ItemExchangerPlugin.PluginVersion`、两个测试探针的 BepInPlugin 版本。
- ItemExchanger：新增 `thunderstore.toml`（依赖 BepInEx 5.4.17 + CommonAPI-DSPModSave 1.2.2；分类 cheats、quality-of-life）；完整包额外包含 `README.en.md`。
- BpToolOpt：将旧版 `thunderstore.toml` 改为 tcli 0.2.4 使用的格式，补齐依赖、构建复制项、发布分类；CHANGELOG 首标题改为 `## 0.1.0`。包内额外包含 `THIRD_PARTY_NOTICES.md`。
- DashboardWeb：未改版本号；重新构建后重新用 tcli 打包，避免旧包 DLL 与当前构建件不一致。

## 5. 未做 / 边界

- 未启动游戏，未做发布版本的实机加载或 UI 复验。
- 未改 R2 cache / profile / `mods.yml`。
- 未创建 GitHub Release 或 tag。
- Thunderstore 版本发布后不可覆盖；后续修正只能发更高版本。

## 6. 补发 BpToolOpt 0.1.1（DSPCore 改为可选集成）

- 用户要求把 BpToolOpt 改为软依赖并发布 0.1.1。
- `manifest.json` 与 `thunderstore.toml` 的发布依赖只剩 `xiaoye97-BepInEx-5.4.17`；DSPCore 不再列入 Thunderstore 依赖。代码中的 `BepInDependency(..., SoftDependency)` 保持不变。
- 版本同步为 0.1.1：`manifest.json`、`BpToolOpt.csproj`、`thunderstore.toml`、`CHANGELOG.md`、`BpToolOptPlugin.PluginVersion`。
- README 中英说明更新为 DSPCore 可选；包含同期已完成的 DSPCore 0.2.0 设置页/按键 API 适配（`DspCore.Bind(plugin, ModKind.Standard)`、`Resources.Text`、`ShowInSettings()`）。
- 构建：Release Rebuild 0 警告 0 错误；自测 `SUMMARY PASS=13 FAIL=0`；`release_check.py` OK；`plugin_version_literals` consistent。
- 发布包：154,560 字节；ZIP SHA-256 `c53068b3d03208c0f897c8a8828c97f0d8c44f4de0b68e61e3e3e332a252a929`；DLL SHA-256 `a44f23ba7d77a7ee5b1977035140f6639ccb615d4bab5309098676a7a82055dc`。
- 源码提交：`b08ab1208b8c95633ddaf4437b6bbaff59383d9e`（`BpToolOpt 0.1.1: make DSPCore an optional integration`），已推 `origin/main`。
- `tcli publish` 返回 `Successfully published TTenYX-BpToolOpt`；版本页与直链均 HTTP 200，线上下载 ZIP/DLL SHA-256 与本地 dist/构建件一致，包内 manifest 依赖仅为 `xiaoye97-BepInEx-5.4.17`。
- 记录时 `api/experimental/package/TTenYX/BpToolOpt/` 的 latest 仍指向 0.1.0（新版本索引延迟），`thunderstore_latest_evidence` 暂报 mismatch；版本页 0.1.1 已 200 且直链哈希已核。

# DarkFogTarget 构建、验证与导入

以下命令在 `1.我的MOD/DarkFogTarget` 下运行。使用 .NET SDK 8、Python 3.11 及以上和 PyYAML。项目引用本机游戏和 TEST 的真实程序集；不同安装位置用 `-p:DspManaged=... -p:BepInExCore=...` 覆盖 `GameReferences.props` 的两个目录。只在重新绘制包图标时需要 Pillow。

## 离线检查

```bash
dotnet build DarkFogTarget.csproj -c Release -t:Rebuild -p:NuGetAudit=false
dotnet run --project tests/Checks/DarkFogTarget.Checks.csproj -c Release -p:NuGetAudit=false
```

要求 0 警告、0 错误，检查程序退出码为 0 且 `SUMMARY PASS=36 FAIL=0`。记录输出中的构建标记。测试只在独立进程使用真实游戏类型构造内存夹具，不调用原版发兵方法。检查程序不能证明 Unity 已绘制界面。

## 本地导入

只有获准做本地导入且离线检查通过后，才运行第一条命令。它创建完整包，并立即交给静默等待器。等待器只等游戏自然退出；R2 阻塞时请求正常关闭，进程未退出不写。不要在同一版本等待导入期间替换源文件或构建件。更新包时重新走构建、检查和打包流程，新请求会替代旧请求。

```bash
python -X utf8 -B tools/package.py
python -X utf8 -B tools/package.py --verify-only
python -X utf8 -B tools/deploy_test_r2.py --verify-only
```

第二条命令只核对包。第三条仅在 `dist/auto-deploy.log` 出现 `AUTO-DEPLOY OK` 后执行，核对 ZIP、缓存、TEST 插件、版本和启用状态。`Pending TEST` 不等于写入成功。若日志显示失败，先查占用和包是否变化。备份位于 `profiles/TEST/_backups/TTenYX-DarkFogTarget`。本地导入不授权上传。

改名迁移：部署 `TTenYX-DarkFogTarget` 时，脚本会把旧 `TTenYX-HiveTarget` 的 `mods.yml` 条目、cache 与插件目录一并备份到 `_backups/TTenYX-DarkFogTarget`，再移除旧条目和目录，避免新旧两份 DLL 同时加载。旧 `_backups/TTenYX-HiveTarget` 保留历史备份。

## 隔离实机检查

先告知用户目的，确认没有游戏或其他自测占用，按工作区规程执行。脚本依赖同级项目 `SorterReverser/tools/run-isolated-test.py` 的 Windows 隔离工具。先编译临时探针，核对主 DLL 哈希与已检查的包一致。每次授权只允许执行一次运行器；启动失败或异常退出后保留证据，不自动重试。

```bash
dotnet build tests/Live/DarkFogTarget.Live.csproj -c Release -t:Rebuild -p:NuGetAudit=false
python -X utf8 -B tests/Live/run_isolated.py --confirm-single-launch --sha256 e43ada3d6301ed3ce1f165b8246f2653e605be0a3cb36e927ab167d24c754f70
```

哈希仅对应本轮候选。运行器用独立副本、私有文档目录和低完整性进程；测试新建内存战斗世界，不加载旧档。探针只设置测试条件，不直接派兵或改写界面文字。要求 `tests/Live/out/<请求号>/run-info.json` 为 PASS，进程自然退出，玩家存档及配置清单不变，探针清理成功。检查完整日志和中英文整屏截图，再用 `selftest_round` 核对报告。此检查与用户的 TEST 档启动验收分开记录。

### 快速隔离实机默认（2026-12-27 用户确认）

用户明确：以后需要启动游戏实测时，默认采用本次流程——**1600×900 小窗口、自动进入测试场景、一次跑完全部断言与截图、自证即退**，不要求用户陪玩，不长时间挂机。

- 本次实证：请求 `001c223ecccc436eacc83c4deac86821`，约 40 秒；7/7 断言、4 张 1600×900 整屏截图；退出码 0；受保护存档清单 1603 项前后一致，配置未变，探针已清理。
- 本次进入的是**新建内存战斗世界**，不是读旧档；需要验证固定存档直载、存档往返、跨 MOD 兼容性或长时性能时，另走固定档/TEST 流程。
- 通用规则见 `9.准则与参考/MOD-SELFTEST.md §13`；`selftest_round` + `ui_shot_check` 已覆盖证据校验，不另造重复 MCP。

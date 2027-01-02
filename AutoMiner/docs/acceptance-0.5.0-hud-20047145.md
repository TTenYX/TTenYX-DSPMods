# AutoMiner 0.5.0 验收：矿机铺设提示逐条轮播（20047145）

2027-01-01 · 本地 TEST 开发构建，未上传。公开 0.5.0 仍为先前发布件；本轮不升版本号，只把源树的 0.5.0 版本元数据与已发布版对齐，避免同版本开发包把 TEST 条目显示回 0.4.3。

## 问题与实现

- 用户截图与当时 TEST 日志（`profiles/TEST/BepInEx/LogOutput.log` 612–620 行，记录 `submitted=10`、`bindings=63`、`distinct=22` 和随后 `Queued 3/3`）显示同一次单点铺矿先后触发搜索开始、安排结果和自动补电结果。三者跨帧到达，原版 `UIRealtimeTip.Popup` 给每次通知独立定位到鼠标锚点；`UIGeneralTips.InvokeRealtimeTip` 只在同一帧连续调用时按 0.7 秒错开。于是搜索开始上浮后，安排结果和补电结果落在相近位置并相互穿插；补电结果本身还是两行文字。
- 按用户确认的「间隔 1 秒」「每一行都不需要句号」实现，预览见 [提示排版预览](previews/miner-hud-tip-timing-preview-20270101.png)。
- [HudNotice.cs](../src/HudNotice.cs) 提供 `HudNoticeQueue` 与 `HudNotice`：所有 `AutoMinerPlugin.Notify` 先入队；按换行拆成单行逐条显示；清理行首尾空白并去掉行尾的 `。`、`．` 或单个 `.`，保留句内标点、版本号小数点和 `...`。
- 同一时刻只显示一条：下一条在 1.0 秒后出现，出现前先收起上一条，因此 1 秒节奏下两条不会重叠；队列清空后最后一条保留原版提示的自然退场时间。一次原始通知只在首行保留提示音，拆出的续行不重复响；待显示最多 8 条，超出丢弃最旧的；插件销毁时清空。
- 本改动不改变铺矿、矿点绑定、自动补电、自动前往或电网逻辑，也不影响其他模组的提示。提示仍跟随游戏原版鼠标锚点。

## 离线与隔离实机

- 离线检查：引用本机 0.10.35.29659 正式程序集重建主件和探针，0 警告、0 错误；`25019 passed`（新增 27 项 HUD 队列断言，覆盖标点清理、换行拆分、精确 1 秒节拍、提示音、上限、重置与 IL 接线）。
- 主 DLL SHA-256 `858b323e81cb839c701c45418f15f1e8d531e76c8386ea5db177561459256bb6`，450,560 字节，构建 `20047145`；探针 SHA-256 `2e4dee0614360e71c6687f54a2181a53015a5de6e4a5236ed59870f9f5b07112`。
- 1600×900 静音隔离请求 `ab62d3cfea4d48fe9ab3f61a4ca8314b`，[原始断言](../tests/Live/out/ab62d3cfea4d48fe9ab3f61a4ca8314b/selftest.log) `PASS=69 FAIL=0`。HUD 两项：4 条单行分别在 `0.04s / 1.01s / 2.01s / 3.01s` 出现，任何采样帧 `maxActive=1`，文本不含换行，行尾无句号，`problems=` 为空；截图时可见单行文字，指定区域 10,173 个文字墨迹像素。1,609 项受保护存档和配置前后一致，退出码 0，探针已清理；只读 `autominer_live_evidence` 为 `consistent`。
- [实机单行截图](previews/miner-hud-tip-live-single-20047145.png)，SHA-256 `ca3bfe88977a9c8b35801f36783120d000f8fc0663bb3d602655c0de24a100bf`。私有窗口的鼠标锚点可能落在视口外，探针仅在截那一帧把当前提示移到视口内 `(512,432)` 以证明渲染；生产锚点仍跟随鼠标，队列、间隔和文字内容均通过真实 `Notify` 调用核对。

## 本轮 TEST 导入

- 2027-01-01 19:37:09，[完整开发包](../dist/AutoMiner-0.5.0-dev-hud-20047145.zip)自动导入 `TTenYX-AutoMiner` `0.5.0`；ZIP 2,434,188 字节，SHA-256 `3046c74ec96df244cca4c5ca2f6a9dec5ba0d9678fdd3dade1d0c9a83d1b9eeb`。见 [自动导入日志](../dist/auto-deploy.log#L15-L18)；备份事务 `...\profiles\TEST\_deploy_backups\TTenYX-AutoMiner\20270101-193709-aqmtt79j`。
- `r2_import_evidence`、`r2_offline_deploy_check`、`r2_entry_sanity` 均为 `consistent` / `ok`：ZIP、cache 与 TEST 插件目录 6 文件逐字节一致，条目启用、版本 0.5.0，无缺失或多出文件。`mods.yml` 未被写入，条目仍为 `online_source: true`；实际 DLL 已是本地开发构建 `858b323e...`，与公开版 `87d926df...` 不同。本轮未打开 R2 做停用／启用往返，也未上传、推送、打标签或更新公开包；下次启动 TEST 才加载本地新构建。

# AutoMiner 0.4.3 验收：收展与矿机范围（d10edc21）

2027-01-01 · 本地 TEST 完整包，未上传。按[确认稿](../../../0.MOD设计目标/AutoMiner/矿簇详情改版需求书-20270101.md)交付；[首轮记录](acceptance-0.4.3-87dfb3e9.md)保留标题重叠的失败证据，不复用为通过记录。

## 变更与验证

- 左表 760 UI 单位，全列保留；首次收起，手动选择记忆，收展不丢选中或滚动位置。原版图标按类型区分；小矿机扇形、大矿机偏移窗口，已建实线、待建虚线。色点只按实际绑定显示。压缩底部留白，保留任务状态、停止和进度。
- 真实 0.10.35.29659 程序集重建 0 警告、0 错误，离线 24,985 项全过。标题与计数现在共享坐标源，离线矩阵增验 21 组，实机测得 8 单位间隔。
- `AutoMiner.dll` SHA-256 `1c07f5e45e991b0b661e6a95053ec2dc7a09cf0efa09cb98ddc14171b8823187`；探针 SHA-256 `11e9f6eb144fa880b8c396900779c953d0526c47ec1ad29452dbeca6c913b5a9`。
- 1600×900 静音隔离请求 `fbe94853132945129131f86e580e442e`，[原始断言](../tests/Live/out/fbe94853132945129131f86e580e442e/selftest.log) `PASS=64 FAIL=0`；前后 1,607 项受保护存档一致、配置不变、自然退出 0、探针已清理。MCP `autominer_live_evidence` 绑定构建与哈希，复核 14 张整屏图；展开态的标题、矿点数、覆盖数字、理论产量与说明 5 处文字墨迹通过。
- 实机见证：[展开与矿机范围](previews/deposit-detail-live-expanded-d10edc21.png) · [收起态](previews/deposit-detail-live-folded-d10edc21.png) · [筛选空态](../tests/Live/out/fbe94853132945129131f86e580e442e/live-deposit-map-empty.png)。覆盖图使用受控夹具中的真实小矿机实体与大型白模，核对 1/1/18 个矿点三态、两轮廓的绘制及范围内未绑定的负例；不代表实际手摆、预建碰撞或建造合法性验证。
- 游戏外[展开预览](previews/deposit-detail-expanded-20270101.png)与[收起/窄栏预览](previews/deposit-detail-folded-20270101.png)用于查阅尺寸和不同宽度，不冒充实机画面。

## TEST 导入与回退

- 2027-01-01 01:25:19，`TTenYX-AutoMiner` `0.4.3` 直写导入；[完整包](../dist/AutoMiner-0.4.3-dev-deposit-ui-d10edc21.zip) ZIP SHA-256 `7f6f2eb523dfd1a8e81b4d948d296ad22a80aeca44cb32967556b16d8b9c3746`，共 `2432992` 字节。见[自动导入日志](../dist/auto-deploy.log#L9-L11)。
- 缓存：`C:\Users\Administrator\AppData\Roaming\r2modmanPlus-local\DysonSphereProgram\cache\TTenYX-AutoMiner\0.4.3`。
- TEST 插件目录：`C:\Users\Administrator\AppData\Roaming\r2modmanPlus-local\DysonSphereProgram\profiles\TEST\BepInEx\plugins\TTenYX-AutoMiner`。
- 备份事务：TEST 下 `_deploy_backups/TTenYX-AutoMiner/20270101-012518-n9j9162v`。受管条目保持启用；包、缓存、实装 6 文件哈希一致，原 `mods.yml` 未改。`r2_import_evidence` 与 `r2_offline_deploy_check` 都为 `consistent`，`r2_entry_sanity` 无问题。
- R2 界面停用/启用往返与实际 TEST 档的下一次加载未验。未使用玩家存档测试，不宣称全量 MOD 并装、实体鼠标或最窄栏/气巨的实拍。未升版本，未上传 GitHub 或 Thunderstore；未混入既有 WIP 提交。

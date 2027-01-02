# AutoMiner 0.4.3 验收：列表顶栏对齐（78308ecd）

2027-01-01 · 本地 TEST，未上传。按用户认可的[静态预览](previews/deposit-detail-left-toolbar-preview.png)对齐。仅改变「自动前往待建造矿机」开关与左表覆盖汇总的位置，不改矿点、施工、自动补料、导航和电网逻辑。

## 实现与独立验证

- 固体星球左表宽 760 UI 单位。开关右缘为列表右边内收 2 个单位，覆盖汇总右缘与左表齐平；右栏收展不重新定位这两个控件。覆盖文本不接收射线。气巨仍用原有 870 宽位置，覆盖文本照旧隐藏。
- 引用本机 0.10.35.29659 正式程序集重建主件及探针，0 警告、0 错误；离线 24,992 项全过（含新增 7 项排版规则），R2 安装器和验证流程单测共 24 项通过。
- 1600×900 静音隔离请求 `ff3710b2d098456c9ef5b4f9963b9790`，[原始断言](../tests/Live/out/ff3710b2d098456c9ef5b4f9963b9790/selftest.log) `PASS=67 FAIL=0`。展开、收起、重新展开三态：相对左表右缘均为开关 758／汇总 760；按钮首射线命中。两个实机文字区域墨迹校验通过；前后 1,609 项受保护存档一致，原配置不变，退出码 0，探针已清理。
- [展开整屏](previews/deposit-detail-toolbar-live-expanded-78308ecd.png) · [收起整屏](previews/deposit-detail-toolbar-live-folded-78308ecd.png)。主 DLL SHA-256 `f55a1e6b5db45ab9a3b5c9265ccbe7105d3f265359d1a821b9aeabc0e8c6ed01`；探针 SHA-256 `3b6cd3fc0338427adc6fd728faa439492331954cbdea831517b47e8773502e9c`。

## TEST 导入与回退

- 2027-01-01 13:00:33，`TTenYX-AutoMiner` `0.4.3` 以[完整包](../dist/AutoMiner-0.4.3-dev-toolbar-78308ecd.zip)直写导入；ZIP SHA-256 `73e65abecc663c30c455263643e48f53db68ff4a91b0e6322089868f444eff4b`，共 `2433130` 字节。[自动导入回执](../dist/auto-deploy.log#L12-L14)记录安装事务。
- 缓存：`C:/Users/Administrator/AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/cache/TTenYX-AutoMiner/0.4.3`；档内：`C:/Users/Administrator/AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles/TEST/BepInEx/plugins/TTenYX-AutoMiner`。
- 包、缓存、档内 6 文件一一相同，条目保持启用，原模组清单未改写。回退事务 `20270101-130033-bxdvb_1r`，位于 TEST 的 `_deploy_backups/TTenYX-AutoMiner`。
- 本次未打开 R2 验停用与启用往返；TEST 的下次启动加载待回读。气巨锚点为离线覆盖，不宣称气巨真机截图或实体鼠标测试。未升版、未上传，不提交与前期开发树混合的待提交改动。

## 中子星现场：单独诊断，非本轮改动

- 原 TEST 构建 `d10edc21` 在 NTR J2116+30 – I 号星（6301）完成全部 13 簇大矿机排单。前三簇是先排下未建成，后续画面先后显示单极磁石矿已建覆盖 152/197、168/197 与 197/197。大矿机没立即出现不等于铺设失败。
- 同轮自动补电计划 180、成功排 175（均已供料）、失败 5。原版逐个复验回传 `PowerTooClose`（电力设施相隔太近），不是缺电线杆；失败的节点没有排单，不能把计划当成已接通。后续 `1/1` 是另一次密铺的自动补电结果，不是原 5 个节点重试成功。只读电网快照当时显示本星无发电机、无实际供电。矿点全部被已建矿机绑定与通电无关。
- AutoMiner 自动前往在采矿、补电任务忙时让路，手持或原版建造工具激活也不派移动，且不盖过外部移动命令；条件恢复后再检查已供料预建。用户截图左边「开始寻找未完成建筑」为 Auxilaryfunction 3.1.2 的独立按钮，显示「开始」不代表 AutoMiner 尚未启动。不含逐次移动原因日志，不能确定用户当时是由哪个具体条件恢复，也无证据表明两套功能已抢指令。本轮未更改其逻辑及配置。

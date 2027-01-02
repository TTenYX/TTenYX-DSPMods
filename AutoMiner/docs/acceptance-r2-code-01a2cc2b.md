# R2 导入码复验：AutoMiner 0.4.3 快捷键

使用导入码 `01a2cc2b-2b11-98f2-353f-6bdabc4dd613` 的线上包装配隔离环境。DSPCore 停用时，`Ctrl+Q`、`Alt+Q`、`Alt+R` 均触发预期动作。不以本地 TEST 开发构建替代线上件。

| 快捷键 | 实测 |
|---|---|
| `Ctrl+Q` | 左 Ctrl 打开可见的批量采矿面板，右 Ctrl 关闭。裸 `Q` 不开窗。 |
| `Alt+Q` | 手持小矿机对准矿簇，启动搜索并排入 5 台，覆盖 6 个矿点。裸 `Q` 不铺设。 |
| `Alt+R` | 空手对准未接线油站，白模和已建实体各原地旋转 90°，仍绑定原油井。裸 `R` 不触发。 |

## 环境与证据

- 原码锁定 24 包，23 启用（含 BepInEx）；实际插件清单的 22 个非加载器包都有实例。DSPCore 的主插件和预加载器保持 `.old`，运行时程序集和插件清单均无 DSPCore。BuildBarTool 的可选 RebindBuildBar 兼容子插件因未装目标而未载入，BuildBarTool 主插件正常加载。
- [Thunderstore · AutoMiner 0.4.3](https://thunderstore.io/package/download/TTenYX/AutoMiner/0.4.3/) 构建戳 `51035d77`，ZIP SHA-256 `fc316a724f886d9755c7336466953d6bfe4d578e58acb15333f2b5510bb0a723`，DLL SHA-256 `8704189cbc0b9c7f2afee357e60abfe7ac58735abd7fb959fd53194d563ba997`。码内小矿机最低覆盖为每台 4 点，本轮键位、阈值和 AutoMiner 配置哈希不变。
- 结束于 2026-12-31 23:59:09（UTC+8）。[逐项断言](../tests/Live/r2-code-out/3e61e369fd16423698e201182d93e2aa/selftest.log#L7-L18)、[运行回执](../tests/Live/r2-code-out/3e61e369fd16423698e201182d93e2aa/run-info.json)、[实际加载清单](../tests/Live/r2-code-out/3e61e369fd16423698e201182d93e2aa/loaded-plugins.tsv)、[下载核验](../tests/Live/r2-code-out/3e61e369fd16423698e201182d93e2aa/online-receipt.json)。17 项通过，退出码 0；1,611 项受保护存档及现有 TEST 配置前后一致，临时探针已清理。

## 留档复核

用 `autominer_r2_hotkey_evidence` 传请求 `3e61e369fd16423698e201182d93e2aa` 并绑定上面的独立 `expected_build`、`expected_sha256`。工具读同请求目录内的线上下载回执、启动声明、动作报告、加载名单和受保护清单，不启动游戏，不复用当前 TEST 配置。本次下载回执为事后原样归档，使用启动时已有的装配摘要复算，不改历史声明；之后可用 `--online-receipt` 在启动时同时固定原样回执哈希。通用方法见 [线上的 R2 快捷键复验](<../../../9.准则与参考/MOD-SELFTEST.md#136-r2-导入码线上包快捷键复验>)。

## 验证边界

- 使用游戏内按键样本，回放经过 AutoMiner、原版 VFInput 和 Hextech 的键盘读取包装层。只替换底层输入查询，保留 Hextech 原判断；焦点和光标由夹具提供。不代表实体键盘、桌面热键拦截或其他 MOD 各自快捷键全部通过。
- [首轮报告](../tests/Live/r2-code-out/3063899d50e743a28c54781221d44267/selftest.log#L1-L9)验证了版本、配置与加载清单，但在装探针时停下，未回放按键。Hextech 已把原版 CombineKey 的读取改为包装调用；第二轮改在包装层内部回放，不改下载件。
- 成功报告中的铺矿／转向明细在清空帧样本后打印，所以尾部帧号和期望修饰键是清理后的值。PASS 判定在清空前捕获 AutoMiner 和 VFInput 同帧及修饰键一致，再断言真实动作。

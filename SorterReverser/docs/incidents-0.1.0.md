# 事故复盘（0.1.0）

> 结构固定：现象 → 时间线 → 证据 → 根因 → 修复 → 复现/防回归 → 仍存风险。
> 原始日志在 `docs/logs/` 与 `artifacts/`。

## I-01 直接启动 TEST 覆写玩家自动退出档

- **现象**：`TEST` 档按 Doorstop 启动后，`D:\Game\DSP\Dyson Sphere Program\Save\_lastexit_.dsv/.moddsv` 被改写（2026-12-02 21:13:29）。
- **根因**：r2modman 的 `path.txt` 只重定向“游戏看到的门面”，不隔离存档根；普通启动会正常退出写自动档。此前误以为“指定 TEST 就是隔离”。
- **修复**：任何自动启动都必须走隔离副本（独立游戏目录 + 独立文档目录）或 TEST 档自测时强制 `GameSave.dontSaveToLastExit = true` 并做存档清单前后比对。
- **防回归**：`run-test-profile.py` 与隔离启动器都比对常用存档清单；自测插件每帧抑制退出档。
- **仍存风险**：玩家手动启动 TEST 不受我们控制；文档明确“常规游玩仍会写自动档”。

## I-02 受限令牌启动 `0xC0000142`

- **现象**：隔离副本用“唯一 restricting SID + `WRITE_RESTRICTED` + Low IL”启动，进程秒退，无 Player.log、无 BepInEx 日志。
- **证据**：C# 探针显示延迟加载 `ADVAPI32.dll` 的 `RegOpenKeyExW` 返回 1114；换成仅 Low IL 可正常启动。
- **根因**：本机加载器（Nahimic/注入链）在受限令牌组合下初始化失败，属环境限制，不是插件缺陷。
- **修复**：隔离模式改为 Low IL + NTFS 强制标签（`NO_WRITE_UP`），保留“写常用存档被拒”的逐路径探针；隔离仍成立（独立路径 + 前后清单）。
- **防回归**：`--isolation low-mic` 绑定到 prepared/receipt，`verify` 校验 Low IL、无提权、无 UIAccess、无写虚拟化。
- **仍存风险**：Low IL 的隔离强度弱于 restricting SID；若宿主换环境，可重新尝试原组合。

## I-03 `Assembly.Location` 为空导致钩子未安装

- **现象**：玩家打开分拣器没有按钮；日志 `System.ArgumentException: Path is empty`，位置 `Plugin.Awake`。
- **根因**：Doorstop 预加载器从内存加载 `Assembly-CSharp.dll`，`Location` 为空串；代码直接 `File.OpenRead` 做哈希校验，异常早于 Harmony 安装。
- **修复**：`AssemblyPaths.Choose` 优先非空 `Location`，否则回退 `Paths.ManagedPath/Assembly-CSharp.dll`；两条路径都校验哈希，失败即拒绝启用；新增 `T00` 断言（空串/缺失文件/回退）。
- **防回归**：自测插件同样走回退；启动日志必须有 `hooks installed`。
- **仍存风险**：其他游戏/其他加载器可能给出第三条路径，需按同样原则扩展而非跳过校验。

## I-04 图标按钮每帧重建，点击不生效

- **现象**：改为纯图标按钮后，点击没反应；日志里 `Reverse button placed` 每帧刷屏（一局 1360 次）。
- **根因**：重建判据写成 `label == null`；图标版没有文字标签，于是每帧销毁重建，点击落在已销毁对象上。
- **修复**：判据改为 `_button == null || _buttonRoot == null || parent != windowTrans`；断言日志只出现一次。
- **防回归**：`UI_REVERSED`/`DEFAULT_WAIT_CANCEL` 依赖真实点击；日志计数纳入人工核对项。
- **仍存风险**：未来若再加“无标签”控件，容易复发同类判据错误。

## I-05 按钮定位坐标空间混用

- **现象**：按钮被推到标题右侧很远处，而不是紧贴名称；实测 `x` 被当作“距左边缘距离”又当局部坐标夹取。
- **根因**：`windowTrans` 的 pivot 居中，局部 x 范围是 `-145..145`；代码把局部 x 与 `0..290` 的边距混用，夹取逻辑把 `-45` 误判成“太靠左”并推到 `4`。
- **修复**：抽出纯函数 `PanelLayout.ReverseButton(anchorLeft, windowWidth, titleRight)`，统一在窗口局部坐标夹取；按标题 `preferredWidth` 定位，长标题退化为纯图标；新增 `T40–T42`。
- **防回归**：布局算术离开 UI 代码，用离线断言覆盖短/长/无标题。
- **仍存风险**：标题实际字宽依赖字体与本地化，换语言后需要实测确认。

## I-06 构建哈希漂移

- **现象**：同一份源码，单独 `dotnet build` 与作为测试项目 `ProjectReference` 构建出的主插件 SHA-256 不同，导致“部署哈希对不上测试回执”。
- **根因**：被依赖构建时元数据镜像不同；部署哈希必须固定取“最后一次独立构建”。
- **修复**：`tools/check.sh` 末尾再单独重建主插件并打印哈希；部署与自测都以此为准。
- **防回归**：部署脚本校验哈希、自测报告绑定 `main_sha256/self_sha256`。
- **仍存风险**：不同机器/不同 SDK 仍可能不同；跨机验收应绑定哈希清单而不是“同名文件”。

## I-07 DSP Mod Save 边车迟到写入

- **现象**：TEST 档自测删除了具名存档 `.dsv`，存档清单仍报“发生变化”，定位到 `sorter-reverser-<请求>.moddsv`。
- **根因**：DSP Mod Save 在主进程之外/之后写边车文件，自测清理时机太早。
- **修复**：自测在断言后删 `.dsv` 与 `.moddsv`；运行器在**游戏进程退出后**再删本请求的两个文件，然后才做清单比对。
- **防回归**：`run-test-profile.py` 的清理路径绑定请求号，绝不按通配删除。
- **仍存风险**：若其他 MOD 也写同名边车，需要扩展清理清单而不是放宽比对。

## I-08 部署脚本拒绝未知自测 DLL

- **现象**：部署新主插件时报 `Unknown self-test DLL in player TEST`。
- **根因**：脚本只认识历史遗留的两个自测哈希，本次新构建不在白名单；这是有意的安全设计。
- **修复**：新增 `-RetireSelfTestSha256` 显式授权参数，命中后备份并退役。
- **防回归**：脚本仍拒绝静默退役未知 DLL；白名单必须由调用者显式给出。
- **仍存风险**：忘记传参会导致部署被拒（正向失败，可接受）。

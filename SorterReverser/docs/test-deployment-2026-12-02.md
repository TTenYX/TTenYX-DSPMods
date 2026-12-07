# SorterReverser 0.1.0｜TEST 部署与启动记录

## 已部署

2026 年 12 月 2 日，仅在 r2modman `TEST` 档部署主插件和独立自测插件。两份 DLL 的 SHA-256 与同轮构建件一致，DLL 内核对了新符号。原型仍不挂接游戏反转入口。未推送、发布或启用丢弃配置。

| TEST 中的位置 | 最终部署件 SHA-256 |
|---|---|
| [SorterReverser.dll](<C:/Users/Administrator/AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles/TEST/BepInEx/plugins/TTenYX-SorterReverser/SorterReverser.dll>) | `6986a8b23224912d90144b21be28e270d37c99f2cc1db95b0dc6d18540737c77` |
| [SorterReverser.SelfTest.dll](<C:/Users/Administrator/AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles/TEST/BepInEx/plugins/SorterReverser.SelfTest/SorterReverser.SelfTest.dll>) | `0b2a290d9bac8c8cb226b9573e3edae88f0d8156ba96de206b5b012f8df64ffb` |

覆盖前的两份 DLL 分别备份在各自目录，后缀为 `.bak-20261202-212224`。回退前确认游戏已退出；移除两个本项目 DLL 即可撤销首次部署；如只回退到首次部署的构建，则可恢复两份备份。不动其他插件。

## 启动结果

第一次启动由 TEST 的 Doorstop 入口加载，两份插件都出现加载日志。首次生成的 [SorterReverser 配置：9](<C:/Users/Administrator/AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles/TEST/BepInEx/config/com.ttenyx.sorterreverser.cfg#L9>)为 `DiscardHeldCargoOnReverse = false`。没有拿到本轮自测报告。实装 `GlobalObject.ReadVersionList` 初始化的是 `GameConfig.gameVersion.Build`，独立自测却用 `GameConfig.build` 判断是否可运行。已修正测试入口并重新构建、部署；两套离线检查仍为 38 和 15 项通过，版本修正后的真机报告未生成，未再次启动。

## 存档影响与停止条件

启动原本只用于加载检查，但该进程在标题演示后进入了一个玩家存档，进入路径未确认。关闭本轮启动的 PID `10384` 时，游戏日志记录自动写入「上次退出」存档；对应根目录的 [`_lastexit_.dsv`](<D:/Game/DSP/Dyson Sphere Program/Save/_lastexit_.dsv>) 与 [`_lastexit_.moddsv`](<D:/Game/DSP/Dyson Sphere Program/Save/_lastexit_.moddsv>) 的写入时间均为 `21:13:29`（北京时间）。两个文件已被改写，前后扫描的存档文件总数未变，未找到可确认是本轮之前对应内容的备份。未用其他存档覆盖这两份文件；未观察到命名手动档在本轮时间窗内被写入。日志没有显示原生崩溃，自测标记已清理。

本轮启动结果记为**未通过**。原启动脚本已归档，不再从常用存档目录启动自动自测。只有确认独立文档及存档路径、游戏真实读写不落在常用目录后，再做下一次真机自测。正式按钮、真实工厂反转和存读档仍未验收。

关键证据见[摘录](<logs/2026-12-02-test-deployment.log>)。完整本地证据见[启动记录](<../artifacts/stage-a-20261202-211159-5ba3c361/launch.txt>)、[BepInEx 日志](<../artifacts/stage-a-20261202-211159-5ba3c361/LogOutput.log#L68-L70>)、[Unity 日志：467–472](<../artifacts/stage-a-20261202-211159-5ba3c361/Player.log#L467-L472>)与[最终部署校验](<../artifacts/test-deploy-fix.log>)。本地原始日志目录不随 Git 分发。

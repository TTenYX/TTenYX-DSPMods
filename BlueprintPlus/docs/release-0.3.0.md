# BlueprintPlus · 蓝图增强 v0.3.0 发布记录

2027-01-02 公开发布至 Thunderstore 戴森球计划社区。包名 `TTenYX-BlueprintPlus`；旧包 `TTenYX-BpToolOpt` 保留版本历史并标记弃用。

- [Thunderstore 版本页](https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/BlueprintPlus/v/0.3.0/) · [官方下载 ZIP](https://thunderstore.io/package/download/TTenYX/BlueprintPlus/0.3.0/)
- [本地留存 ZIP](../dist/BlueprintPlus-0.3.0.zip)（328,426 字节）· 包内 `BlueprintPlus.dll`。
- [发布源码](https://github.com/TTenYX/TTenYX-DSPMods/tree/e2cd0b68995b9333d4a8ee9db771a99931ffdb48/BlueprintPlus)（提交 `e2cd0b68995b9333d4a8ee9db771a99931ffdb48`，`c240792..e2cd0b6` 非强制推送至 `main`）。

## 变更

- 更名：`BpToolOpt` → `BlueprintPlus`；DLL/工程/命名空间/包名/说明文案/图标同步更新。
- 版本 `0.3.0`；GUID `TTenYX.DSP.BlueprintPlus`；配置 `TTenYX.DSP.BlueprintPlus.cfg`；窗口偏好 `TTenYX.DSP.BlueprintPlus.quick-window`。
- 旧版迁移：首次启动复制旧配置并读取旧窗口偏好；读档时从 `.dspcore` 的旧 `TTenYX.DSP.BpToolOpt` 块导入快速蓝图库布局与绑定。
- 新图标：候选 02（琥珀巨加号·强对比铭牌），用户 2027-01-02 确认，`tools/make_icon.py` 可重建。

## 发布与核验

- `tcli publish` 返回 0，输出 `Successfully published TTenYX-BlueprintPlus`。
- 社区页 `https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/BlueprintPlus/` 与版本页 `/v/0.3.0/` 返回 HTTP 200；社区页含 `0.3.0`。
- 线上直链下载件 SHA-256 与本地 `dist/BlueprintPlus-0.3.0.zip` 逐字节一致：`e2c1b23fb6df12e9df6cfcaba48cb661c0deb989973d32fa513eeafc8c84c97a`。
- 包内 `BlueprintPlus.dll` SHA-256：`e2e4de98612f68b555c390f876c1337db747a4de3b7e8378173afa1c24df1247`。
- 依赖：`xiaoye97-BepInEx-5.4.17`。分类：`blueprints`、`quality-of-life`。
- 旧包下架：待 Thunderstore `TTenYX` 账号会话登录后执行 Deprecate（服务账号 token 无权，API 403）。

## 构建与回归

- Release `-t:Rebuild`：0 警告 0 错误。
- 离线测试：`SUMMARY PASS=232 FAIL=0`。
- 迁移专项：真实旧 `TTenYX.DSP.BpToolOpt.cfg` 复制 + `ConfigFile.Bind` 读取正确；真实旧档 `_autosave_1.dspcore` 的旧 GUID 块（49..532，483 字节）导入后导出 483 字节、布局 `(2,5,2)`；无旧块时返回 false 走重置。全部 PASS。
- TEST 部署：`TTenYX-BlueprintPlus` 0.3.0，`mods.yml` 仅新条目；旧包目录已移除并备份。真机启动日志 `Loading [BlueprintPlus 0.3.0]`、`BlueprintPlus 0.3.0 ready; build=4ab210b5`。

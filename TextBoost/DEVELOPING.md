# 开发说明

发布包里不包含本文件。

## 构建

```bash
dotnet build TextBoost.csproj -c Release
```

## 离线 ABI 检查（不需要启动游戏）

```bash
dotnet build tests/Abi/Abi.csproj -c Release
dotnet tests/Abi/bin/Release/net8.0/Abi.dll \
  bin/Release/netstandard2.1/TextBoost.dll \
  "<DSPGAME_Data>/Managed" "<profile>/BepInEx/core" catalog/controls.tsv
```

检查内容：GUID/名称/版本、嵌入的路径表与源文件一致、以及全部 Harmony 钩子在实装程序集中的存在性与签名。

## 结构

- `src/Display.cs`：三种文字生成路径与测量钩子，像素→UI 单位换算，空间退让。
- `src/GameOptionRow.cs`：在设置页克隆「UI 布局像素比率」行，插入字号滑块。
- `src/Catalog.cs` + `catalog/controls.tsv`：可放大控件的路径表。
- `src/BoostPolicy.cs`：排除输入框、共享列与动态字号控件。

## 打包

```bash
python tools/package.py   # 生成 dist/TextBoost-<版本>.zip，根目录扁平
```

## 发布

```powershell
tcli publish --file dist/TextBoost-0.0.1.zip --config-path thunderstore.toml --token <token>
```

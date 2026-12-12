# BpFieldDragSort

在蓝图库的属性编辑面板里，用行末的 ≡ 手柄拖动属性行，实时调整属性顺序。

## 功能说明

- 蓝图库（仅蓝图库面板）右侧属性区的每一行最右端有一个常驻 ≡ 手柄；按住拖动，其他行实时让位，拖到目标行松手落位。
- 拖动只改变界面上属性的先后顺序；点原版「保存更改」后才写入蓝图文件，未保存关闭则丢弃。
- 属性最多 20 行；拖到滚动视口上下边缘时列表缓慢自动滚动。
- 复制蓝图、粘贴流程的面板不受影响；卸载或停用 MOD 即恢复原版。

## 配置项

- `General/Enabled`：启用/禁用属性拖动排序（中文/English 双语说明），默认启用。

## 鸣谢

- [BepInEx](https://github.com/BepInEx/BepInEx)、HarmonyX 与《戴森球计划》MOD 社区。

---

# BpFieldDragSort

Drag the ≡ handle at the right end of each property row in the Blueprint Browser to reorder properties in real time.

## Features

- In the Blueprint Browser property area (browser panel only), every property row has an always-on ≡ handle at its right end; hold and drag — other rows shift in real time, release to drop.
- Dragging only reorders the on-screen draft; the original "Save changes" button writes the blueprint file. Closing without saving discards the order.
- Up to 20 properties; dragging to the top/bottom edge of the scroll view auto-scrolls the list.
- The copy/paste flows are untouched; removing or disabling the mod restores vanilla behavior.

## Configuration

- `General/Enabled`: enable/disable drag-sort (bilingual description), default on.

## Acknowledgements

- [BepInEx](https://github.com/BepInEx/BepInEx), HarmonyX and the Dyson Sphere Program modding community.

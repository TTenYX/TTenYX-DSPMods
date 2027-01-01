using System;
using System.Reflection;
using HarmonyLib;

namespace DarkFogWorkshop
{
    /// <summary>
    /// 让黑雾 6 种掉落物出现在「选择物品」界面（UIItemPicker）里，
    /// 位置与游戏本体数据中的原版格位完全一致。
    ///
    /// <para><b>原版为什么看不到</b>：游戏源码 <c>UIItemPicker.RefreshIcons</c>
    /// 要求 <c>GridIndex ≥ 1101</c>、<c>history.ItemUnlocked(ID)</c>、
    /// 且 <c>GridIndex/1000 == currentType</c>（只有第 1/2 两个页签）。
    /// 黑雾材料 UnlockKey = -2，只有「正常获取」（拾取黑雾掉落触发
    /// UnlockSpecialItem）后才算解锁 —— 用 MOD 产出的材料永远不触发解锁，
    /// 所以选择窗里看不到。</para>
    ///
    /// <para><b>原版格位</b>（直接解码游戏本体
    /// <c>DSPGAME_Data\resources.assets</c> 里 ItemProtoSet 的序列化数据，
    /// 经 UnlockKey/掉落等级/掉落率浮点逐位校验，不引用任何 MOD 的数据；
    /// 注意不能用运行时 LDB 值 —— OrbitalRing 等 MOD 会在运行时改写它）：</para>
    /// <list type="bullet">
    /// <item>5201 黑雾矩阵 = 1807（物品页 · 第8行 · 列6）</item>
    /// <item>5206 能量碎片 = 1808（列7）</item>
    /// <item>5202 硅基神经元 = 1809（列8）</item>
    /// <item>5204 负熵奇点 = 1810（列9）</item>
    /// <item>5203 物质重组器 = 1811（列10）</item>
    /// <item>5205 核心素 = 1112（第1行 · 列11）</item>
    /// </list>
    ///
    /// <para><b>本补丁</b>：RefreshIcons 之后，把六种材料补写到各自的
    /// <b>原版格位</b>（已自然显示的跳过；格位被占则顺延到之后最近的空格）。
    /// 只处理「物品」页签（currentType == 1），不混进「建筑」页签。
    /// 悬停提示与点击选择都读取 protoArray，无需其它改动。</para>
    ///
    /// <para><b>与 DSPCore 的次序</b>：DSPCore 0.3.0 的 PickerRuntime 也会在
    /// RefreshIcons 的 Priority.Last 后缀里整表重建选择器；它按原版解锁状态过滤，
    /// 非黑雾存档里会把本补丁刚写入的六种材料清掉。这里显式 HarmonyAfter
    /// DSPCore，并在 OnTypeButtonClick 返回后再补一次（覆盖页签切换和直接
    /// RefreshIcons 的调用方），保证补写发生在最后一次整表重建之后。</para>
    ///
    /// <para><b>作用范围</b>：只对「物流塔槽位」触发的选择窗生效——
    /// UIItemPicker 是全局共用控件（分拣器/储物仓/监控/总控面板等都会弹），
    /// 这里按 <c>onReturn</c> 回调的宿主对象判断来源，
    /// 仅当宿主是 <c>UIStationStorage</c>（物流塔槽位选择）时才补写，
    /// 其它窗口一律不动。</para>
    ///
    /// <para>手动注册并全程 try/catch：游戏更新导致目标缺失时只记警告，
    /// 不影响插件其它功能。</para>
    /// </summary>
    internal static class DarkFogItemPickerPatch
    {
        /// <summary>
        /// 各自的原版网格槽位（14 列网格的行*14+列，来自游戏本体数据解码）：
        /// 1807→104, 1809→106, 1811→108, 1810→107, 1112→11, 1808→105。
        /// </summary>
        private static readonly int[] VanillaSlots = { 104, 106, 108, 107, 11, 105 };

        /// <summary>选择窗网格：14 列 × 8 行 = 112 个可见格位。</summary>
        private const int GridCols = 14;
        private const int GridRows = 8;
        private const int GridSlots = GridCols * GridRows;

        private static bool _warned;
        private static bool _diagLogged;

        internal static void Install(Harmony harmony)
        {
            try
            {
                MethodInfo original = AccessTools.Method(typeof(UIItemPicker), "RefreshIcons");
                MethodInfo postfix = AccessTools.Method(typeof(DarkFogItemPickerPatch), nameof(RefreshIcons_Postfix));
                if (original == null || postfix == null)
                {
                    DarkFogWorkshop.Log?.LogWarning("[选物品] 未找到 UIItemPicker.RefreshIcons，黑雾材料不会出现在选择物品界面。");
                    return;
                }
                harmony.Patch(original, postfix: new HarmonyMethod(postfix));
                MethodInfo typeClick = AccessTools.Method(typeof(UIItemPicker), "OnTypeButtonClick");
                MethodInfo typePostfix = AccessTools.Method(typeof(DarkFogItemPickerPatch), nameof(OnTypeButtonClick_Postfix));
                if (typeClick != null && typePostfix != null)
                {
                    harmony.Patch(typeClick, postfix: new HarmonyMethod(typePostfix));
                }
                else
                {
                    DarkFogWorkshop.Log?.LogWarning("[选物品] 未找到 UIItemPicker.OnTypeButtonClick，仅保留 RefreshIcons 补写。");
                }
            }
            catch (Exception e)
            {
                DarkFogWorkshop.Log?.LogWarning($"[选物品] 补丁注册失败（不影响其它功能）：{e.Message}");
            }
        }

        // 通过 Harmony 注入三个私有字段，只在安装时解析。目标版本字段变化时 Install 单独降级。
        // 必须排在 DSPCore 的 Priority.Last 整表重建之后；否则会被它按解锁状态过滤掉。
        [HarmonyPriority(Priority.Last)]
        [HarmonyAfter(DspCoreSettings.DspCoreGuid)]
        internal static void RefreshIcons_Postfix(UIItemPicker __instance, int ___currentType,
            ItemProto[] ___protoArray, uint[] ___indexArray)
        {
            TryAppend(__instance, ___currentType, ___protoArray, ___indexArray);
        }

        // OnTypeButtonClick 内部先调用 RefreshIcons（含 DSPCore 的整表重建），
        // 再更新页签状态；在这个后缀补写可确保最终留在 protoArray 里。
        internal static void OnTypeButtonClick_Postfix(UIItemPicker __instance, int ___currentType,
            ItemProto[] ___protoArray, uint[] ___indexArray)
        {
            TryAppend(__instance, ___currentType, ___protoArray, ___indexArray);
        }

        private static void TryAppend(UIItemPicker instance, int currentType, ItemProto[] protoArray, uint[] indexArray)
        {
            if (currentType != 1 || instance == null || !(instance.onReturn?.Target is UIStationStorage)) return;
            try
            {
                if (GameMain.history == null || GameMain.iconSet == null) return;
                string appended = AppendDarkFogItems(protoArray, indexArray);
                if (!_diagLogged)
                {
                    _diagLogged = true;
                    DarkFogWorkshop.Log?.LogInfo($"[选物品] source=UIStationStorage currentType={currentType} " +
                        $"showAll={UIItemPicker.showAll} appended=[{appended}]");
                }
            }
            catch (Exception e)
            {
                if (_warned) return;
                _warned = true;
                DarkFogWorkshop.Log?.LogWarning($"[选物品] 补充黑雾材料失败：{e.Message}");
            }
        }

        private static string AppendDarkFogItems(ItemProto[] protoArray, uint[] indexArray)
        {
            if (protoArray == null || indexArray == null) return string.Empty;
            var icons = GameMain.iconSet.itemIconIndex;
            if (icons == null) return string.Empty;
            int slots = Math.Min(Math.Min(protoArray.Length, indexArray.Length), GridSlots);
            int present = 0;
            string appended = string.Empty;
            for (int i = 0; i < slots; ++i)
            {
                int id = protoArray[i]?.ID ?? 0;
                if (DarkFogWorkshopPatch.IsDarkFogMaterial(id)) present |= 1 << (id - DarkFogWorkshopPatch.DarkFogMatrixId);
            }
            for (int n = 0; n < VanillaSlots.Length; n++)
            {
                int id = DarkFogWorkshopPatch.DarkFogMatrixId + n;
                if ((present & (1 << n)) != 0 || id >= icons.Length) continue;
                ItemProto proto = LDB.items.Select(id);
                if (proto == null)
                {
                    continue;
                }

                // 原版格位；被占则从该处向后找最近空格。
                int slot = VanillaSlots[n];
                while (slot < slots && protoArray[slot] != null)
                {
                    slot++;
                }
                if (slot >= slots)
                {
                    continue;
                }

                protoArray[slot] = proto;
                indexArray[slot] = icons[id];
                appended += (appended.Length == 0 ? "" : ",") + id + "@" + slot;
            }
            return appended;
        }
    }
}

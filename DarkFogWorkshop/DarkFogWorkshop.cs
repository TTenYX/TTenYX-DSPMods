using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace DarkFogWorkshop
{
    /// <summary>
    /// 黑雾工坊 (DarkFogWorkshop)
    ///
    /// 用物流塔把科学矩阵（玩家俗称"糖"）兑换成黑雾材料：
    /// 第 1 格本地需求，或本地仓储且已授权自动补仓。第 2 格起每个未满材料槽独立计费。
    /// 补仓本身不要求设置材料。每格每分钟算力 = U × Y × SpeedMultiplier。
    ///
    /// 全部数值见 config\TTenYX.DSP.DarkFogWorkshop.cfg。
    /// </summary>
    [BepInPlugin(PLUGIN_GUID, PLUGIN_NAME, PLUGIN_VERSION)]
    [BepInDependency(DspCoreSettings.DspCoreGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class DarkFogWorkshop : BaseUnityPlugin
    {
        public const string PLUGIN_GUID = "TTenYX.DSP.DarkFogWorkshop";
        public const string PLUGIN_NAME = "DarkFogWorkshop";
        public const string PLUGIN_VERSION = "1.1.8";

        private static readonly Harmony harmony = new Harmony(PLUGIN_GUID);
        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            // Awake 必定在主线程：记下主线程 id，供工作线程判断用。
            UIStationWindowPatch.CaptureMainThread();
            ModConfig.Bind(Config);
            DspCoreSettings.TryRegister(this);

            harmony.PatchAll(typeof(DarkFogWorkshopPatch));
            SafePatchAll(typeof(UIStationWindowPatch), "UIStationWindow");

            // OrbitalRing 兼容层：1.0.2 里漏了注册（兜底代码从未生效），这里补上。
            SafePatchAll(typeof(OrbitalRingCompat.OnStationIdChangeGuard), "OrbitalRing.OnStationIdChangeGuard");
            SafePatchAll(typeof(OrbitalRingCompat.OnUpdateGuard), "OrbitalRing.OnUpdateGuard");
            SafePatchAll(typeof(OrbitalRingCompat.OnOpenGuard), "OrbitalRing.OnOpenGuard");

            // 黑雾 6 种掉落物进入「选择物品」界面。
            DarkFogItemPickerPatch.Install(harmony);

            Log.LogInfo($"{PLUGIN_NAME} v{PLUGIN_VERSION} ready; build={typeof(DarkFogWorkshop).Module.ModuleVersionId.ToString("N").Substring(0, 8)}");
            Log.LogInfo($"U={ModConfig.MatrixPointPerMinute.Value}/分钟  X={ModConfig.ExchangeFactor.Value}  " +
                        $"Y={(ModConfig.UseGameTechSpeed.Value ? "存档矩阵转化算力速度" : ModConfig.TechSpeedPercent.Value + "%")}  " +
                        $"每分钟算力={DarkFogWorkshopPatch.CreditPerMinute():0.##}");
        }

        /// <summary>
        /// 单个补丁类的注册失败只记日志、不让整个插件加载失败
        /// （游戏更新后目标方法可能变化，辅助性补丁不应拖垮核心功能）。
        /// </summary>
        private void SafePatchAll(Type patchClass, string label)
        {
            try
            {
                harmony.PatchAll(patchClass);
            }
            catch (Exception e)
            {
                Log.LogWarning($"注册补丁 {label} 失败（不影响其它功能）：{e.Message}");
            }
        }

        private void OnDestroy()
        {
            harmony.UnpatchSelf();
            DarkFogWorkshopPatch.ResetSession();
        }

        /// <summary>按当前语言返回中/英文本。</summary>
        internal static string Tr(string zh, string en)
        {
            return Localization.isZHCN ? zh : en;
        }

        /// <summary>物品名（游戏本地化，取不到就退回 ID）。</summary>
        internal static string ItemName(int itemId)
        {
            if (itemId <= 0)
            {
                return "-";
            }
            ItemProto proto = LDB.items.Select(itemId);
            return proto != null ? proto.name : itemId.ToString();
        }
    }
}

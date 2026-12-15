using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace SmartWarningIcons
{
    /// <summary>建筑顶警告图标的可选尺寸（配置 Icons/Size）。</summary>
    public enum SignIconSize
    {
        Small,
        Medium,
        Large
    }

    /// <summary>
    /// 智能警告图标：把原版笼统的「不工作」拆成两种可区分的专用警告——
    /// 红色「缺原料」（signType 31）与黄色「产物堆砌」（signType 25），
    /// 并把矿脉枯竭警告改成可配置阈值 + 可选按矿脉总量判断。
    /// 思路来自 Raptor 的 BetterWarningIcons（游戏 0.10.34 起停更，适配 PR 未合并）；
    /// 本插件为独立重写实现，代码与图标均为原创，未使用上游素材。
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class SmartWarningIconsPlugin : BaseUnityPlugin
    {
        public const string Guid = "TTenYX.DSP.SmartWarningIcons";
        public const string Name = "SmartWarningIcons";
        public const string Version = "1.2.2";

        internal static ManualLogSource Log;
        internal static string PluginDir;

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            WarnIfBetterWarningIconsPresent();

            PluginDir = Path.GetDirectoryName(Info.Location);
            if (string.IsNullOrEmpty(PluginDir))
                PluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;

            SignIcons.Init(Config);
            InsufficientInputSign.Init(Config);
            OutputPileSign.Init(Config);
            VeinDepletionSign.Init(Config);

            _harmony = new Harmony(Guid);
            _harmony.PatchAll(typeof(SignIcons));
            _harmony.PatchAll(typeof(OutputPileSign));

            var frameEnd = AccessTools.Method(typeof(GameLogic), "OnFactoryFrameEnd");
            var patches = frameEnd != null ? Harmony.GetPatchInfo(frameEnd) : null;
            var hooked = false;
            if (patches?.Postfixes != null)
                foreach (var patch in patches.Postfixes)
                    if (patch.owner == _harmony.Id) hooked = true;
            if (!hooked)
                Log.LogError("GameLogic.OnFactoryFrameEnd hook is missing; warning icons will stay vanilla.");
            Log.LogInfo($"{Name} {Version} loaded (GUID: {Guid}); frame-end hook={(hooked ? "yes" : "NO")}; " +
                        "incremental scan: 4096 assemblers / 512 labs / 256 miners per logic tick.");
        }

        /// <summary>Two mods on the same sign slots and icon atlas: keep only one, but make it visible in the log.</summary>
        private static void WarnIfBetterWarningIconsPresent()
        {
            try
            {
                var infos = BepInEx.Bootstrap.Chainloader.PluginInfos;
                if (infos == null) return;
                foreach (var pair in infos)
                {
                    var meta = pair.Value?.Metadata;
                    if (meta == null) continue;
                    if (meta.GUID == "dev.raptor.dsp.BetterWarningIcons" ||
                        (!string.IsNullOrEmpty(meta.Name) &&
                         meta.Name.IndexOf("BetterWarningIcons", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        Log.LogError("BetterWarningIcons is installed together with SmartWarningIcons. Both mods take over the same warning signs (25/31) and icon atlas; keep only one of them.");
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                Log.LogWarning("Could not check for BetterWarningIcons: " + e.Message);
            }
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
            SignIcons.Dispose();
            Log = null;
        }
    }
}

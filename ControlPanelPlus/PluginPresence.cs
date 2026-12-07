using System;
using System.Reflection;
using BepInEx.Bootstrap;

namespace ControlPanelPlus
{
    /// <summary>
    /// Detects compatible plugins whose features take precedence over ours (round 3 requirements).
    /// The override fields are self test hooks only - they are never written by production code.
    /// </summary>
    public static class PluginPresence
    {
        public const string CheatEnablerGuid = "org.soardev.cheatenabler";
        public const string UiTweaksGuid = "starfi5h.plugin.UITweaks";
        public const string StationSlotSwapGuid = "com.github.jiesiluo.stationslotswap";

        private static bool? _cheatEnabler;
        private static bool? _uiTweaks;

        /// <summary>Self test hook: forces the CheatEnabler presence result when not null.</summary>
        public static bool? CheatEnablerPresenceOverride = null;

        /// <summary>Self test hook: forces the UITweaks presence result when not null.</summary>
        public static bool? UiTweaksPresenceOverride = null;

        /// <summary>Self test hook: forces the Station Slot Swap presence result when not null.</summary>
        public static bool? StationSlotSwapPresenceOverride = null;

        public static bool CheatEnablerInstalled
        {
            get
            {
                if (CheatEnablerPresenceOverride.HasValue) return CheatEnablerPresenceOverride.Value;
                if (!_cheatEnabler.HasValue) _cheatEnabler = Has(CheatEnablerGuid);
                return _cheatEnabler.Value;
            }
        }

        public static bool UiTweaksInstalled
        {
            get
            {
                if (UiTweaksPresenceOverride.HasValue) return UiTweaksPresenceOverride.Value;
                if (!_uiTweaks.HasValue) _uiTweaks = Has(UiTweaksGuid);
                return _uiTweaks.Value;
            }
        }

        public static bool StationSlotSwapInstalled
        {
            get
            {
                if (StationSlotSwapPresenceOverride.HasValue) return StationSlotSwapPresenceOverride.Value;
                // not cached: BepInEx fills PluginInfos while plugins initialize, so an early
                // negative answer could stick even though the plugin loads later
                return Has(StationSlotSwapGuid);
            }
        }

        private static bool Has(string guid)
        {
            try
            {
                return Chainloader.PluginInfos != null && Chainloader.PluginInfos.ContainsKey(guid);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}

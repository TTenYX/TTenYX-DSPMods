using System;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

[assembly: InternalsVisibleTo("IconFix.SelfTest")]

namespace IconFix
{
    /// <summary>
    /// 图标选取增强：在「图标选取」面板头部新增勾选框「附带名称」（默认开启）。
    /// 开启时，点选图标会同时插入「图标 + 名称」文本码（\meik-;）；关闭时保持原版行为，仅插入图标（\meik;）。
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class IconFixPlugin : BaseUnityPlugin
    {
        public const string Guid = "TTenYX.DSP.IconFix";
        public const string Name = "IconFix";
        public const string Version = "1.0.2";

        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> IncludeName;
        internal static ConfigEntry<bool> ShiftClickInsertName;
        internal static ConfigEntry<bool> ShiftClickUpgradeIconInText;
        internal static ConfigEntry<bool> DebugLog;
        internal static IconFixPlugin Instance { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            IncludeName = Config.Bind(
                "UI",
                "IncludeNameWhenPick",
                false,
                "Default state of the picker checkbox. When on, picking an icon also inserts its name text, e.g. \\meik-; (icon + name) instead of \\meik; (icon only). Changes in game are saved automatically.\n" +
                "图标选取勾选框的默认状态。开启时，选取图标会同时插入名称文本，如 \\meik-;（图标+名称）；关闭则仅插入图标 \\meik;。游戏内的改动会自动保存。");
            ShiftClickInsertName = Config.Bind(
                "UI",
                "ShiftClickInsertName",
                true,
                "When on, Shift+LeftClick on an icon temporarily inverts the checkbox state: with the checkbox off, Shift+Click inserts the named tag \\meik-;; with the checkbox on, it inserts the icon-only tag \\meik;.\n" +
                "开启后，Shift+左键点击图标会临时取反勾选框状态：未勾选时按住 Shift 点击插入带名称的 \\meik-;；已勾选时按住 Shift 点击则插入纯图标 \\meik;。");
            ShiftClickUpgradeIconInText = Config.Bind(
                "UI",
                "ShiftClickUpgradeIconInText",
                true,
                "When on, Shift+LeftClick on a plain icon inside a text field upgrades it in place to the named version, e.g. \\meik; becomes \\meik-;. Works in blueprint descriptions, names, planet/star memos and marker comments. Ctrl+Click still opens the item details.\n" +
                "开启后，在文本框中按住 Shift 左键点击不含名称的图标，会原地替换为带名称图标（如 \\meik; 变为 \\meik-;）。适用于蓝图介绍、名称、星球/恒星备注与行星标记备注。Ctrl+点击仍是查看详情。");
            DebugLog = Config.Bind(
                "UI",
                "DebugLog",
                false,
                "Print one log line per Shift+Click icon-upgrade attempt to BepInEx/LogOutput.log (for troubleshooting).\n" +
                "每次 Shift+点击图标升级尝试都会在 BepInEx/LogOutput.log 输出一行日志（用于排查）。");
            _harmony = new Harmony(Guid);
            var hoverHooks = false;
            try
            {
                IconPickerPatches.Apply(_harmony);
            }
            catch (Exception e)
            {
                Log.LogError($"Icon picker patches failed: {e}");
            }
            try
            {
                hoverHooks = IconHoverEnabler.Apply(_harmony);
            }
            catch (Exception e)
            {
                Log.LogError($"Icon hover hooks failed: {e}");
                IconHoverEnabler.EnableFallback();
            }
            Log.LogInfo($"{Name} {Version} loaded. includeName(default) = {IncludeName.Value}; " +
                        $"hover={(hoverHooks ? "event-driven" : "fallback-15s")}.");
            Localization.OnLanguageChange += OnLanguageChanged;
        }

        private void OnDestroy()
        {
            Localization.OnLanguageChange -= OnLanguageChanged;
            _harmony?.UnpatchSelf();
        }

        private static void OnLanguageChanged()
        {
            try { PickerToggleUI.RefreshText(); }
            catch (Exception e) { Log?.LogWarning("language refresh failed: " + e.Message); }
        }

        private void Start()
        {
            // 处理插件加载前已存在的触发器；之后懒创建的新触发器由 OnEnable 钩子接管。
            IconHoverEnabler.Initialize();
        }

        private void Update()
        {
            // 只有 Harmony 钩子安装失败时才做 15 秒兜底扫描；正常路径每帧只比较一个 bool。
            IconHoverEnabler.Tick();
        }
    }

    /// <summary>勾选框最终状态计算（供补丁与自测共用）。</summary>
    internal static class IconFixState
    {
        /// <summary>Shift+点击时临时取反勾选框状态。</summary>
        public static bool ApplyShift(bool baseValue, bool shiftHeld)
        {
            if (!shiftHeld || IconFixPlugin.ShiftClickInsertName == null || !IconFixPlugin.ShiftClickInsertName.Value)
            {
                return baseValue;
            }
            return !baseValue;
        }

        /// <summary>按当前键盘 Shift 状态计算本次插入是否附带名称。</summary>
        public static bool EffectiveIncludeName()
        {
            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            return ApplyShift(IconFixPlugin.IncludeName.Value, shift);
        }
    }

    internal static class IconFixText
    {
        /// <summary>按游戏语言取文案：中文游戏返回中文，其余返回英文。</summary>
        public static string L(string zh, string en)
        {
            try
            {
                return Localization.isZHCN ? zh : en;
            }
            catch
            {
                return en;
            }
        }

        public static string ToggleLabel => L("图标附带名称", "Icon With Name");

        public static string ToggleTipTitle => L("图标附带名称", "Icon With Name");

        public static string ToggleTipText =>
            L("开启时，点选图标会同时插入名称文本（\\meik-;，图标+名称）；关闭则仅插入图标（\\meik;）。\\n按住 Shift 点击图标可临时取反本选项。\\n在文本框中按住 Shift 点击已插入的纯图标，可原地补上名称（Ctrl+点击为查看详情）。",
              "When on, clicking an icon also inserts its name text (\\meik-;, icon + name); when off, only the icon (\\meik;) is inserted.\\nHold Shift while clicking an icon to temporarily invert this option.\\nHold Shift and click a plain icon inside a text field to add its name in place (Ctrl+Click opens the item details).");
    }
}

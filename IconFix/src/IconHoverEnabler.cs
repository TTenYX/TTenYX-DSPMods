using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.UI.Youthcat;

namespace IconFix
{
    /// <summary>
    /// 1) 游戏的 TextEventTrigger.enableIconHover 默认 false 且无任何代码打开它，
    ///    导致绝大多数输入框点击文本内图标时 onTriggerClick 不触发；
    /// 2) 游戏自己的 onTriggerClick 订阅只覆盖 UIInputField / UISmartInputField / UIMarkerDesc
    ///    三种包装，且实测仍有断点（物流塔标题、蓝图说明/作者等无效）。
    ///
    /// 旧实现对全场景 TextEventTrigger 每秒做一次 Resources.FindObjectsOfTypeAll，
    /// 实测约 8ms/秒；并且直接访问 TextEventTrigger.inputField（private），真机可能抛
    /// FieldAccessException 后被整体 catch 吞掉。现在改为：
    ///   - Harmony 挂在 TextEventTrigger.OnEnable / OnPointerEnter / OnPointerDown，
    ///     组件懒创建时立即打开 hover、订阅 onTriggerClick；
    ///   - 只在 OnEnable 后做一次 O(1) 的父级 InputField 查找，不再全场景扫描；
    ///   - 插件启动时扫一次已有组件，Hook 失败才退化为 15 秒一次的低频兜底扫描。
    /// 事件闭包在点击时再解析当前 InputField，避免捕获已销毁/换父级的旧引用。
    /// </summary>
    internal static class IconHoverEnabler
    {
        private const float FallbackScanInterval = 15f;
        private static readonly ConditionalWeakTable<Text, object> Hooked = new ConditionalWeakTable<Text, object>();
        private static bool _fallbackScan;
        private static float _nextFallbackScan;

        /// <summary>安装事件钩子；返回 false 表示只能使用低频兜底扫描。</summary>
        internal static bool Apply(Harmony harmony)
        {
            // Fail safe: until all three hooks are confirmed, assume the fallback scan is needed.
            _fallbackScan = true;
            var enable = Patch(harmony, "OnEnable", nameof(OnEnablePostfix), Type.EmptyTypes);
            var enter = Patch(harmony, "OnPointerEnter", nameof(PointerEnterPostfix), new[] { typeof(PointerEventData) });
            var down = Patch(harmony, "OnPointerDown", nameof(PointerDownPostfix), new[] { typeof(PointerEventData) });
            _fallbackScan = !(enable && enter && down);
            if (_fallbackScan)
                IconFixPlugin.Log?.LogWarning("TextEventTrigger event hooks unavailable; falling back to a 15s scan.");
            return !_fallbackScan;
        }

        /// <summary>Kept for the case where Apply itself throws: never leave hover without any scan.</summary>
        internal static void EnableFallback()
        {
            _fallbackScan = true;
            _nextFallbackScan = 0f;
            IconFixPlugin.Log?.LogWarning("Icon hover fell back to the 15s scan.");
        }

        private static bool Patch(Harmony harmony, string name, string postfix, Type[] parameters)
        {
            try
            {
                var target = AccessTools.Method(typeof(TextEventTrigger), name, parameters);
                if (target == null) return false;
                harmony.Patch(target, postfix: new HarmonyMethod(
                    AccessTools.Method(typeof(IconHoverEnabler), postfix)));
                return true;
            }
            catch (Exception e)
            {
                IconFixPlugin.Log?.LogDebug($"TextEventTrigger.{name} hook failed: {e.Message}");
                return false;
            }
        }

        /// <summary>插件启动后处理已存在的触发器；之后新建的由 OnEnable 钩子接管。</summary>
        internal static void Initialize()
        {
            try
            {
                var triggers = Resources.FindObjectsOfTypeAll<TextEventTrigger>();
                var attached = 0;
                for (var i = 0; i < triggers.Length; i++)
                    if (Attach(triggers[i])) attached++;
                IconFixPlugin.Log?.LogInfo($"Icon hover initialized: {attached} existing trigger(s), " +
                                           (_fallbackScan ? "fallback scan enabled" : "event hooks active") + ".");
            }
            catch (Exception e)
            {
                IconFixPlugin.Log?.LogWarning("Icon hover initialization failed: " + e.Message);
            }
        }

        /// <summary>仅兜底模式：低频扫描，正常事件钩子下为 no-op。</summary>
        public static void Tick()
        {
            if (!_fallbackScan) return;
            if (Time.unscaledTime < _nextFallbackScan) return;
            _nextFallbackScan = Time.unscaledTime + FallbackScanInterval;
            try
            {
                var triggers = Resources.FindObjectsOfTypeAll<TextEventTrigger>();
                for (var i = 0; i < triggers.Length; i++) Attach(triggers[i]);
            }
            catch
            {
                // 扫描期间对象被销毁等瞬时异常直接跳过本轮
            }
        }

        private static void OnEnablePostfix(TextEventTrigger __instance) => Attach(__instance);

        private static void PointerEnterPostfix(TextEventTrigger __instance, PointerEventData eventData) => Attach(__instance);

        private static void PointerDownPostfix(TextEventTrigger __instance, PointerEventData eventData) => Attach(__instance);

        private static bool Attach(TextEventTrigger trigger)
        {
            if (trigger == null) return false;
            try
            {
                // 公开 API 取父级；不再访问 private inputField。
                var field = trigger.GetComponentInParent<InputField>(true);
                if (field == null) return false;

                trigger.enableIconHover = true;
                var text = trigger.GetComponent<Text>();
                if (text == null) return false;
                if (Hooked.TryGetValue(text, out _)) return false;

                Hooked.Add(text, null);
                text.onTriggerClick += (e, bounds) => RawDispatch(text, e, bounds);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>按输入框包装类型分派到对应处理（marker 落盘 / 富文本着色 / 普通）。</summary>
        private static void RawDispatch(Text text, PointerEventData e, TextTriggerBounds bounds)
        {
            var field = text != null ? text.GetComponentInParent<InputField>(true) : null;
            if (field == null) return;

            var markerDesc = field.GetComponentInParent<UIMarkerDesc>(true);
            if (markerDesc != null && markerDesc.todoInputField == field)
            {
                IconTextUpgrader.HandleMarker(markerDesc, e, bounds);
                return;
            }
            if (field.GetComponentInParent<UISmartInputField>(true) != null)
            {
                IconTextUpgrader.HandleSmart(field, e, bounds);
                return;
            }
            IconTextUpgrader.Handle(field, e, bounds);
        }
    }
}

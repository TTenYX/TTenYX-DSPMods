using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Full = UnityEngine.UI.Youthcat.TextGenerationSettings;
using Minimal = UnityEngine.UI.Youthcat.TextGenerationMinimalSettings;
using Vanilla = UnityEngine.TextGenerationSettings;

namespace TextBoost
{
    // Only the transient generation request changes; cloned prefabs and game setters keep their values.
    // The enlargement is expressed in screen pixels and converted with the live canvas scale, so it
    // stays visually equal after changing resolution or the UI layout pixel height.
    internal static class Display
    {
        private sealed class Binding
        {
            internal string Path; internal Control Control; internal VisibilityPolicy.Role Role;
            internal bool ContextReady, Clipped; internal InputField Input;
        }
        private static Catalog catalog;
        private static int boost;
        private static ConditionalWeakTable<Text, Binding> cache = new ConditionalWeakTable<Text, Binding>();
        private static readonly ConditionalWeakTable<Text, Binding>.CreateValueCallback create = MakeBinding;
        internal static bool Active => boost > 0;
        internal static int Boost => boost;

        internal static void Initialize(Catalog c) { catalog = c; }

        internal static void SetBoost(int pixels)
        {
            pixels = Math.Max(0, Math.Min(BoostPolicy.MaxPixels, pixels));
            if (pixels == boost) return;
            boost = pixels;
            cache = new ConditionalWeakTable<Text, Binding>();
            // A rare explicit change: redraw the candidates once instead of polling in Update.
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Text>())
            {
                if (t == null || !t.isActiveAndEnabled) continue;
                if (BoostPolicy.Candidate(BindingOf(t).Control)) t.SetDirty();
            }
        }

        internal static void Dispose()
        {
            boost = 0; catalog = null; measuring = null;
            cache = new ConditionalWeakTable<Text, Binding>();
        }

        internal static string PathOf(Transform t)
        {
            var names = new List<string>(16);
            for (; t != null; t = t.parent) names.Add(Paths.Segment(t.name));
            names.Reverse(); return "/" + string.Join("/", names);
        }
        private static Binding MakeBinding(Text text)
        {
            var path = PathOf(text.transform); var f = catalog.Match(path);
            return new Binding { Path = path, Control = f, Role = VisibilityPolicy.Classify(f) };
        }
        private static Binding BindingOf(Text t) => cache.GetValue(t, create);

        internal static int Target(Text t, int original)
        {
            if (original <= 0 || !Active || t == null) return 0;
            if (!BoostPolicy.Candidate(BindingOf(t).Control)) return 0;
            float scale = CanvasScale(t);
            if (scale <= 0f) return 0;
            int add = (int)Math.Round(boost / scale, MidpointRounding.AwayFromZero);
            if (add < 1) add = 1;
            return (int)Math.Min(BoostPolicy.MaxSize, (long)original + add);
        }

        internal static float CanvasScale(Text t)
        {
            var c = t != null ? t.canvas : null; var root = c != null ? c.rootCanvas : null;
            float s = root != null ? root.scaleFactor : 0f;
            return s > 0f && !float.IsNaN(s) && !float.IsInfinity(s) ? s : 0f;
        }

        internal static int Effective(Text t)
        {
            if (t == null) return 0;
            int n = Target(t, t.fontSize); return n == 0 ? t.fontSize : n;
        }

        internal static void ForgetText(Text __instance) { if (Active) cache.Remove(__instance); }
        internal static void ForgetGraphic(Graphic __instance) { if (Active && __instance is Text t) cache.Remove(t); }

        private static void ContextOf(Text t, Binding b)
        {
            if (b.ContextReady) return;
            b.Input = t.GetComponentInParent<InputField>(true);
            b.Clipped = t.GetComponentInParent<Mask>(true) != null || t.GetComponentInParent<RectMask2D>(true) != null || t.GetComponentInParent<ScrollRect>(true) != null;
            b.ContextReady = true;
        }

        // Text AND InputField use the same generation methods for render, caret geometry and natural size
        // queries, so a reflowing input's preferred height is never fitted back into its old Rect.
        [ThreadStatic] private static Text measuring;
        private static bool NeedMeasure => Active;
        internal readonly struct MeasureFrame
        {
            internal readonly bool Entered; internal readonly Text Previous;
            internal MeasureFrame(Text owner) { Entered = true; Previous = owner; }
        }
        internal static void BeginTextMeasure(Text __instance, out MeasureFrame __state) { __state = default; if (!NeedMeasure) return; __state = new MeasureFrame(measuring); measuring = __instance; }
        internal static void BeginInputMeasure(InputField __instance, out MeasureFrame __state) { __state = default; if (!NeedMeasure) return; __state = new MeasureFrame(measuring); measuring = __instance.textComponent; }
        internal static void EndMeasure(MeasureFrame __state) { if (__state.Entered) measuring = __state.Previous; }

        private static VisibilityPolicy.Result Choose(Text t, Font font, int original, int requested, Vector2 box, bool wraps, bool truncates, bool fit)
        {
            if (requested == 0 || requested == original) return default;
            var b = BindingOf(t); ContextOf(t, b);
            int min = 0, max = 0;
            if (fit) { min = t.resizeTextMinSize; max = t.resizeTextMaxSize; if (t.useMeshGenerator) { min = Math.Max(min, 3); max = Math.Min(max, t.fontSize * 2); } }
            return VisibilityPolicy.Plan(b.Role, original, requested, box.x, box.y, VisibilityPolicy.LineEm(font.lineHeight, font.fontSize), t.text,
                b.Input != null, b.Input != null && b.Input.multiLine, b.Clipped, wraps, truncates, fit, min, max, ReferenceEquals(t, measuring));
        }

        internal static void Mesh(Text __instance, ref Full __result)
        {
            if (!Active || __result.font == null) return;
            // Native Best Fit must keep owning the final size; disabling it would stop the game's
            // own auto-shrink and can push text out of its box. README already promises this.
            if (__result.resizeTextForBestFit) return;
            bool dynamic = __result.font.dynamic; int original = dynamic ? __result.fontSize : __instance.fontSize;
            var p = Choose(__instance, __result.font, original, Target(__instance, original), __result.generationExtents,
                __result.horizontalOverflow == HorizontalWrapMode.Wrap, __result.verticalOverflow == VerticalWrapMode.Truncate, __result.resizeTextForBestFit);
            if (p.Size <= 0) return;
            if (dynamic) __result.fontSize = p.Size;
            if (p.OpenWidth) __result.horizontalOverflow = HorizontalWrapMode.Overflow;
            if (p.OpenHeight) __result.verticalOverflow = VerticalWrapMode.Overflow;
            if (dynamic && p.Size > original && __result.use2xTexture && VisibilityPolicy.AvoidExtraSampling(p.Size, __instance.pixelsPerUnit)) __result.use2xTexture = false;
        }

        internal static void Tiny(Text __instance, ref Minimal __result)
        {
            if (!Active || __result.font == null || !__result.font.dynamic) return;
            int original = __result.fontSize;
            var p = Choose(__instance, __result.font, original, Target(__instance, original), __result.generationExtents, false, false, false);
            if (p.Size <= 0) return;
            __result.fontSize = p.Size;
            if (p.Size > original && __result.use2xTexture && VisibilityPolicy.AvoidExtraSampling(p.Size, __instance.pixelsPerUnit)) __result.use2xTexture = false;
        }

        internal static void Legacy(Text __instance, ref Vanilla __result)
        {
            if (!Active || __result.font == null) return;
            if (__result.resizeTextForBestFit) return;
            bool dynamic = __result.font.dynamic; int original = dynamic ? __result.fontSize : __instance.fontSize;
            var p = Choose(__instance, __result.font, original, Target(__instance, original), __result.generationExtents,
                __result.horizontalOverflow == HorizontalWrapMode.Wrap, __result.verticalOverflow == VerticalWrapMode.Truncate, __result.resizeTextForBestFit);
            if (p.Size <= 0) return;
            if (dynamic) __result.fontSize = p.Size; // static fonts use the pixels-per-unit hook instead
            if (p.OpenWidth) __result.horizontalOverflow = HorizontalWrapMode.Overflow;
            if (p.OpenHeight) __result.verticalOverflow = VerticalWrapMode.Overflow;
        }

        internal static void Pixels(Text __instance, ref float __result)
        {
            if (!Active) return;
            if (__instance.resizeTextForBestFit) return;
            var f = __instance.font; if (f == null || f.dynamic || f.fontSize <= 0) return;
            int original = __instance.fontSize; var rect = __instance.rectTransform.rect;
            var p = Choose(__instance, f, original, Target(__instance, original), rect.size, __instance.horizontalOverflow == HorizontalWrapMode.Wrap,
                __instance.verticalOverflow == VerticalWrapMode.Truncate, __instance.resizeTextForBestFit);
            if (p.Size > 0) __result = __result * original / p.Size;
        }

        internal static void Install(Harmony h)
        {
            Hook(h, typeof(Text), "GetMeshGenerationSettings", nameof(Mesh));
            Hook(h, typeof(Text), "GetMeshGenerationMinimalSettings", nameof(Tiny));
            Hook(h, typeof(Text), "GetGenerationSettings", nameof(Legacy));
            Hook(h, typeof(Text), "get_pixelsPerUnit", nameof(Pixels));
            MeasureHook(h, typeof(Text), "get_preferredWidth", nameof(BeginTextMeasure));
            MeasureHook(h, typeof(Text), "get_preferredHeight", nameof(BeginTextMeasure));
            MeasureHook(h, typeof(InputField), "get_preferredWidth", nameof(BeginInputMeasure));
            MeasureHook(h, typeof(InputField), "get_preferredHeight", nameof(BeginInputMeasure));
            Hook(h, typeof(Text), "OnEnable", nameof(ForgetText), true);
            Hook(h, typeof(Graphic), "OnTransformParentChanged", nameof(ForgetGraphic), true);
            Hook(h, typeof(Graphic), "OnCanvasHierarchyChanged", nameof(ForgetGraphic), true);
        }
        private static void MeasureHook(Harmony h, Type t, string getter, string enter)
        {
            var m = AccessTools.DeclaredMethod(t, getter) ?? throw new MissingMethodException(t.FullName, getter);
            h.Patch(m, prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(Display), enter)) { priority = Priority.First },
                finalizer: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(Display), nameof(EndMeasure))) { priority = Priority.Last });
        }
        private static void Hook(Harmony h, Type t, string original, string patch, bool before = false)
        {
            var method = AccessTools.DeclaredMethod(t, original) ?? throw new MissingMethodException(t.FullName, original);
            var handler = new HarmonyMethod(AccessTools.DeclaredMethod(typeof(Display), patch));
            if (before) h.Patch(method, prefix: handler); else h.Patch(method, postfix: handler);
        }
    }
}

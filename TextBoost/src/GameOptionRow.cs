using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TextBoost
{
    // Adds one row under the game's own "UI layout pixel height" slider in Options > Game.
    // It is a clone of that row, so it uses the stock track, handle, label font and hint slot,
    // and it writes this mod's single setting (no game option is touched).
    internal static class GameOptionRow
    {
        private const string RowName = "text-size-boost";
        private static readonly int[] Pixels = { 0, 2, 4, 6, 8, 10, 12 };
        private static bool warned;

        internal static void Install(Harmony harmony)
        {
            var refresh = AccessTools.DeclaredMethod(typeof(UIOptionWindow), "TempOptionToUI");
            if (refresh == null) { Warn("The options window refresh was not found; the text-size slider is not added."); return; }
            var postfix = AccessTools.DeclaredMethod(typeof(GameOptionRow), nameof(AfterRefresh));
            harmony.Patch(refresh, postfix: new HarmonyMethod(postfix));
            var language = AccessTools.Method(typeof(UIOptionWindow), "OnLanguageChange");
            if (language != null)
            {
                var languagePostfix = AccessTools.DeclaredMethod(typeof(GameOptionRow), nameof(AfterLanguageChange));
                if (languagePostfix != null) harmony.Patch(language, postfix: new HarmonyMethod(languagePostfix));
            }
        }

        private static void AfterRefresh(UIOptionWindow __instance)
        {
            // The stock window must keep working even if this row cannot be built.
            try { Ensure(__instance); } catch (Exception e) { Warn("The text-size slider could not be added: " + e.Message); }
        }

        private static void AfterLanguageChange(UIOptionWindow __instance)
        {
            // The game's language pass only refreshes its own rows; this row owns its text.
            try
            {
                var reference = __instance != null ? __instance.uiLayoutHeightComp : null;
                var row = reference != null ? reference.transform.parent : null;
                var content = row != null ? row.parent : null;
                var existing = content != null ? content.Find(RowName) : null;
                if (existing != null) Sync(existing);
            }
            catch (Exception e) { Warn("The text-size row could not be refreshed: " + e.Message); }
        }

        private static void Ensure(UIOptionWindow window)
        {
            var reference = window != null ? window.uiLayoutHeightComp : null;
            if (reference == null) return;
            var row = reference.transform.parent;
            var content = row != null ? row.parent : null;
            if (row == null || content == null) return;
            var existing = content.Find(RowName);
            if (existing != null) { Sync(existing); return; }
            var rowRect = row.GetComponent<RectTransform>();
            var clone = UnityEngine.Object.Instantiate(row.gameObject, content, false);
            clone.name = RowName;
            clone.SetActive(false); // avoid a layout warning while it is moved into place
            var rect = clone.GetComponent<RectTransform>();
            float rowY = rowRect != null ? rowRect.anchoredPosition.y : 0f;
            const float step = 40f;
            for (var i = 0; i < content.childCount; i++)
            {
                var other = content.GetChild(i) as RectTransform;
                if (other == null || other == rect || other == rowRect) continue;
                if (other.anchoredPosition.y < rowY - 10f) other.anchoredPosition = new Vector2(other.anchoredPosition.x, other.anchoredPosition.y - step);
            }
            if (rect != null) rect.anchoredPosition = new Vector2(rowRect != null ? rowRect.anchoredPosition.x : 0f, rowY - step);
            var contentRect = content as RectTransform;
            if (contentRect != null) contentRect.sizeDelta = new Vector2(contentRect.sizeDelta.x, contentRect.sizeDelta.y + step);
            Build(clone);
            clone.SetActive(true);
            Sync(clone.transform);
        }

        private static void Build(GameObject clone)
        {
            // The label is the Text on the row object itself; the child called "Text" is the stock
            // hint slot to the right of the slider, which is exactly where the notice belongs.
            StripLocalizers(clone);
            var label = clone.GetComponent<Text>();
            if (label != null) { label.text = Language.Pick("文本字号放大", "Text size boost"); label.alignment = TextAnchor.MiddleLeft; }
            var info = clone.transform.Find("Text");
            if (info != null)
            {
                var text = info.GetComponent<Text>();
                if (text != null)
                {
                    text.text = Notice();
                    text.alignment = TextAnchor.MiddleLeft;
                    text.horizontalOverflow = HorizontalWrapMode.Overflow;
                    text.verticalOverflow = VerticalWrapMode.Overflow;
                }
            }
            var slider = clone.GetComponentInChildren<Slider>(true);
            if (slider != null)
            {
                slider.minValue = 0f; slider.maxValue = Pixels.Length - 1; slider.wholeNumbers = true;
                slider.onValueChanged.RemoveAllListeners();
                slider.onValueChanged.AddListener(_ => OnSlide(slider));
            }
        }

        private static string Notice() => Language.Pick(
            "【注意：字号放大仅针对部分可放大文本有效，且放大后可能会出现文本重叠】",
            "[Note] Font scaling only applies to some scalable text, and enlarged text may overlap.");

        private static void Sync(Transform row)
        {
            // Re-apply every refresh: a surviving localization pass must never restore the stock label.
            var label = row.GetComponent<Text>();
            if (label != null) label.text = Language.Pick("文本字号放大", "Text size boost");
            var info = row.Find("Text");
            var hint = info != null ? info.GetComponent<Text>() : null;
            if (hint != null && hint.text != Notice()) hint.text = Notice();
            var slider = row.GetComponentInChildren<Slider>(true);
            if (slider == null) return;
            int index = Index(UnityEngine.Mathf.Clamp(Display.Boost, 0, BoostPolicy.MaxPixels));
            // Setting the value must not write the config back during a refresh.
            slider.onValueChanged.RemoveAllListeners();
            slider.value = index;
            slider.onValueChanged.AddListener(_ => OnSlide(slider));
            UpdateValueText(row, index);
        }

        private static void OnSlide(Slider slider)
        {
            int index = Mathf.Clamp(Mathf.RoundToInt(slider.value), 0, Pixels.Length - 1);
            Plugin.ApplyBoost(Pixels[index]);
            UpdateValueText(slider.transform.parent, index);
        }

        private static void UpdateValueText(Transform row, int index)
        {
            var value = row.Find("Slider/Handle Slide Area/Handle/Text");
            var text = value != null ? value.GetComponent<Text>() : null;
            if (text == null) return;
            text.text = Pixels[index] == 0 ? Language.Pick("关闭", "Off") : "+" + Pixels[index];
        }

        private static int Index(int pixels)
        {
            for (var i = 0; i < Pixels.Length; i++) if (Pixels[i] == pixels) return i;
            return 0;
        }

        // A cloned row can carry the game's localization component, which would overwrite our label
        // on the next language refresh. The row owns its own text, so those components are removed.
        private static void StripLocalizers(GameObject target)
        {
            foreach (var component in target.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                var name = component.GetType().Name;
                if (name.IndexOf("Localiz", StringComparison.Ordinal) >= 0 || name.IndexOf("Translate", StringComparison.Ordinal) >= 0)
                    UnityEngine.Object.Destroy(component);
            }
        }

        private static void Warn(string message)
        {
            if (warned) return;
            warned = true; Plugin.LogSource?.LogWarning(message);
        }
    }
}

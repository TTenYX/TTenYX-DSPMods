using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BlueprintPlus.BatchSettings;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.UI;
using BlueprintTweaks.FactoryUndo;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Features;

[HarmonyPatch]
internal static class BlueprintBatchSettingsFeature
{
    private const string AuxGuid = "cn.blacksnipe.dsp.Auxilaryfunction";
    private static BatchSettingsWindow _window;
    private static BuildTool_BlueprintCopy _tool;
    private static GameData _world;
    private static PlanetFactory _factory;
    private static List<BatchTarget> _targets;
    private static HashSet<int> _selected;
    private static bool _confirmedInFlight;
    private static bool _conflictWarned;
    private static float _checkAt;

    internal static bool IsOpen => _window?.IsOpen == true;

    internal static void Trigger()
    {
        try
        {
            if (!BatchEngine.Enabled || !GameMain.isRunning || DSPGame.IsMenuDemo || VFInput.inputing || UIMessageBox.TopMessage() != null) return;
            if (_window?.IsOpen == true) { Close(); return; }
            if (VFInput.onGUI || UndoManager.IgnoreAllEvents.Value) return;
            Player player = GameMain.mainPlayer;
            var build = player?.controller?.actionBuild;
            var copy = build?.blueprintCopyTool;
            PlanetFactory factory = GameMain.localPlanet?.factory;
            if (copy == null || !copy.active || (int)copy.currSelectMethod != 0 || build.blueprintMode != EBlueprintMode.Copy ||
                factory == null || copy.factory != factory || copy.selectedObjIds == null || copy.selectedObjIds.Count == 0) return;
            if (AuxShortcutPressed())
            {
                if (!_conflictWarned)
                {
                    _conflictWarned = true;
                    Tip(Loc.L("此快捷键也绑定了 AUX 蓝图设置。请重绑其中一个。", "This key also opens AUX blueprint settings. Rebind one of the shortcuts."));
                }
                return;
            }
            var selected = new HashSet<int>(copy.selectedObjIds);
            var targets = new List<BatchTarget>(selected.Count);
            foreach (int id in selected.OrderBy(id => id))
            {
                BatchTarget target = BatchTarget.Capture(factory, player, id);
                if (target != null) targets.Add(target);
            }
            if (targets.Count == 0) { Tip(Loc.L("选区没有可设置的建筑", "No applicable buildings in the selection")); return; }
            _world = GameMain.data; _factory = factory; _tool = copy; _targets = targets; _selected = selected;
            _window = new BatchSettingsWindow(targets, Preview, Close);
            _window.Show();
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Blueprint batch settings could not open: " + e);
            Close();
        }
    }

    private static bool AuxShortcutPressed()
    {
        if (!Chainloader.PluginInfos.TryGetValue(AuxGuid, out var info) || info.Instance == null || !info.Instance.enabled) return false;
        try
        {
            foreach (Type type in info.Instance.GetType().Assembly.GetTypes())
            {
                if (type.Name != "AuxConfig") continue;
                FieldInfo field = AccessTools.Field(type, "BluePrintShowWindow");
                return field?.GetValue(null) is ConfigEntry<KeyboardShortcut> key && key.Value.IsDown();
            }
        }
        catch (Exception e) { BlueprintPlusPlugin.Log.LogDebug("AUX shortcut was not observable: " + e.Message); }
        return false;
    }

    internal static void Tick()
    {
        if (!BatchEngine.Enabled) { if (_window != null) Close(); return; }
        if (_window == null) return;
        if (!ContextValid()) { Close(); return; }
        if (Time.unscaledTime < _checkAt) return;
        _checkAt = Time.unscaledTime + 0.25f;
        if (!SelectionMatches())
        {
            Close();
            Tip(Loc.L("蓝图选区已改变。请重新按快捷键打开。", "The blueprint selection changed. Use the shortcut to reopen."));
        }
    }

    private static bool ContextValid() => _window != null && BatchEngine.Enabled && GameMain.isRunning && !DSPGame.IsMenuDemo &&
        ReferenceEquals(_world, GameMain.data) && ReferenceEquals(_factory, GameMain.localPlanet?.factory) && _tool != null &&
        _tool.active && _tool.actionBuild?.blueprintMode == EBlueprintMode.Copy;

    private static bool SelectionMatches()
    {
        if (_tool?.selectedObjIds == null || _selected == null || _targets == null) return false;
        if (_selected.SetEquals(_tool.selectedObjIds)) return true;
        // The stock copy tool explicitly moved its selected -id to +id on completion.
        if (_targets.Count == _selected.Count && _targets.All(t => t.IsLive))
        {
            var migrated = new HashSet<int>(_targets.Select(t => t.Id));
            if (migrated.SetEquals(_tool.selectedObjIds))
            {
                _selected = migrated;
                if (!_confirmedInFlight) _window?.Refresh();
                return true;
            }
        }
        return false;
    }

    private static void Preview(IReadOnlyList<BatchDraft> drafts)
    {
        if (!ContextValid() || !SelectionMatches() || _confirmedInFlight || drafts.Count == 0 || UIMessageBox.TopMessage() != null) return;
        try
        {
            var copied = drafts.ToArray();
            var plan = BatchEngine.Prepare(_targets, copied, GameMain.mainPlayer);
            string details = PreviewText(plan);
            var window = _window;
            if (plan.Ready == 0)
            {
                UIMessageBox.Show(Loc.L("没有可应用的设置", "Nothing to apply"), details, Loc.L("返回", "Back"), 0);
                return;
            }
            _confirmedInFlight = true;
            UIMessageBox.Show(Loc.L("应用选区建筑设置？", "Apply settings to the selected buildings?"), details,
                Loc.L("返回", "Back"), Loc.L("应用可改项", "Apply eligible settings"), 0,
                () => _confirmedInFlight = false, () => Confirm(window, plan, copied));
        }
        catch (Exception e)
        {
            _confirmedInFlight = false;
            BlueprintPlusPlugin.Log.LogWarning("Blueprint settings preview failed: " + e);
            Tip(Loc.L("无法预览，本次没有修改建筑。", "Preview failed. No building was changed."));
        }
    }

    private static void Confirm(BatchSettingsWindow original, BatchPlan confirmed, IReadOnlyList<BatchDraft> drafts)
    {
        _confirmedInFlight = false;
        if (!ReferenceEquals(original, _window) || !ContextValid() || !SelectionMatches() || UndoManager.IgnoreAllEvents.Value)
        {
            Tip(Loc.L("选区已失效，没有修改建筑。", "The selection is no longer valid. Nothing was changed."));
            return;
        }
        try
        {
            var current = BatchEngine.Prepare(_targets, drafts, GameMain.mainPlayer);
            if (!confirmed.SameAs(current))
            {
                Tip(Loc.L("建筑或货物状态已有变化，请重新预览。", "Buildings or cargo changed. Preview the update again."));
                return;
            }
            BatchResult result = BatchEngine.Apply(current, _factory, GameMain.mainPlayer);
            BatchEngine.Record(result);
            string details = Summarize(result.Reasons);
            Tip(result.Summary + (details.Length == 0 ? "" : " · " + details));
            if (ReferenceEquals(original, _window)) Close();
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Blueprint batch settings commit failed: " + e);
            Tip(Loc.L("批量设置未完全应用，详见日志。", "Batch settings did not fully apply. See the log."));
            Close();
        }
    }

    private static string PreviewText(BatchPlan plan)
    {
        int affected = plan.Steps.Where(s => s.Reason == null).Select(s => s.Target).Distinct().Count();
        string text = Loc.L($"{affected} 个建筑 · {plan.Ready} 项可应用 · {plan.Skipped} 项跳过 · {plan.Unchanged.Count} 项已是目标值",
            $"{affected} buildings · {plan.Ready} eligible · {plan.Skipped} skipped · {plan.Unchanged.Count} already set");
        if (plan.LinkedExtra != 0) text += "\n" + Loc.L($"同叠研究站额外联动：{plan.LinkedExtra} 层", $"Additional layers in the same lab stacks: {plan.LinkedExtra}");
        string skips = Summarize(plan.Steps.Where(s => s.Reason != null).GroupBy(s => s.Reason).ToDictionary(g => g.Key, g => g.Count()));
        if (skips.Length != 0) text += "\n" + skips;
        string impact = Summarize(plan.Steps.Where(s => s.Reason == null && !string.IsNullOrEmpty(s.Impact)).GroupBy(s => s.Impact)
            .ToDictionary(g => g.Key, g => g.Count()));
        if (impact.Length != 0) text += "\n" + impact;
        return text + "\n\n" + (ModConfig.FactoryUndo?.Value == true
            ? Loc.L("Ctrl+Z 可撤销配置；不回滚库存、进度或在途订单。", "Ctrl+Z reverses settings, not inventory, progress or orders in flight.")
            : Loc.L("工厂撤销当前关闭；本次不会记入历史。", "Factory Undo is disabled. This change will not be recorded."));
    }

    private static string Summarize(IReadOnlyDictionary<string, int> counts)
    {
        string text = string.Join("\n", counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(5)
            .Select(p => p.Key + (p.Value != 1 ? " ×" + p.Value : "")));
        if (counts.Count > 5) text += "\n" + Loc.L($"另有 {counts.Count - 5} 类", $"{counts.Count - 5} more kinds");
        return text;
    }

    private static void Tip(string text) { try { UIRealtimeTip.Popup(text, false); } catch { } }

    internal static void Close()
    {
        var window = _window;
        _window = null; _confirmedInFlight = false; _targets = null; _tool = null; _world = null; _factory = null; _selected = null;
        try { window?.Dispose(); } catch (Exception e) { BlueprintPlusPlugin.Log.LogWarning("Batch window disposal: " + e.Message); }
    }

    internal static void Shutdown() { Close(); BatchTarget.Reset(); }

    [HarmonyPatch(typeof(BuildTool_BlueprintCopy), nameof(BuildTool_BlueprintCopy.EscLogic))]
    [HarmonyPrefix]
    private static bool BeforeCopyEscape()
    {
        if (_window?.IsOpen != true || VFInput.inputing || !VFInput.escape || UIMessageBox.TopMessage() != null) return true;
        if (!_window.TryDismissPopup()) Close();
        VFInput.UseEscape();
        return false;
    }
}

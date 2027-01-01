using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BlueprintPlus.Features;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.Core;

/// <summary>
/// Per-key local polling fallback for the 14 BlueprintPlus hotkeys.
///
/// R8 type-isolation rule: this file deliberately never uses `using DSPCore` and never
/// names any DSPCore type. It reads only the pure bool[] DspCoreBridge.KeyRegistered array
/// and bool debug fields, so loading/JITting it is 100% safe when DSPCore is absent.
/// </summary>
internal static class LocalHotkeyFallback
{
    private static readonly ConfigEntry<string>[] Entries = new ConfigEntry<string>[HotkeyPlan.Count];
    private static readonly KeyCombo[] Effective = new KeyCombo[HotkeyPlan.Count];
    private static readonly int[] PressBuffer = new int[HotkeyPlan.Count];
    private static readonly HashSet<string> WarnedBadValues = new HashSet<string>(StringComparer.Ordinal);
    private static readonly HashSet<string> WarnedDuplicateGroups = new HashSet<string>(StringComparer.Ordinal);

    private static readonly Action[] Callbacks =
    {
        CameraFeature.Toggle,                                   // 0
        AxisGridFeature.ToggleLongitude,                        // 1
        AxisGridFeature.ToggleLatitude,                         // 2
        AxisGridFeature.ToggleGridOffset,                       // 3
        MirrorFeature.ToggleLongitude,                          // 4
        MirrorFeature.ToggleLatitude,                           // 5
        UndoRedoFeature.Undo,                                   // 6
        UndoRedoFeature.Redo,                                   // 7
        DragRemoveFeature.Toggle,                               // 8
        BlueprintSelectionDismantleFeature.Trigger,             // 9
        BlueprintSelectAllFeature.Trigger,                      // 10
        null,                                                   // 11 handled via TryPollLocalPlantRotation
        BlueprintBatchSettingsFeature.Trigger,                  // 12
        QuickBlueprintFeature.Toggle,                           // 13
    };

    private static readonly Func<KeyCode, bool> KeyDownQuery = QueryKeyDown;

    // Isolated method so live probes can substitute synthetic key states without touching desktop input.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool QueryKeyDown(KeyCode key) => Input.GetKeyDown(key);
    private static ConfigFile _config;
    private static string _lastTickError;

    internal static void Bind(ConfigFile config)
    {
        if (config == null) return;
        Unbind();
        _config = config;
        for (int i = 0; i < HotkeyPlan.Count; i++)
        {
            Entries[i] = config.Bind(HotkeyPlan.SectionName, HotkeyPlan.Keys[i], HotkeyPlan.Defaults[i],
                new ConfigDescription(HotkeyPlan.TipsZh[i] + "\n" + HotkeyPlan.TipsEn[i]));
            RefreshSlot(i, warn: true);
        }
        _config.SettingChanged += OnSettingChanged;
        ReportNewDuplicateWarnings();
        BlueprintPlusPlugin.Log?.LogInfo(
            $"Local hotkey fallback bound: [{HotkeyPlan.SectionName}] section ({HotkeyPlan.Count} keys); per-key polling only where DSPCore did not register the key.");
    }

    internal static void Unbind()
    {
        if (_config != null)
        {
            try { _config.SettingChanged -= OnSettingChanged; } catch { }
            _config = null;
        }
        for (int i = 0; i < Entries.Length; i++) Entries[i] = null;
    }

    private static void OnSettingChanged(object sender, SettingChangedEventArgs e)
    {
        ConfigEntryBase changed = e?.ChangedSetting;
        if (changed == null) return;
        for (int i = 0; i < HotkeyPlan.Count; i++)
        {
            if (!ReferenceEquals(Entries[i], changed)) continue;
            RefreshSlot(i, warn: true);
            ReportNewDuplicateWarnings();
            return;
        }
    }

    private static void RefreshSlot(int index, bool warn)
    {
        string raw = Entries[index]?.Value;
        Effective[index] = HotkeyPlan.ResolveOrDefault(index, raw, out bool valid);
        if (!valid && warn)
        {
            string dedupKey = index + "\u001f" + (raw ?? "<null>");
            if (WarnedBadValues.Add(dedupKey))
            {
                BlueprintPlusPlugin.Log?.LogWarning(
                    $"Hotkeys.{HotkeyPlan.Keys[index]} has invalid key text '{raw}'; using default '{HotkeyPlan.Defaults[index]}' in memory (cfg value left unchanged).");
            }
        }
    }

    private static void ReportNewDuplicateWarnings()
    {
        List<string> groups = HotkeyPlan.FindDuplicateSignatures(DspCoreBridge.KeyRegistered, Effective);
        for (int i = 0; i < groups.Count; i++)
        {
            string sig = groups[i];
            if (WarnedDuplicateGroups.Add(sig))
            {
                BlueprintPlusPlugin.Log?.LogWarning(
                    $"Hotkeys duplicate combination among local-fallback keys (all still execute in order, same as DSPCore): {sig}");
            }
        }
    }

    internal static string GetEffectiveDisplay(int index)
    {
        if (index < 0 || index >= HotkeyPlan.Count) return string.Empty;
        return Effective[index].Display;
    }

    /// <summary>
    /// Pure C# summary count of how many of the 14 bindings are currently driven by
    /// local polling rather than DSPCore. Used by the shortcut guide footer.
    /// </summary>
    internal static int LocalFallbackCount()
    {
        int count = 0;
        for (int i = 0; i < HotkeyPlan.Count; i++)
            if (!DspCoreBridge.KeyRegistered[i]) count++;
        return count;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool IsGameplayInputAllowed()
    {
        // Mirrors DSPCore IsGameplayInputAllowed (UiInputField.HasInputFocus + runtime gates).
        if (VFInput.inputing) return false;
        EventSystem system = EventSystem.current;
        GameObject selected = system != null ? system.currentSelectedGameObject : null;
        InputField field = selected != null ? selected.GetComponent<InputField>() : null;
        if (field != null && field.isActiveAndEnabled && field.isFocused) return false;
        if (DSPGame.IsMenuDemo || DSPGame.IsCombatCutscene || DSPGame.LoadDemoIndex != 0) return false;
        return GameMain.isRunning && GameMain.data != null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int CurrentModifierMask()
    {
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        return HotkeyPlan.CombineModifiers(shift, ctrl, alt);
    }

    internal static void Tick()
    {
        try
        {
            // Gate first so non-gameplay frames do not even query key states.
            if (!IsGameplayInputAllowed()) return;
            int count = HotkeyPlan.PlanFrame(true, DspCoreBridge.KeyRegistered, Effective,
                CurrentModifierMask(), KeyDownQuery, PressBuffer);
            for (int n = 0; n < count; n++)
            {
                int index = PressBuffer[n];
                Action callback = Callbacks[index];
                if (callback == null) continue;
                try { callback(); }
                catch (Exception e)
                {
                    BlueprintPlusPlugin.Log?.LogWarning("Local hotkey callback " + HotkeyPlan.Keys[index] + " failed: " + e.Message);
                }
            }
        }
        catch (Exception e)
        {
            string msg = e.GetType().Name + ": " + e.Message;
            if (!string.Equals(_lastTickError, msg, StringComparison.Ordinal))
            {
                _lastTickError = msg;
                BlueprintPlusPlugin.Log?.LogWarning("Local hotkey fallback tick failed: " + msg);
            }
        }
    }

    /// <summary>
    /// Local pressed/held for hand-plant 90-degree stepping. Never called into any
    /// DSPCore handle code; also refuses if DSPCore has registered key 11.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool TryPollLocalPlantRotation(out bool pressed, out bool held)
    {
        pressed = false;
        held = false;
        if (DspCoreBridge.KeyRegistered[HotkeyPlan.PlantRotationIndex]) return false;
        if (!IsGameplayInputAllowed()) return false;
        KeyCombo combo = Effective[HotkeyPlan.PlantRotationIndex];
        int mods = CurrentModifierMask();
        bool down = Input.GetKeyDown(combo.MainKey);
        bool isHeld = Input.GetKey(combo.MainKey);
        HotkeyPlan.EvaluatePlant(true, false, combo, mods, down, isHeld, out pressed, out held);
        return true;
    }
}

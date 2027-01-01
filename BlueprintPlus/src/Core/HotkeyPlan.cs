using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlueprintPlus.Core;

/// <summary>
/// Immutable parsed hotkey: main keyboard key plus exact modifier bitmask
/// (Shift=1, Ctrl=2, Alt=4, matching DSPCore CombineKey modifier bits).
/// </summary>
internal readonly struct KeyCombo : IEquatable<KeyCombo>
{
    internal readonly KeyCode MainKey;
    internal readonly int ModifierMask;
    internal readonly string Display;

    internal KeyCombo(KeyCode mainKey, int modifierMask)
    {
        MainKey = mainKey;
        ModifierMask = modifierMask & 7;
        string prefix = string.Empty;
        if ((ModifierMask & 2) != 0) prefix += "Ctrl+";
        if ((ModifierMask & 1) != 0) prefix += "Shift+";
        if ((ModifierMask & 4) != 0) prefix += "Alt+";
        Display = prefix + mainKey.ToString();
    }

    public bool Equals(KeyCombo other) => MainKey == other.MainKey && ModifierMask == other.ModifierMask;
    public override bool Equals(object obj) => obj is KeyCombo other && Equals(other);
    public override int GetHashCode() => ((int)MainKey * 397) ^ ModifierMask;
    public override string ToString() => Display;
}

/// <summary>
/// Pure hotkey parsing, matching and scheduling logic. References only System and
/// the KeyCode enum (never Input, VFInput or DSPCore) so it is linked into offline tests.
/// </summary>
internal static class HotkeyPlan
{
    internal const int Count = 14;
    internal const int PlantRotationIndex = 11;
    internal const string SectionName = "Hotkeys";

    internal const int FooterAllDspCore = 0;
    internal const int FooterAllLocal = 1;
    internal const int FooterMixed = 2;

    // Index order == DspCoreBridge registration order == local dispatch order.
    internal static readonly string[] Keys =
    {
        "Camera",           // 0
        "LockLongitude",    // 1
        "LockLatitude",     // 2
        "GridOffset",       // 3
        "MirrorLongitude",  // 4
        "MirrorLatitude",   // 5
        "Undo",             // 6
        "Redo",             // 7
        "DragRemove",       // 8
        "DismantleSelected",// 9
        "SelectAll",        // 10
        "PlantRotate90",    // 11
        "BatchSettings",    // 12
        "QuickBlueprints",  // 13
    };

    internal static readonly string[] Defaults =
    {
        "J", "Ctrl+T", "Ctrl+G", "Ctrl+B", "Shift+T", "Shift+G",
        "Ctrl+Z", "Shift+Z", "F3", "Ctrl+X", "Alt+A", "Alt+R",
        "Ctrl+H", "Ctrl+O",
    };

    internal static readonly string[] TipsZh =
    {
        "本地回退：切换蓝图上帝视角（DSPCore 已注册该键时不生效）",
        "本地回退：锁定经度（默认 Ctrl+T 与原版开关建设无人机同键，可在 Hotkeys 节改键避开）",
        "本地回退：锁定纬度",
        "本地回退：设定网格捕捉偏移",
        "本地回退：经向镜像",
        "本地回退：纬向镜像",
        "本地回退：撤销工厂操作",
        "本地回退：重做工厂操作",
        "本地回退：切换框选拆除（先进入拆除模式）",
        "本地回退：删除蓝图选区内的建筑与植被",
        "本地回退：全选蓝图建筑、预建与装饰物/植被",
        "本地回退：手植 90° 步进（植被/矿脉，按住保持步进朝向）",
        "本地回退：蓝图选区批量设置",
        "本地回退：开关快速蓝图库",
    };

    internal static readonly string[] TipsEn =
    {
        "Local fallback: toggle blueprint god view (inactive while DSPCore has registered this key)",
        "Local fallback: lock longitude (default Ctrl+T also toggles native construction drones; rebind here to avoid that)",
        "Local fallback: lock latitude",
        "Local fallback: set grid snap offset",
        "Local fallback: mirror along longitude",
        "Local fallback: mirror along latitude",
        "Local fallback: undo factory action",
        "Local fallback: redo factory action",
        "Local fallback: toggle drag remove (enter dismantle mode first)",
        "Local fallback: dismantle selected blueprint buildings and vegetation",
        "Local fallback: select all blueprint buildings, prebuilds and decorations/vegetation",
        "Local fallback: step-rotate hand-planted vegetation/veins by 90 degrees (hold to keep step yaw)",
        "Local fallback: batch settings for blueprint selection",
        "Local fallback: toggle quick blueprint library",
    };

    /// <summary>
    /// Parses strings like "Ctrl+H", "alt+r", "F3", "LeftControl+Shift+K".
    /// Modifier tokens are Ctrl/Control, Shift, Alt (case-insensitive, Left/Right variants
    /// fold into the same modifier bit); exactly one non-modifier keyboard key is required.
    /// </summary>
    internal static bool TryParseCombo(string raw, out KeyCombo combo)
    {
        combo = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string[] parts = raw.Split(new[] { '+' }, StringSplitOptions.None);
        int mask = 0;
        int mainCount = 0;
        string mainToken = null;
        for (int i = 0; i < parts.Length; i++)
        {
            string token = parts[i].Trim();
            if (token.Length == 0) return false;
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("LeftControl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("RightControl", StringComparison.OrdinalIgnoreCase))
            {
                mask |= 2;
            }
            else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase) ||
                     token.Equals("LeftShift", StringComparison.OrdinalIgnoreCase) ||
                     token.Equals("RightShift", StringComparison.OrdinalIgnoreCase))
            {
                mask |= 1;
            }
            else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase) ||
                     token.Equals("LeftAlt", StringComparison.OrdinalIgnoreCase) ||
                     token.Equals("RightAlt", StringComparison.OrdinalIgnoreCase))
            {
                mask |= 4;
            }
            else
            {
                mainCount++;
                mainToken = token;
            }
        }

        if (mainCount != 1) return false;
        if (!Enum.TryParse<KeyCode>(mainToken, true, out KeyCode mainKey)) return false;
        if (!Enum.IsDefined(typeof(KeyCode), mainKey)) return false;
        if (IsForbiddenMainKey(mainKey)) return false;

        combo = new KeyCombo(mainKey, mask);
        return true;
    }

    internal static KeyCombo ParseDefault(int index)
    {
        if (index < 0 || index >= Defaults.Length) throw new ArgumentOutOfRangeException(nameof(index));
        TryParseCombo(Defaults[index], out KeyCombo combo);
        return combo;
    }

    internal static KeyCombo ResolveOrDefault(int index, string raw, out bool valid)
    {
        if (TryParseCombo(raw, out KeyCombo combo))
        {
            valid = true;
            return combo;
        }
        valid = false;
        return ParseDefault(index);
    }

    internal static bool IsForbiddenMainKey(KeyCode key)
    {
        if (key == KeyCode.None) return true;
        if (ModifierBit(key) != 0) return true;
        // Unity legacy input mouse buttons are Mouse0..Mouse6 (323..329).
        int v = (int)key;
        return v >= 323 && v <= 329;
    }

    internal static int ModifierBit(KeyCode key)
    {
        switch (key)
        {
            case KeyCode.LeftShift:
            case KeyCode.RightShift:
                return 1;
            case KeyCode.LeftControl:
            case KeyCode.RightControl:
                return 2;
            case KeyCode.LeftAlt:
            case KeyCode.RightAlt:
                return 4;
            default:
                return 0;
        }
    }

    internal static int CombineModifiers(bool shift, bool ctrl, bool alt)
    {
        int m = 0;
        if (shift) m |= 1;
        if (ctrl) m |= 2;
        if (alt) m |= 4;
        return m;
    }

    /// <summary>
    /// Exact DSPCore modifier matching (no extra Shift/Ctrl/Alt) and main-key press.
    /// Non-modifier keys such as a held W do not affect the match.
    /// </summary>
    internal static bool IsPress(KeyCombo combo, int currentModifiers, bool mainKeyDown)
    {
        return currentModifiers == combo.ModifierMask && mainKeyDown;
    }

    /// <summary>
    /// Fills pressIndicesOut with the callback indices (excluding index 11 plant rotation)
    /// that should fire this frame, in ascending declaration order. Zero allocation.
    /// </summary>
    internal static int PlanFrame(bool gateAllowed, bool[] keyRegistered, KeyCombo[] combos,
        int currentModifiers, Func<KeyCode, bool> getKeyDown, int[] pressIndicesOut)
    {
        if (!gateAllowed || keyRegistered == null || combos == null || getKeyDown == null || pressIndicesOut == null)
            return 0;
        int count = 0;
        int limit = Math.Min(Count, Math.Min(combos.Length, keyRegistered.Length));
        for (int i = 0; i < limit; i++)
        {
            if (i == PlantRotationIndex || keyRegistered[i]) continue;
            KeyCombo c = combos[i];
            if (currentModifiers != c.ModifierMask) continue;
            if (!getKeyDown(c.MainKey)) continue;
            if (count < pressIndicesOut.Length) pressIndicesOut[count++] = i;
        }
        return count;
    }

    internal static void EvaluatePlant(bool gateAllowed, bool dspRegistered, KeyCombo combo,
        int currentModifiers, bool mainDown, bool mainHeld, out bool pressed, out bool held)
    {
        pressed = false;
        held = false;
        if (!gateAllowed || dspRegistered) return;
        if (currentModifiers != combo.ModifierMask) return;
        pressed = mainDown;
        held = mainHeld;
    }

    /// <summary>
    /// Duplicate combination warnings among local-fallback keys only (keys where
    /// keyRegistered[i] == false). Per G4 nothing is suppressed: every matching key still
    /// executes in order; each conflicting group produces one stable signature string.
    /// </summary>
    internal static List<string> FindDuplicateSignatures(bool[] keyRegistered, KeyCombo[] combos)
    {
        var result = new List<string>();
        if (keyRegistered == null || combos == null) return result;
        var groups = new Dictionary<KeyCombo, List<int>>();
        int limit = Math.Min(Count, Math.Min(combos.Length, keyRegistered.Length));
        for (int i = 0; i < limit; i++)
        {
            if (keyRegistered[i]) continue;
            if (!groups.TryGetValue(combos[i], out List<int> list))
            {
                list = new List<int>();
                groups[combos[i]] = list;
            }
            list.Add(i);
        }
        foreach (KeyValuePair<KeyCombo, List<int>> pair in groups)
        {
            List<int> members = pair.Value;
            if (members.Count < 2) continue;
            var names = new List<string>(members.Count);
            for (int m = 0; m < members.Count; m++) names.Add(Keys[members[m]]);
            result.Add(pair.Key.Display + " (" + string.Join(", ", names) + ")");
        }
        return result;
    }

    internal static int FooterMode(int localFallbackCount)
    {
        if (localFallbackCount <= 0) return FooterAllDspCore;
        if (localFallbackCount >= Count) return FooterAllLocal;
        return FooterMixed;
    }

    internal static string SelectUnbuiltFilterNote(bool includeUnbuilt)
    {
        return includeUnbuilt ? "all-prebuilds" : "built-only";
    }
}

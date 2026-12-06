using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace AutoMiner;

internal static class ShortcutInput
{
    internal static readonly KeyboardShortcut PlaceDefault = new(KeyCode.Mouse2);
    internal static readonly KeyboardShortcut RotateDefault = new(KeyCode.R, KeyCode.LeftAlt);
    internal static readonly KeyboardShortcut PanelDefault = new(KeyCode.S, KeyCode.LeftControl);

    internal static KeyboardShortcut MigrateDefault(KeyboardShortcut existing, KeyCode oldKey, KeyboardShortcut replacement)
    {
        if (existing.MainKey != oldKey) return existing;
        foreach (var modifier in existing.Modifiers) return existing;
        return replacement;
    }

    internal static bool Down(KeyboardShortcut shortcut) => Matches(shortcut, Input.GetKeyDown, Input.GetKey);
    internal static bool Held(KeyboardShortcut shortcut) => Matches(shortcut, Input.GetKey, Input.GetKey);

    internal static bool IsRecordable(KeyCode key) => key != KeyCode.None && key != KeyCode.Escape &&
        key != KeyCode.Mouse0 && key != KeyCode.Mouse1 && key != KeyCode.AltGr &&
        key is not (KeyCode.LeftCommand or KeyCode.RightCommand or KeyCode.LeftWindows or KeyCode.RightWindows) &&
        (int)key < (int)KeyCode.JoystickButton0 && Family(key) == 0;

    internal static KeyboardShortcut FromPress(KeyCode main, Func<KeyCode, bool> held)
    {
        var modifiers = new List<KeyCode>(3);
        if (held(KeyCode.LeftControl) || held(KeyCode.RightControl)) modifiers.Add(KeyCode.LeftControl);
        if (held(KeyCode.LeftAlt) || held(KeyCode.RightAlt)) modifiers.Add(KeyCode.LeftAlt);
        if (held(KeyCode.LeftShift) || held(KeyCode.RightShift)) modifiers.Add(KeyCode.LeftShift);
        return new KeyboardShortcut(main, modifiers.ToArray());
    }

    internal static bool SameChord(KeyboardShortcut first, KeyboardShortcut second)
    {
        if (first.MainKey == KeyCode.None || first.MainKey != second.MainKey) return false;
        var a = new HashSet<KeyCode>();
        var b = new HashSet<KeyCode>();
        foreach (var modifier in first.Modifiers) a.Add(Canonical(modifier));
        foreach (var modifier in second.Modifiers) b.Add(Canonical(modifier));
        return a.SetEquals(b);
    }

    private static KeyCode Canonical(KeyCode key) => Family(key) switch
    {
        1 => KeyCode.LeftAlt,
        2 => KeyCode.LeftControl,
        4 => KeyCode.LeftShift,
        _ => key
    };

    // Match the usual modifier families exactly. Left and right Alt are equivalent,
    // but Shift+Alt+R cannot accidentally rotate an existing extractor.
    internal static bool Matches(KeyboardShortcut shortcut, Func<KeyCode, bool> trigger, Func<KeyCode, bool> held)
    {
        if (shortcut.MainKey == KeyCode.None || !trigger(shortcut.MainKey)) return false;
        var required = Family(shortcut.MainKey);
        foreach (var modifier in shortcut.Modifiers)
        {
            var family = Family(modifier);
            required |= family;
            if (family == 0 && !held(modifier)) return false;
        }
        var active = 0;
        if (held(KeyCode.LeftAlt) || held(KeyCode.RightAlt)) active |= 1;
        if (held(KeyCode.LeftControl) || held(KeyCode.RightControl)) active |= 2;
        if (held(KeyCode.LeftShift) || held(KeyCode.RightShift)) active |= 4;
        return required == active;
    }

    private static int Family(KeyCode key) => key switch
    {
        KeyCode.LeftAlt or KeyCode.RightAlt => 1,
        KeyCode.LeftControl or KeyCode.RightControl => 2,
        KeyCode.LeftShift or KeyCode.RightShift => 4,
        _ => 0
    };
}

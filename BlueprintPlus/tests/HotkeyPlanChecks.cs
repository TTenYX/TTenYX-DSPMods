using System;
using System.Collections.Generic;
using System.Linq;
using BlueprintPlus.Core;
using BlueprintPlus.UI;
using UnityEngine;

internal static class HotkeyPlanChecks
{
    internal static (int pass, int fail) Run()
    {
        int pass = 0, fail = 0;
        void Check(string name, bool ok, string detail = "")
        {
            if (ok) { pass++; Console.WriteLine($"PASS {name}" + (detail.Length > 0 ? " :: " + detail : "")); }
            else { fail++; Console.WriteLine($"FAIL {name}" + (detail.Length > 0 ? " :: " + detail : "")); }
        }

        Check("hotkey plan table dimensions", HotkeyPlan.Count == 14 && HotkeyPlan.Keys.Length == 14 &&
            HotkeyPlan.Defaults.Length == 14 && HotkeyPlan.TipsZh.Length == 14 && HotkeyPlan.TipsEn.Length == 14 &&
            HotkeyPlan.PlantRotationIndex == 11 && HotkeyPlan.SectionName == "Hotkeys");

        string[] expectedKeys =
        {
            "Camera", "LockLongitude", "LockLatitude", "GridOffset", "MirrorLongitude", "MirrorLatitude",
            "Undo", "Redo", "DragRemove", "DismantleSelected", "SelectAll", "PlantRotate90",
            "BatchSettings", "QuickBlueprints"
        };
        Check("hotkey names match registration order exactly", HotkeyPlan.Keys.SequenceEqual(expectedKeys) &&
            HotkeyPlan.Keys.Distinct().Count() == 14);

        string[] expectedDefaults =
        {
            "J", "Ctrl+T", "Ctrl+G", "Ctrl+B", "Shift+T", "Shift+G",
            "Ctrl+Z", "Shift+Z", "F3", "Ctrl+X", "Alt+A", "Alt+R", "Ctrl+H", "Ctrl+O"
        };
        Check("hotkey default strings exact", HotkeyPlan.Defaults.SequenceEqual(expectedDefaults));

        KeyCode[] expectedMain =
        {
            KeyCode.J, KeyCode.T, KeyCode.G, KeyCode.B, KeyCode.T, KeyCode.G,
            KeyCode.Z, KeyCode.Z, KeyCode.F3, KeyCode.X, KeyCode.A, KeyCode.R,
            KeyCode.H, KeyCode.O
        };
        int[] expectedMask = { 0, 2, 2, 2, 1, 1, 2, 1, 0, 2, 4, 4, 2, 2 };
        for (int i = 0; i < HotkeyPlan.Count; i++)
        {
            bool ok = HotkeyPlan.TryParseCombo(HotkeyPlan.Defaults[i], out KeyCombo c) &&
                c.MainKey == expectedMain[i] && c.ModifierMask == expectedMask[i] && c.Display == HotkeyPlan.Defaults[i];
            KeyCombo fallback = HotkeyPlan.ResolveOrDefault(i, HotkeyPlan.Defaults[i], out bool valid);
            Check($"hotkey default #{i} ({HotkeyPlan.Keys[i]}={HotkeyPlan.Defaults[i]}) parses with exact mask/display",
                ok && valid && fallback.Equals(c));
        }

        // Legal variants
        (string raw, KeyCode key, int mask, string display)[] legal =
        {
            ("control+h", KeyCode.H, 2, "Ctrl+H"),
            ("RightAlt+F3", KeyCode.F3, 4, "Alt+F3"),
            ("LeftShift + RightControl + K", KeyCode.K, 3, "Ctrl+Shift+K"),
            ("alt+shift+ctrl+f12", KeyCode.F12, 7, "Ctrl+Shift+Alt+F12"),
            ("Space", KeyCode.Space, 0, "Space"),
            ("  CTRL  +  f3  ", KeyCode.F3, 2, "Ctrl+F3"),
            ("RETURN", KeyCode.Return, 0, "Return"),
        };
        foreach (var v in legal)
        {
            bool ok = HotkeyPlan.TryParseCombo(v.raw, out KeyCombo c);
            Check($"legal key variant '{v.raw}'", ok && c.MainKey == v.key && c.ModifierMask == v.mask && c.Display == v.display,
                ok ? c.Display : "parse failed");
        }

        // Illegal values fall back to defaults without rewriting cfg text
        string[] illegal =
        {
            null, "", "   ", "Ctrl", "control", "LeftShift", "RightAlt", "Mouse0", "Mouse1", "Mouse4", "None",
            "Ctrl+A+B", "Ctrl++H", "Ctrl+", "+H", "+", "Foo", "Ctrl+Foo", "99999", "-1",
            "LeftControl+RightAlt", "Shift+Alt", "Escape++"
        };
        foreach (string bad in illegal)
        {
            bool parsed = HotkeyPlan.TryParseCombo(bad, out _);
            KeyCombo resolved = HotkeyPlan.ResolveOrDefault(12, bad, out bool valid);
            Check($"illegal key '{bad ?? "<null>"}' rejected and falls back to default",
                !parsed && !valid && resolved.Display == HotkeyPlan.Defaults[12]);
        }

        // Exact modifier matching (pressing W alongside does not pollute modifier mask)
        HotkeyPlan.TryParseCombo("Ctrl+H", out KeyCombo ctrlH);
        Check("modifier matching is exact mask (Ctrl only, not Ctrl+Shift / Ctrl+Alt / Alt)",
            HotkeyPlan.IsPress(ctrlH, HotkeyPlan.CombineModifiers(false, true, false), true) &&
            !HotkeyPlan.IsPress(ctrlH, HotkeyPlan.CombineModifiers(true, true, false), true) &&
            !HotkeyPlan.IsPress(ctrlH, HotkeyPlan.CombineModifiers(false, true, true), true) &&
            !HotkeyPlan.IsPress(ctrlH, 0, true) && !HotkeyPlan.IsPress(ctrlH, 2, false));

        KeyCombo[] DefaultCombos() => Enumerable.Range(0, HotkeyPlan.Count).Select(HotkeyPlan.ParseDefault).ToArray();
        Func<KeyCode, bool> NoneDown = _ => false;

        Check("PlanFrame returns 0 when gameplay gate is closed",
            HotkeyPlan.PlanFrame(false, new bool[14], DefaultCombos(), 2,
                k => k == KeyCode.H, new int[14]) == 0);

        // Plant rotation key (11) is never dispatched through Press callbacks
        KeyCombo[] onlyPlant = DefaultCombos();
        int[] outBuf = new int[14];
        Check("PlanFrame never emits plant rotation key 11 (polled via held/pressed path)",
            HotkeyPlan.PlanFrame(true, new bool[14], onlyPlant, onlyPlant[11].ModifierMask,
                k => k == onlyPlant[11].MainKey, outBuf) == 0);

        for (int t = 0; t < HotkeyPlan.Count; t++)
        {
            if (t == HotkeyPlan.PlantRotationIndex) continue;
            KeyCombo[] combos = DefaultCombos();
            int mods = combos[t].ModifierMask;
            KeyCode main = combos[t].MainKey;
            Func<KeyCode, bool> down = k => k == main;

            bool[] unreg = new bool[14];
            Array.Clear(unreg, 0, 14);
            unreg[t] = false;
            int nLocal = HotkeyPlan.PlanFrame(true, unreg, combos, mods, down, outBuf);
            int gotLocal = nLocal == 1 ? outBuf[0] : -1;

            bool[] reg = new bool[14];
            Array.Clear(reg, 0, 14);
            reg[t] = true;
            int nReg = HotkeyPlan.PlanFrame(true, reg, combos, mods, down, outBuf);

            // Extra modifier held must prevent firing
            int nWrongMod = HotkeyPlan.PlanFrame(true, unreg, combos, mods ^ 1, down, outBuf);
            Check($"per-key #{t} ({HotkeyPlan.Keys[t]}): local fires when unregistered, silent when DSPCore registered or modifier mismatch",
                gotLocal == t && nReg == 0 && nWrongMod == 0);
        }

        // Holding a movement key (W) does not block J (unmodified)
        int nMove = HotkeyPlan.PlanFrame(true, new bool[14], DefaultCombos(), 0,
            k => k == KeyCode.W || k == KeyCode.J, outBuf);
        Check("pressing movement key W together with J still fires J (non-modifier keys ignored by mask)",
            nMove == 1 && outBuf[0] == 0);

        // Duplicated combo on two local keys fires both in table order (no swallowing, no dedup of dispatch)
        KeyCombo[] dupCombos = DefaultCombos();
        dupCombos[6] = new KeyCombo(KeyCode.F5, 0);
        dupCombos[12] = new KeyCombo(KeyCode.F5, 0);
        int nDup = HotkeyPlan.PlanFrame(true, new bool[14], dupCombos, 0, k => k == KeyCode.F5, outBuf);
        Check("duplicate local bindings execute both callbacks in fixed table order",
            nDup == 2 && outBuf[0] == 6 && outBuf[1] == 12);

        // Partial registration: only unregistered keys run locally, in ascending index order
        bool[] partial = new bool[14];
        for (int i = 0; i < 14; i++) partial[i] = i % 2 == 0;
        KeyCombo[] sameKeyCombos = Enumerable.Range(0, HotkeyPlan.Count).Select(_ => new KeyCombo(KeyCode.J, 0)).ToArray();
        int nPartial = HotkeyPlan.PlanFrame(true, partial, sameKeyCombos, 0, _ => true, outBuf);
        var expectedPartial = Enumerable.Range(0, 14).Where(i => i != 11 && !partial[i]).ToArray();
        Check("partial DSPCore registration dispatches exactly the unregistered non-plant keys in table order",
            nPartial == expectedPartial.Length && outBuf.Take(nPartial).SequenceEqual(expectedPartial),
            string.Join(",", outBuf.Take(nPartial)));

        // EvaluatePlant matrix
        HotkeyPlan.TryParseCombo("Alt+R", out KeyCombo altR);
        HotkeyPlan.EvaluatePlant(true, true, altR, 4, true, true, out bool pDsp, out bool hDsp);
        Check("EvaluatePlant silent when DSPCore owns the key", !pDsp && !hDsp);
        HotkeyPlan.EvaluatePlant(false, false, altR, 4, true, true, out bool pGate, out bool hGate);
        Check("EvaluatePlant silent when gameplay gate closed", !pGate && !hGate);
        HotkeyPlan.EvaluatePlant(true, false, altR, 4, true, true, out bool p1, out bool h1);
        HotkeyPlan.EvaluatePlant(true, false, altR, 5, true, true, out bool p2, out bool h2);
        HotkeyPlan.EvaluatePlant(true, false, altR, 4, false, true, out bool p3, out bool h3);
        Check("EvaluatePlant pressed/held separation and exact Alt mask",
            p1 && h1 && !p2 && !h2 && !p3 && h3);

        // Duplicate warning grouping: only local-fallback keys participate
        KeyCombo[] dupForWarn = DefaultCombos();
        dupForWarn[0] = new KeyCombo(KeyCode.F5, 0);
        dupForWarn[6] = new KeyCombo(KeyCode.F5, 0);
        dupForWarn[12] = new KeyCombo(KeyCode.F5, 0);
        bool[] allLocal = new bool[14];
        List<string> groups = HotkeyPlan.FindDuplicateSignatures(allLocal, dupForWarn);
        Check("duplicate warning groups 3 local keys sharing F5 into one deterministic group",
            groups.Count == 1 && groups[0].Contains("Camera") && groups[0].Contains("Undo") && groups[0].Contains("BatchSettings") &&
            groups[0].Contains("F5"), string.Join(" ; ", groups));

        bool[] oneDsp = (bool[])allLocal.Clone();
        oneDsp[0] = true; // Camera owned by DSPCore -> excluded from local duplicate group
        List<string> groupsPartial = HotkeyPlan.FindDuplicateSignatures(oneDsp, dupForWarn);
        Check("DSPCore-registered key excluded from local duplicate warning group",
            groupsPartial.Count == 1 && !groupsPartial[0].Contains("Camera") && groupsPartial[0].Contains("Undo"));

        List<string> groupsNone = HotkeyPlan.FindDuplicateSignatures(allLocal, DefaultCombos());
        Check("default distinct keys produce zero duplicate warnings", groupsNone.Count == 0);

        Check("footer modes: 0 local -> DSPCore text, 14 local -> cfg text, partial -> mixed text",
            HotkeyPlan.FooterMode(0) == HotkeyPlan.FooterAllDspCore &&
            HotkeyPlan.FooterMode(14) == HotkeyPlan.FooterAllLocal &&
            HotkeyPlan.FooterMode(1) == HotkeyPlan.FooterMixed &&
            HotkeyPlan.FooterMode(7) == HotkeyPlan.FooterMixed &&
            HotkeyPlan.FooterMode(13) == HotkeyPlan.FooterMixed);

        Check("select-unbuilt filter mode tags", HotkeyPlan.SelectUnbuiltFilterNote(true) == "all-prebuilds" &&
            HotkeyPlan.SelectUnbuiltFilterNote(false) == "built-only");

        // Inspector 15-row mapping and divider positions
        int[] map = InspectorLayout.KeyHintBindingIndices;
        Check("inspector shortcut guide binding map has 15 rows and bijective bindings 0..13",
            map.Length == 15 && map[14] == -1 &&
            Enumerable.Range(0, 14).All(b => map.Count(x => x == b) == 1) &&
            map.Take(11).SequenceEqual(Enumerable.Range(0, 11)) &&
            map[11] == 12 && map[12] == 11 && map[13] == 13);

        Check("inspector shortcut guide dividers sit before Undo (row 6) and Plant step (row 12) only",
            InspectorLayout.GroupGap(6) == 5f && InspectorLayout.GroupGap(12) == 5f &&
            Enumerable.Range(0, 15).Count(r => InspectorLayout.GroupGap(r) != 0f) == 2 &&
            Enumerable.Range(0, 14).Where(r => r != 6 && r != 12).All(r => InspectorLayout.GroupGap(r) == 0f));

        Check("shortcut guide rows at divider boundaries map to Ctrl+Z (6) and Alt+R (11)",
            HotkeyPlan.Defaults[map[6]] == "Ctrl+Z" && HotkeyPlan.Defaults[map[12]] == "Alt+R" &&
            HotkeyPlan.Defaults[map[11]] == "Ctrl+H" && HotkeyPlan.Defaults[map[13]] == "Ctrl+O");

        return (pass, fail);
    }
}

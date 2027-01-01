using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.HotkeyFallbackProbe
{
    public sealed partial class HotkeyFallbackProbePlugin
    {
        private GameObject _gateInputGo;
        private GameObject _gatePrevSelected;
        private readonly List<int> _keyOrder = new List<int> { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 13 };

        private bool OptionsRegisteredFlag() => (bool)GetStaticField(_coreType, "OptionsRegistered");

        private int ModConfigOptionCount()
        {
            Type mc = ModAssembly().GetType("BlueprintPlus.Config.ModConfig", true);
            var field = mc.GetField("All", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            object listObj = field != null ? field.GetValue(null) : null;
            return listObj is System.Collections.ICollection col ? col.Count : -1;
        }

        private IEnumerator RunHotkeySuite()
        {
            CloseWindowsAndModes();
            VFInput.inputing = false;
            VFInput.onGUI = false;
            VFInput.inFullscreenGUI = false;
            yield return 2;

            bool dspAsm = FindAssembly("DSPCore") != null;
            Type handleType = null;
            try { handleType = Type.GetType("DSPCore.KeyBindHandle, DSPCore", false); } catch { }
            if (IsNoDspCore)
            {
                Check("R8: no DSPCore assembly loaded and KeyBindHandle type unresolvable",
                    !dspAsm && handleType == null, "dspAsm=" + dspAsm + " handleType=" + (handleType != null));
                Check("R8: KeyRegistered flags all false without DSPCore", !_keyRegistered.Any(v => v),
                    "trueCount=" + _keyRegistered.Count(v => v));
            }
            else
            {
                Check("DSPCore bridge flags reflect registration (batch, quick, options)",
                    (bool)GetStaticField(_coreType, "BatchSettingsKeyRegistered") &&
                    (bool)GetStaticField(_coreType, "QuickKeyRegistered") &&
                    (bool)GetStaticField(_coreType, "OptionsRegistered"),
                    $"batch={GetStaticField(_coreType, "BatchSettingsKeyRegistered")} quick={GetStaticField(_coreType, "QuickKeyRegistered")} options={GetStaticField(_coreType, "OptionsRegistered")}");
                Check("DSPCore settings page registered 42 options in 2 groups (41 + new select-unbuilt option)",
                    OptionsRegisteredFlag() && ModConfigOptionCount() == 42,
                    $"optionsRegistered={OptionsRegisteredFlag()} optionCount={ModConfigOptionCount()}");
            }

            bool allIsolated = true;
            string badDetail = "";
            foreach (int target in _keyOrder)
            {
                int[] before = SnapshotCalls();
                ParseChord(BindingDefaults[target], out KeyCode main, out bool shift, out bool ctrl, out bool alt);
                FireLocalTickOnce(main, shift, ctrl, alt);
                for (int j = 0; j < 14; j++)
                {
                    int delta = Calls(j) - before[j];
                    int expected = (j == target && (IsNoDspCore || !_keyRegistered[target])) ? 1 : 0;
                    if (delta != expected)
                    {
                        allIsolated = false;
                        badDetail += $"[{target}vs{j}:exp{expected}got{delta}]";
                    }
                }
            }
            Check("13 callback hotkeys dispatch exclusively to their own callback on local Tick (or stay silent under DSPCore)",
                allIsolated, allIsolated ? "all 13 keys exact (1 self, 0 others)" : badDetail);

            if (!IsNoDspCore)
            {
                Assembly coreAsm = FindAssembly("DSPCore");
                Type keyRuntime = coreAsm != null ? coreAsm.GetType("DSPCore.KeyBindRuntime", false) : null;
                Check("DSPCore KeyBindRuntime type is resolvable for DSPCore scenario",
                    coreAsm != null && keyRuntime != null,
                    "coreAsmNull=" + (coreAsm == null) + " keyRuntimeNull=" + (keyRuntime == null));
                if (coreAsm != null && keyRuntime != null)
                {
                    bool dsExact = true;
                    string dsBad = "";
                    foreach (int target in _keyOrder)
                    {
                        int[] before = SnapshotCalls();
                        ParseChord(BindingDefaults[target], out KeyCode main, out bool shift, out bool ctrl, out bool alt);
                        WithChord(main, shift, ctrl, alt, () =>
                        {
                            StaticCall(keyRuntime, "Update");
                            StaticCall(_lhfType, "Tick");
                        });
                        for (int j = 0; j < 14; j++)
                        {
                            int delta = Calls(j) - before[j];
                            int expected = j == target ? 1 : 0;
                            if (delta != expected) { dsExact = false; dsBad += $"[{target}vs{j}:exp{expected}got{delta}]"; }
                        }
                    }
                    Check("DSPCore dispatch + local Tick in the same frame never double-fire any of the 13 callbacks",
                        dsExact, dsExact ? "all 13 fired exactly once via DSPCore, 0 extra from local" : dsBad);

                    string savedUndo = HotkeyValue(6);
                    try
                    {
                        SetHotkey(6, "F5");
                        int bUndo = Calls(6);
                        FireLocalTickOnce(KeyCode.F5, false, false, false);
                        Check("Hotkeys cfg rebinding does not hijack a DSPCore-registered key",
                            Calls(6) == bUndo && HotkeyValue(6) == "F5", "delta=" + (Calls(6) - bUndo));
                    }
                    finally { SetHotkey(6, savedUndo); }

                    try
                    {
                        _keyRegistered[6] = false;
                        int bUndo = Calls(6);
                        FireLocalTickOnce(KeyCode.Z, false, true, false);
                        Check("partial DSPCore miss: local fallback drives the unregistered key while others stay skipped",
                            Calls(6) == bUndo + 1, "delta=" + (Calls(6) - bUndo));
                    }
                    finally { _keyRegistered[6] = true; }
                    {
                        int bUndo = Calls(6);
                        FireLocalTickOnce(KeyCode.Z, false, true, false);
                        Check("restored DSPCore registration immediately returns key to DSPCore only",
                            Calls(6) == bUndo, "delta=" + (Calls(6) - bUndo));
                    }
                }
            }

            if (IsNoDspCore)
            {
                int[] bMod = SnapshotCalls();
                FireLocalTickOnce(KeyCode.T, true, true, false);
                Check("exact modifier mask rejects extra Shift on Ctrl+T",
                    Calls(1) == bMod[1], "delta=" + (Calls(1) - bMod[1]));

                int bCamW = Calls(0);
                try
                {
                    FixtureInput.SetChord(KeyCode.J, false, false, false);
                    FixtureInput.HeldSet.Add(KeyCode.W);
                    StaticCall(_lhfType, "Tick");
                }
                finally { FixtureInput.Clear(); }
                Check("holding movement key W does not block unmodified J hotkey", Calls(0) == bCamW + 1,
                    "delta=" + (Calls(0) - bCamW));

                VFInput.inputing = true;
                try
                {
                    bool gateBlocked = !(bool)StaticCall(_lhfType, "IsGameplayInputAllowed");
                    int bCam = Calls(0);
                    FireLocalTickOnce(KeyCode.J, false, false, false);
                    Check("R2 gate: VFInput.inputing=true blocks local hotkey dispatch",
                        gateBlocked && Calls(0) == bCam, "gateBlocked=" + gateBlocked + " camDelta=" + (Calls(0) - bCam));
                }
                finally { VFInput.inputing = false; }

                bool fieldGateOk = false;
                string fieldDetail = "";
                try
                {
                    OpenFocusedInputFixture();
                    bool gateBlocked = !(bool)StaticCall(_lhfType, "IsGameplayInputAllowed");
                    int bCam = Calls(0);
                    FireLocalTickOnce(KeyCode.J, false, false, false);
                    fieldGateOk = gateBlocked && Calls(0) == bCam;
                    fieldDetail = "gateBlocked=" + gateBlocked + " camDelta=" + (Calls(0) - bCam) +
                        " isFocused=" + ((InputField)_gateInputGo.GetComponent(typeof(InputField))).isFocused;
                }
                catch (Exception e) { fieldDetail = e.Message; }
                finally { CloseFocusedInputFixture(); }
                Check("R2 gate: focused EventSystem InputField blocks local hotkey dispatch", fieldGateOk, fieldDetail);

                VFInput.onGUI = true;
                try
                {
                    int bSel = Calls(10);
                    bool gateAllowed = (bool)StaticCall(_lhfType, "IsGameplayInputAllowed");
                    FireLocalTickOnce(KeyCode.A, false, false, true);
                    Check("R3: non-modal HUD hover (VFInput.onGUI=true) does not block local Alt+A hotkey",
                        gateAllowed && Calls(10) == bSel + 1, "gateAllowed=" + gateAllowed + " selDelta=" + (Calls(10) - bSel));
                }
                finally { VFInput.onGUI = false; }

                string origLon = HotkeyValue(1);
                try
                {
                    SetHotkey(1, "F4");
                    int bLon = Calls(1);
                    FireLocalTickOnce(KeyCode.T, false, true, false);
                    int afterOld = Calls(1);
                    FireLocalTickOnce(KeyCode.F4, false, false, false);
                    bool firstOk = afterOld == bLon && Calls(1) == bLon + 1 && LocalDisplay(1) == "F4";

                    SetHotkey(1, "RightControl+LeftShift+K");
                    bool normOk = LocalDisplay(1) == "Ctrl+Shift+K" && HotkeyValue(1) == "RightControl+LeftShift+K";
                    int bLon2 = Calls(1);
                    FireLocalTickOnce(KeyCode.K, true, true, false);
                    int afterNew = Calls(1);
                    FireLocalTickOnce(KeyCode.K, false, true, false);
                    Check("live cfg rebinding updates memory immediately, normalizes modifiers and needs exact modifiers",
                        firstOk && normOk && afterNew == bLon2 + 1 && Calls(1) == afterNew,
                        $"firstOk={firstOk} normOk={normOk} afterNewDelta={afterNew - bLon2} missingShiftDelta={Calls(1) - afterNew} orig={origLon}");
                }
                finally { SetHotkey(1, origLon); }
                {
                    int bLon = Calls(1);
                    FireLocalTickOnce(KeyCode.T, false, true, false);
                    Check("restoring default cfg binding restores Ctrl+T hotkey", Calls(1) == bLon + 1, "delta=" + (Calls(1) - bLon));
                }

                string badNeedle = "Hotkeys.LockLongitude has invalid key text 'Ctrl'";
                int wBefore = _logCapture.CountWarning(badNeedle);
                string origUndoValue = HotkeyValue(1);
                try
                {
                    SetHotkey(1, "Ctrl");
                    bool fallbackDefault = LocalDisplay(1) == "Ctrl+T" && HotkeyValue(1) == "Ctrl";
                    int bLon = Calls(1);
                    FireLocalTickOnce(KeyCode.T, false, true, false);
                    bool firesDefault = Calls(1) == bLon + 1;
                    MethodInfo refresh = _lhfType.GetMethod("RefreshSlot", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    refresh.Invoke(null, new object[] { 1, true });
                    SetHotkey(1, "BogusInvalidToken");
                    SetHotkey(1, "Ctrl");
                    refresh.Invoke(null, new object[] { 1, true });
                    int wAfter = _logCapture.CountWarning(badNeedle);
                    Check("invalid hotkey cfg text falls back to default in memory, leaves cfg text unchanged and warns ONCE",
                        fallbackDefault && firesDefault && wAfter - wBefore == 1,
                        $"fallback={fallbackDefault} firesDefault={firesDefault} warnDelta={wAfter - wBefore} rawStill={HotkeyValue(1)}");
                }
                finally { SetHotkey(1, origUndoValue); }

                string origUndo = HotkeyValue(6), origRedo = HotkeyValue(7);
                try
                {
                    int dBefore = _logCapture.CountWarning("Hotkeys duplicate combination");
                    SetHotkey(6, "F5");
                    SetHotkey(7, "F5");
                    int dAfterSet = _logCapture.CountWarning("Hotkeys duplicate combination");
                    MethodInfo reportDup = _lhfType.GetMethod("ReportNewDuplicateWarnings", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    reportDup.Invoke(null, null);
                    reportDup.Invoke(null, null);
                    int dAfterRepeat = _logCapture.CountWarning("Hotkeys duplicate combination");
                    int bUndo = Calls(6), bRedo = Calls(7);
                    FireLocalTickOnce(KeyCode.F5, false, false, false);
                    int uDelta = Calls(6) - bUndo, rDelta = Calls(7) - bRedo;
                    Check("duplicate local bindings warn once per group and execute every conflicting callback in order",
                        dAfterSet >= dBefore + 1 && dAfterRepeat == dAfterSet && uDelta == 1 && rDelta == 1,
                        $"warnAdded={dAfterSet - dBefore} afterRepeatAdded={dAfterRepeat - dAfterSet} undoDelta={uDelta} redoDelta={rDelta}");
                }
                finally { SetHotkey(6, origUndo); SetHotkey(7, origRedo); }
            }

            yield return RunPlantRotationChecks();

            try
            {
                SetStaticField(_cameraType, "_thirdPerson", true);
                SetStaticField(_axisType, "_lockedLongitude", false);
                SetStaticField(_axisType, "_lockedLatitude", false);
                Type gridType = _axisType.GetNestedType("GridState", BindingFlags.Public | BindingFlags.NonPublic);
                if (gridType != null)
                {
                    object grid = GetStaticField(_axisType, "Grid");
                    gridType.GetField("ShouldSnap", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(grid, false);
                }
                SetStaticField(_quickType, "_visible", false);
                StaticCall(_quickType, "Shutdown");
                SetHotkey(11, "Alt+R");
            }
            catch (Exception e) { Log("hotkey state reset note: " + e.Message); }

            Check("hotkeys cfg strings are back at defaults after in-memory rebinding tests",
                Enumerable.Range(0, 14).All(i => HotkeyValue(i) == BindingDefaults[i]),
                string.Join(",", Enumerable.Range(0, 14).Where(i => HotkeyValue(i) != BindingDefaults[i]).Select(i => i + "=" + HotkeyValue(i))));
        }

        private int[] SnapshotCalls()
        {
            int[] a = new int[14];
            for (int i = 0; i < 14; i++) a[i] = Calls(i);
            return a;
        }

        private string LocalDisplay(int index) => (string)StaticCall(_lhfType, "GetEffectiveDisplay", index);

        private static void ParseChord(string chord, out KeyCode main, out bool shift, out bool ctrl, out bool alt)
        {
            string[] parts = chord.Split('+');
            main = (KeyCode)Enum.Parse(typeof(KeyCode), parts[parts.Length - 1].Trim(), true);
            shift = parts.Take(parts.Length - 1).Any(p => p.Trim().IndexOf("Shift", StringComparison.OrdinalIgnoreCase) >= 0);
            ctrl = parts.Take(parts.Length - 1).Any(p => p.Trim().IndexOf("Ctrl", StringComparison.OrdinalIgnoreCase) >= 0 || p.Trim().IndexOf("Control", StringComparison.OrdinalIgnoreCase) >= 0);
            alt = parts.Take(parts.Length - 1).Any(p => p.Trim().IndexOf("Alt", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private void OpenFocusedInputFixture()
        {
            CloseFocusedInputFixture();
            if (EventSystem.current == null) throw new Exception("EventSystem.current is null");
            _gatePrevSelected = (GameObject)GetInstanceField(EventSystem.current, "m_CurrentSelected");
            _gateInputGo = new GameObject("BptoHotkeyGateProbeInput", typeof(RectTransform), typeof(InputField));
            _gateInputGo.SetActive(true);
            var input = _gateInputGo.GetComponent<InputField>();
            SetInstanceField(input, "m_AllowInput", true);
            SetInstanceField(EventSystem.current, "m_CurrentSelected", _gateInputGo);
        }

        private void CloseFocusedInputFixture()
        {
            try
            {
                if (EventSystem.current != null)
                    SetInstanceField(EventSystem.current, "m_CurrentSelected", _gatePrevSelected);
            }
            catch { }
            _gatePrevSelected = null;
            if (_gateInputGo != null)
            {
                try { UnityEngine.Object.Destroy(_gateInputGo); } catch { }
                _gateInputGo = null;
            }
        }

        private static void PreparePlantPreviewAt(PlayerAction_Plant plant, VegeProto vp, Vector3 anchor, FieldInfo lastStep, float startYaw)
        {
            FixtureInput.Clear();
            if (plant.handVegeProtoId != vp.ID) plant.SetHandVege(vp.ID);
            plant.cursorValid = true;
            plant.castGroundPos = anchor;
            plant.castGroundPosSnapped = anchor;
            plant.handPlantPreview = null;
            lastStep.SetValue(null, -1);
            WithPlantFixture(KeyCode.R, false, false, false, () => plant.DeterminePlantPreview());
            if (plant.handPlantPreview != null) plant.handPlantPreview.lrot = startYaw;
        }

        private IEnumerator RunPlantRotationChecks()
        {
            GameSave.dontSaveToLastExit = true;
            PlayerAction_Plant plant = GameMain.mainPlayer.controller.actionPlant;
            VegeProto vp = LDB.veges.Select(1504) ?? LDB.veges.dataArray.First(v => v != null && v.ID > 0);
            Vector3 anchor = GameMain.mainPlayer.position;
            FieldInfo lastStep = _rotType.GetField("_lastStepFrame", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            SetConfigBool("PlantRotationStep", true);
            VFInput.inputing = false;

            try
            {
                plant.SetFactoryReferences();
                plant.SetHandVege(vp.ID);
                plant.cursorValid = true;
                plant.castGroundPos = anchor;
                plant.castGroundPosSnapped = anchor;
                plant.handPlantPreview = null;
                plant.DeterminePlantPreview();
                lastStep.SetValue(null, -1);

                if (IsNoDspCore)
                {
                    // Distinct starting point 0 -> press Alt+R -> 90
                    PreparePlantPreviewAt(plant, vp, anchor, lastStep, 0f);
                    float y0 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                    WithPlantFixture(KeyCode.R, alt: true, down: true, held: true, () => plant.DeterminePlantPreview());
                    float y1 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;

                    // Same-frame repeat dedups at 90
                    WithPlantFixture(KeyCode.R, alt: true, down: true, held: true, () => plant.DeterminePlantPreview());
                    float ySame = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;

                    // Advance a real frame, rebuild deterministic 90-degree preview (vanilla Update may clear cursorValid), then press again -> 180
                    WithPlantFixture(KeyCode.R, alt: false, down: false, held: false, () => { });
                    yield return null;
                    PreparePlantPreviewAt(plant, vp, anchor, lastStep, 90f);
                    WithPlantFixture(KeyCode.R, alt: true, down: true, held: true, () => plant.DeterminePlantPreview());
                    float yNext = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;

                    Check("local Alt+R steps hand-planted vegetation by 90 degrees per press without DSPCore",
                        CloseAngle(y0, 0f) && CloseAngle(y1, 90f), $"y0={y0:F1} y1={y1:F1}");
                    Check("local Alt+R dedups same-frame repeat and steps again on next-frame press",
                        CloseAngle(ySame, 90f) && CloseAngle(yNext, 180f), $"sameFrame={ySame:F1} nextPress={yNext:F1}");

                    MethodInfo postfix = ModAssembly().GetType("BlueprintPlus.Features.PlantRotationFeature", true)
                        .GetMethod("DeterminePlantPreview_Postfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

                    PreparePlantPreviewAt(plant, vp, anchor, lastStep, 12f);
                    WithPlantFixture(KeyCode.R, alt: false, down: true, held: true,
                        () => postfix.Invoke(null, new object[] { plant }));
                    float yAfterLocalPostfix = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                    Check("local plant step requires exact Alt modifier (R without Alt ignored by local postfix)",
                        CloseAngle(yAfterLocalPostfix, 12f), "lrot=" + yAfterLocalPostfix.ToString("F1"));

                    SetConfigBool("PlantRotationStep", false);
                    PreparePlantPreviewAt(plant, vp, anchor, lastStep, 0f);
                    WithPlantFixture(KeyCode.R, alt: true, down: true, held: true, () => plant.DeterminePlantPreview());
                    float yOff = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                    SetConfigBool("PlantRotationStep", true);

                    PreparePlantPreviewAt(plant, vp, anchor, lastStep, 0f);
                    VFInput.inputing = true;
                    WithPlantFixture(KeyCode.R, alt: true, down: true, held: true, () => plant.DeterminePlantPreview());
                    float yGate = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                    VFInput.inputing = false;
                    FixtureInput.Clear();
                    Check("local plant step respects PlantRotationStep toggle and R2 inputing gate",
                        CloseAngle(yOff, 0f) && CloseAngle(yGate, 0f), $"off={yOff:F1} gate={yGate:F1}");

                    string orig = HotkeyValue(11);
                    try
                    {
                        SetHotkey(11, "F6");
                        PreparePlantPreviewAt(plant, vp, anchor, lastStep, 0f);
                        WithPlantFixture(KeyCode.F6, alt: false, down: true, held: true, () => plant.DeterminePlantPreview());
                        float yF6 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                        Check("rebinding Hotkeys.PlantRotate90 to F6 immediately changes local hand-plant rotation key",
                            LocalDisplay(11) == "F6" && CloseAngle(yF6, 90f), $"display={LocalDisplay(11)} yaw={yF6:F1}");
                    }
                    finally { SetHotkey(11, orig); }
                }
                else
                {
                    object[] args = { false, false };
                    bool localRefused = !(bool)StaticCall(_lhfType, "TryPollLocalPlantRotation", args);
                    SetStaticField(_coreType, "DebugForcePlantRotationPressed", true);
                    SetStaticField(_coreType, "DebugForcePlantRotationHeld", true);
                    plant.handPlantPreview = null;
                    lastStep.SetValue(null, -1);
                    plant.DeterminePlantPreview();
                    float yDsp = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                    SetStaticField(_coreType, "DebugForcePlantRotationPressed", false);
                    SetStaticField(_coreType, "DebugForcePlantRotationHeld", false);
                    Check("DSPCore-owned Alt+R: local poller refuses and DSPCore rotation branch still steps 90 degrees",
                        localRefused && _keyRegistered[11] && CloseAngle(yDsp, 90f),
                        $"localRefused={localRefused} reg11={_keyRegistered[11]} yaw={yDsp:F1}");
                }
            }
            finally
            {
                VFInput.inputing = false;
                FixtureInput.Clear();
                SetConfigBool("PlantRotationStep", true);
                SetStaticField(_coreType, "DebugForcePlantRotationPressed", false);
                SetStaticField(_coreType, "DebugForcePlantRotationHeld", false);
                SetConfigBool("PlantRotationStep", true);
                VFInput.inputing = false;
                FixtureInput.Clear();
                CleanupPlant();
            }
            yield return 2;
        }

        private static void WithPlantFixture(KeyCode main, bool alt, bool down, bool held, Action action)
        {
            try
            {
                if (alt || down || held) FixtureInput.SetChord(main, false, false, alt, down, held);
                else FixtureInput.Clear();
                action();
            }
            finally { FixtureInput.Clear(); }
        }

        private void CleanupPlant()
        {
            try
            {
                PlayerAction_Plant plant = GameMain.mainPlayer?.controller?.actionPlant;
                if (plant == null) return;
                plant.SetHandVein(0);
                plant.SetHandVege(0);
                plant.handPlantPreview = null;
                plant.SetNoneMode();
            }
            catch { }
        }
    }
}

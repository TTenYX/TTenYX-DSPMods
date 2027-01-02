using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace AutoMiner.SelfTest
{
    public sealed partial class SelfTestPlugin
    {
        private static readonly HashSet<KeyCode> hotkeyDown = new(), hotkeyHeld = new();
        private static bool hotkeyFixture;
        private static int hotkeyFrame = -1, hotkeyLateFrame = -1;
        private Harmony hotkeyHarmony;
        private int hotkeyPhase;
        private ConfigFile hotkeyConfig;
        private byte[] hotkeyConfigBytes;
        private bool hotkeyConfigSave;
        private ConfigEntry<KeyboardShortcut> hotkeyPanelKey;
        private KeyboardShortcut hotkeyOriginalPanel;
        private object hotkeyPanel, hotkeyRecorder;

        private static string FullHotkeyPath(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');
        private static bool SameHotkeyPath(string a, string b) =>
            string.Equals(FullHotkeyPath(a), FullHotkeyPath(b), StringComparison.OrdinalIgnoreCase);

        private bool IsIsolatedHotkeyRun()
        {
            if (!string.IsNullOrEmpty(saveName)) return false;
            var game = Directory.GetParent(FullHotkeyPath(Application.dataPath));
            var root = game?.Parent;
            return root?.Parent != null && System.Guid.TryParseExact(root.Name, "N", out _) &&
                SameHotkeyPath(root.Parent.FullName, @"X:\AutoMiner-Isolated") &&
                SameHotkeyPath(game.FullName, Path.Combine(root.FullName, "game")) &&
                SameHotkeyPath(Paths.BepInExRootPath, Path.Combine(root.FullName, "TEST", "BepInEx")) &&
                SameHotkeyPath(GameConfig.gameSaveFolder, Path.Combine(root.FullName, "documents", "Dyson Sphere Program", "Save"));
        }

        // Update prepares one sample before the product's real LateUpdate. No
        // direct call to LateUpdate, shortcut matching, or a gameplay handler.
        private static void HotkeyChord(KeyCode main, bool down, params KeyCode[] modifiers)
        {
            HotkeyClear();
            foreach (var modifier in modifiers) hotkeyHeld.Add(modifier);
            if (main == KeyCode.None) return;
            hotkeyHeld.Add(main);
            if (down) hotkeyDown.Add(main);
        }

        private static void HotkeyClear()
        {
            hotkeyDown.Clear();
            hotkeyHeld.Clear();
            hotkeyFrame = Time.frameCount;
        }

        private static bool HotkeyFrameObserved => hotkeyFrame == hotkeyLateFrame && hotkeyLateFrame == Time.frameCount - 1;

        public static void ObserveHotkeyLateUpdate()
        {
            if (hotkeyFixture) hotkeyLateFrame = Time.frameCount;
        }

        private static bool CurrentHotkeySample => hotkeyFrame == Time.frameCount;
        public static bool ReplayKeyDown(KeyCode key) => hotkeyFixture ? CurrentHotkeySample && hotkeyDown.Contains(key) : Input.GetKeyDown(key);
        public static bool ReplayKeyHeld(KeyCode key) => hotkeyFixture ? CurrentHotkeySample && hotkeyHeld.Contains(key) : Input.GetKey(key);
        public static bool ReplayMouseDown(int index) => hotkeyFixture ? ReplayKeyDown((KeyCode)((int)KeyCode.Mouse0 + index)) : Input.GetMouseButtonDown(index);
        public static bool ReplayMouseHeld(int index) => hotkeyFixture ? ReplayKeyHeld((KeyCode)((int)KeyCode.Mouse0 + index)) : Input.GetMouseButton(index);
        public static bool ReplayMouseUp(int index) => !hotkeyFixture && Input.GetMouseButtonUp(index);
        public static bool ReplayAnyKeyDown() => hotkeyFixture ? CurrentHotkeySample && hotkeyDown.Count != 0 : Input.anyKeyDown;
        public static bool ReplayFocus() => hotkeyFixture || Application.isFocused;
        public static bool ReplayInScreen() => hotkeyFixture || VFInput.inScreen;
        // During action replay, the injected ground cursor is outside the HUD.
        // The real desktop pointer can still be over a UI zone even in-screen.
        public static bool ReplayOnGui() => actionFixture == null && VFInput.onGUI;
        public static bool ReplayOnGuiOperate() => actionFixture == null && VFInput.onGUIOperate;
        public static bool ReplayUiBlock() => actionFixture == null && UIBlockZone.blocked;

        public static IEnumerable<CodeInstruction> ReplaceHotkeyInput(IEnumerable<CodeInstruction> original)
        {
            var map = new Dictionary<MethodInfo, string>
            {
                [AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) })] = nameof(ReplayKeyDown),
                [AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) })] = nameof(ReplayKeyHeld),
                [AccessTools.Method(typeof(Input), nameof(Input.GetMouseButtonDown), new[] { typeof(int) })] = nameof(ReplayMouseDown),
                [AccessTools.Method(typeof(Input), nameof(Input.GetMouseButton), new[] { typeof(int) })] = nameof(ReplayMouseHeld),
                [AccessTools.Method(typeof(Input), nameof(Input.GetMouseButtonUp), new[] { typeof(int) })] = nameof(ReplayMouseUp),
                [AccessTools.PropertyGetter(typeof(UIBlockZone), nameof(UIBlockZone.blocked))] = nameof(ReplayUiBlock),
                [AccessTools.PropertyGetter(typeof(Input), nameof(Input.anyKeyDown))] = nameof(ReplayAnyKeyDown),
                [AccessTools.PropertyGetter(typeof(Application), nameof(Application.isFocused))] = nameof(ReplayFocus),
            };
            var inScreen = AccessTools.Field(typeof(VFInput), nameof(VFInput.inScreen));
            var onGui = AccessTools.Field(typeof(VFInput), nameof(VFInput.onGUI));
            var onGuiOperate = AccessTools.Field(typeof(VFInput), nameof(VFInput.onGUIOperate));
            var instructions = original.ToList();
            var replaced = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.operand is MethodInfo method && instruction.opcode == OpCodes.Call && map.TryGetValue(method, out var replay))
                {
                    instruction.operand = AccessTools.Method(typeof(SelfTestPlugin), replay);
                }
                else if (instruction.opcode == OpCodes.Ldsfld && (Equals(instruction.operand, inScreen) ||
                    Equals(instruction.operand, onGui) || Equals(instruction.operand, onGuiOperate)))
                {
                    var replacement = Equals(instruction.operand, inScreen) ? nameof(ReplayInScreen) :
                        Equals(instruction.operand, onGui) ? nameof(ReplayOnGui) : nameof(ReplayOnGuiOperate);
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(SelfTestPlugin), replacement);
                }
                else continue;
                ++replaced;
            }
            if (replaced == 0) throw new InvalidOperationException("AM replay found no original input instruction");
            return instructions;
        }

        private void StartHotkeyReplay()
        {
            if (!IsIsolatedHotkeyRun() || !GameMain.sandboxToolsEnabled || DSPGame.IsMenuDemo || !string.IsNullOrEmpty(DSPGame.LoadFile))
                throw new InvalidOperationException("AM replay requires the private in-memory sandbox");
            var withoutCore = !AppDomain.CurrentDomain.GetAssemblies().Any(a =>
                    (a.GetName().Name ?? "").StartsWith("DSPCore", StringComparison.OrdinalIgnoreCase)) &&
                !Chainloader.PluginInfos.Keys.Any(k => k.IndexOf("DSPCore", StringComparison.OrdinalIgnoreCase) >= 0);
            Record("hotkey DSPCore absent", withoutCore, "neither loaded assembly nor BepInEx plugin; sandbox with AM only");
            if (!withoutCore) throw new InvalidOperationException("DSPCore was loaded in the standalone replay");

            var plugin = (BaseUnityPlugin)AutoMinerInstance();
            var cfg = plugin.Config;
            if (!SameHotkeyPath(Path.GetDirectoryName(cfg.ConfigFilePath), Paths.ConfigPath))
                throw new InvalidOperationException("AM replay cannot write a non-private configuration");
            hotkeyPanelKey = (ConfigEntry<KeyboardShortcut>)LiveField(plugin, "openPanel");
            var rotate = (ConfigEntry<KeyboardShortcut>)LiveField(plugin, "turn");
            hotkeyOriginalPanel = hotkeyPanelKey.Value;
            Record("hotkey standalone panel and rotation bindings", hotkeyOriginalPanel.Serialize() == "Q + LeftControl" &&
                rotate.Value.Serialize() == "R + LeftAlt", $"panel={hotkeyOriginalPanel}; rotate={rotate.Value}");
            hotkeyConfigBytes = File.ReadAllBytes(cfg.ConfigFilePath);
            hotkeyConfigSave = cfg.SaveOnConfigSet;
            hotkeyConfig = cfg;
            cfg.SaveOnConfigSet = false;
            hotkeyPanel = LiveField(plugin, "panel");
            SetPanelRequest(false);
            LiveCall(hotkeyPanel, "CloseAtCross");
            var shortcut = ResolveType("AutoMiner.ShortcutInput");
            var recorder = ResolveType("AutoMiner.ShortcutRecorder");
            var mod = plugin.GetType();
            hotkeyHarmony = new Harmony(Guid + ".StandaloneHotkeyReplay");
            var transpiler = new HarmonyMethod(typeof(SelfTestPlugin), nameof(ReplaceHotkeyInput));
            foreach (var method in new[] { AccessTools.Method(shortcut, "Pressed"), AccessTools.Method(shortcut, "IsHeld"),
                AccessTools.Method(recorder, "Poll"), AccessTools.Method(mod, "PanelControlsAvailable"),
                AccessTools.PropertyGetter(mod, "PanelInputAllowed"), AccessTools.PropertyGetter(mod, "PointerAvailable"),
                AccessTools.Method(mod, "QueueCanRun"), AccessTools.Method(mod, "BatchCanOperate") })
                hotkeyHarmony.Patch(method ?? throw new MissingMethodException("AM hotkey input site"), transpiler: transpiler);
            hotkeyHarmony.Patch(AccessTools.Method(mod, "TryTurn"), transpiler: transpiler);
            hotkeyHarmony.Patch(AccessTools.Method(mod, "LateUpdate"),
                postfix: new HarmonyMethod(typeof(SelfTestPlugin), nameof(ObserveHotkeyLateUpdate)), transpiler: transpiler);
            hotkeyFixture = true;
            Logger.LogInfo($"[selftest] AM hotkeys replay input and background focus; original focus={Application.isFocused}, inScreen={VFInput.inScreen}");
        }

        private bool HotkeyPanelAt(bool open)
        {
            var main = LiveField(hotkeyPanel, "main") as Component;
            return (bool)LiveProp(hotkeyPanel, "IsOpen") == open &&
                (main != null && main.gameObject.activeInHierarchy) == open;
        }

        private bool HotkeyRecording => (bool)LiveProp(hotkeyPanel, "CapturingShortcut");

        private void CheckHotkeyPanel(string name, bool open)
        {
            var observed = HotkeyFrameObserved;
            var panelOk = HotkeyPanelAt(open);
            Record(name, observed && panelOk, $"lateUpdate={observed}; expected open={open}; visible state agrees={panelOk}");
        }

        private void RunHotkeys()
        {
            GameSave.dontSaveToLastExit = true;
            switch (hotkeyPhase)
            {
                case 0:
                    StartHotkeyReplay();
                    HotkeyChord(KeyCode.Q, true);
                    break;
                case 1:
                    CheckHotkeyPanel("hotkey no panel on plain Q", false);
                    HotkeyChord(KeyCode.Q, true, KeyCode.LeftAlt);
                    break;
                case 2:
                    CheckHotkeyPanel("hotkey Alt+Q does not open panel", false);
                    HotkeyChord(KeyCode.Q, true, KeyCode.LeftControl, KeyCode.LeftShift);
                    break;
                case 3:
                    CheckHotkeyPanel("hotkey extra modifier blocks panel", false);
                    HotkeyChord(KeyCode.Q, true, KeyCode.LeftControl);
                    break;
                case 4:
                    CheckHotkeyPanel("hotkey Ctrl+Q opens visible panel", true);
                    HotkeyChord(KeyCode.Q, false, KeyCode.LeftControl);
                    break;
                case 5:
                    CheckHotkeyPanel("hotkey hold does not repeat panel toggle", true);
                    LiveCall(hotkeyPanel, "TogglePin");
                    HotkeyClear();
                    break;
                case 6:
                    HotkeyChord(KeyCode.Q, true, KeyCode.RightControl);
                    break;
                case 7:
                    CheckHotkeyPanel("hotkey Ctrl+Q preserves pinned panel", true);
                    LiveCall(hotkeyPanel, "TogglePin");
                    HotkeyClear();
                    break;
                case 8:
                    HotkeyChord(KeyCode.Q, true, KeyCode.RightControl);
                    break;
                case 9:
                    CheckHotkeyPanel("hotkey Right Ctrl+Q closes unpinned panel", false);
                    HotkeyChord(KeyCode.Q, true, KeyCode.LeftControl);
                    break;
                case 10:
                    if (!HotkeyPanelAt(true)) throw new InvalidOperationException("panel not visible for binding capture");
                    LiveCall(hotkeyPanel, "OpenSettings");
                    var settings = (Component)LiveField(hotkeyPanel, "settings");
                    if (settings == null || !settings.gameObject.activeInHierarchy)
                        throw new InvalidOperationException("settings not visible for binding capture");
                    hotkeyRecorder = LiveField(settings, "recorder");
                    // Arm the actual recorder without moving the desktop mouse.
                    // LateUpdate polls capture, commits on release, and uses the new binding.
                    LiveCall(hotkeyRecorder, "Begin", hotkeyPanelKey);
                    HotkeyClear();
                    break;
                case 11:
                    HotkeyChord(KeyCode.R, true, KeyCode.LeftAlt); // Already owned by rotation.
                    break;
                case 12:
                    HotkeyClear();
                    break;
                case 13:
                    Record("hotkey recorder rejects conflicting Alt+R", HotkeyFrameObserved && HotkeyRecording &&
                        hotkeyPanelKey.Value.Serialize() == hotkeyOriginalPanel.Serialize() &&
                        !string.IsNullOrWhiteSpace((string)LiveProp(hotkeyRecorder, "Message")), "panel stays bound to Ctrl+Q");
                    HotkeyChord(KeyCode.F8, true, KeyCode.RightControl);
                    break;
                case 14:
                    Record("hotkey recorder waits to commit until release", HotkeyFrameObserved && HotkeyRecording &&
                        hotkeyPanelKey.Value.Serialize() == hotkeyOriginalPanel.Serialize(), "held Ctrl+F8 not yet committed");
                    HotkeyClear();
                    break;
                case 15:
                    Record("hotkey recorder commits Ctrl+F8", HotkeyFrameObserved && !HotkeyRecording &&
                        hotkeyPanelKey.Value.Serialize() == "F8 + LeftControl" && HotkeyPanelAt(true),
                        $"after release panel={hotkeyPanelKey.Value}");
                    HotkeyChord(KeyCode.Q, true, KeyCode.LeftControl);
                    break;
                case 16:
                    CheckHotkeyPanel("hotkey old chord stops after rebind", true);
                    HotkeyChord(KeyCode.F8, true, KeyCode.LeftControl);
                    break;
                case 17:
                    CheckHotkeyPanel("hotkey rebound chord immediately closes panel", false);
                    hotkeyPanelKey.Value = hotkeyOriginalPanel;
                    HotkeyClear();
                    break;
                default:
                    if (RunHotkeyActions()) Finish(fail == 0);
                    return;
            }
            ++hotkeyPhase;
        }

        private void CleanupHotkeys()
        {
            hotkeyFixture = false;
            if (hotkeyHarmony == null && hotkeyConfig == null) return;
            HotkeyClear();
            try
            {
                if (hotkeyRecorder != null) LiveCall(hotkeyRecorder, "Cancel");
                if (hotkeyConfig != null)
                {
                    hotkeyPanelKey.Value = hotkeyOriginalPanel;
                    Record("hotkey private config unchanged", hotkeyConfigBytes.SequenceEqual(File.ReadAllBytes(hotkeyConfig.ConfigFilePath)),
                        "temporary bindings changed only in memory");
                }
            }
            catch (Exception ex) { Record("hotkey config cleanup", false, ex.ToString()); }
            finally
            {
                if (hotkeyConfig != null) hotkeyConfig.SaveOnConfigSet = hotkeyConfigSave;
                hotkeyConfig = null;
                try { hotkeyHarmony?.UnpatchSelf(); }
                catch (Exception ex) { Record("hotkey input cleanup", false, ex.ToString()); }
                hotkeyHarmony = null;
            }
        }
    }
}

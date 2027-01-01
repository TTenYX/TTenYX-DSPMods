using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        [ThreadStatic] private static bool _quickEscapePressed;

        // Replace only the raw key edge inside native VFInput.OnUpdate. The real
        // typing gate and promotion to delayedEscape still execute on both samples.
        private static IEnumerable<CodeInstruction> QuickEscapeInput(IEnumerable<CodeInstruction> instructions)
        {
            var down = AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
            var pulse = AccessTools.Method(typeof(LiveProbePlugin), nameof(QuickEscapeDown));
            int sites = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(down)) { instruction.operand = pulse; sites++; }
                yield return instruction;
            }
            if (sites != 1) throw new InvalidOperationException($"VFInput.OnUpdate has {sites} raw Escape sample sites");
        }

        public static bool QuickEscapeDown(KeyCode key) => key == KeyCode.Escape && _quickEscapePressed;

        private readonly struct QuickEscapeTrace
        {
            internal readonly bool Focused, Raw, VisibleBeforeDelay, Delayed, Consumed, Paused;
            internal bool NativeTookIt => Raw && VisibleBeforeDelay && !Delayed && Consumed && !Paused;

            internal QuickEscapeTrace(bool focused, bool raw, bool visibleBeforeDelay, bool delayed, bool consumed, bool paused)
            {
                Focused = focused;
                Raw = raw;
                VisibleBeforeDelay = visibleBeforeDelay;
                Delayed = delayed;
                Consumed = consumed;
                Paused = paused;
            }

            public override string ToString() => $"focus={Focused} raw={Raw} beforeDelay={VisibleBeforeDelay} " +
                $"delayed={Delayed} consumed={Consumed} paused={Paused}";
        }

        private static QuickEscapeTrace QuickEscape(Type feature, PlayerAction_Build build, bool updateWindows = false)
        {
            var root = UIRoot.instance;
            var main = GameMain.instance;
            if (main == null || !GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.inOtherScene || GameMain.mainPlayer.respawning ||
                GameMain.isPaused || GameMain.isFullscreenPaused || root.uiGame.escMenu.active)
                throw new InvalidOperationException("Esc fixture needs an unpaused playable sandbox");

            var sample = AccessTools.DeclaredMethod(typeof(VFInput), nameof(VFInput.OnUpdate));
            var uiEscape = AccessTools.DeclaredMethod(typeof(UIRoot), "EscapeInputLogic");
            var gameUi = AccessTools.DeclaredMethod(typeof(UIGame), "_OnUpdate");
            var pausing = AccessTools.DeclaredMethod(typeof(GameMain), "PausingInputLogic");
            var inputTap = new Harmony("TTenYX.DSP.BlueprintPlus.LiveProbe.QuickEscape");
            var buttons = VFInput.axis_button;
            var chords = VFInput.axis_combine_key;
            bool esc = VFInput.escape, delayed = VFInput.delayedEscape, inputing = VFInput.inputing;
            try
            {
                // The native tool can ResetAllAxes, so only expose throwaway arrays.
                VFInput.axis_button = new VFInput.InputAxis(buttons.length);
                VFInput.axis_combine_key = new VFInput.InputAxis(chords.length);
                VFInput.escape = VFInput.delayedEscape = false;
                VFInput.UpdateGameStates();
                bool focused = VFInput.inputing;
                inputTap.Patch(sample, transpiler: new HarmonyMethod(AccessTools.Method(typeof(LiveProbePlugin), nameof(QuickEscapeInput))));
                _quickEscapePressed = true;
                sample.Invoke(null, null);
                _quickEscapePressed = false;
                bool raw = VFInput.escape;

                // Drive the native early consumers, then both invocations of the
                // native pause entry. Never call BlueprintPlus's Escape handler directly.
                uiEscape.Invoke(root, null);
                build.EscLogic();
                if (updateWindows) gameUi.Invoke(root.uiGame, null);
                pausing.Invoke(main, null); // This sample still has no delayed edge.
                bool beforeDelay = GetStatic<bool>(feature, "Active");
                // Native paste can decrement the use counter in Close/ResetAllAxes;
                // the following input sample can decrement it again. Capture it here.
                bool earlyConsumed = VFInput.axis_button.useCounter[5] > 0 && !VFInput.escape;
                sample.Invoke(null, null); // Release; only an unconsumed press is promoted.
                bool reachedDelay = VFInput.delayedEscape;
                pausing.Invoke(main, null);
                return new QuickEscapeTrace(focused, raw, beforeDelay, reachedDelay,
                    (earlyConsumed || VFInput.axis_button.useCounter[5] > 0) && !VFInput.escape && !VFInput.delayedEscape, GameMain.isPaused);
            }
            finally
            {
                // In the pinned case the native Pause is expected. Observe the flag,
                // then resume before Unity can execute a paused tick or show a menu.
                if (GameMain.isPaused) GameMain.Resume();
                _quickEscapePressed = false;
                VFInput.escape = esc;
                VFInput.delayedEscape = delayed;
                VFInput.inputing = inputing;
                VFInput.axis_button = buttons;
                VFInput.axis_combine_key = chords;
                inputTap.UnpatchSelf();
            }
        }

        private IEnumerable<int> QuickEscapeChecks(Type feature, Type shelf, UIGame game, PlayerAction_Build build, int selectedObject, string path)
        {
            bool Active() => GetStatic<bool>(feature, "Active");
            bool Pinned() => GetStatic<bool>(feature, "Pinned");
            var browser = game.blueprintBrowser;
            byte[] saved = ExportQuick(shelf);

            // The caller has just canceled native paste. The next idle Esc must
            // close only the settings pane, then a further press can close the shelf.
            QuickClick(QuickNode(QuickGear));
            yield return 4;
            bool settingsWereOpen = QuickSettingsVisible();
            var settingsOnly = QuickEscape(feature, build, updateWindows: true);
            yield return 4;
            Check("quick idle Escape closes settings before the unpinned shelf and does not pause",
                settingsWereOpen && settingsOnly.Raw && settingsOnly.VisibleBeforeDelay && settingsOnly.Delayed &&
                settingsOnly.Consumed && !settingsOnly.Paused && !QuickSettingsVisible() && Active() && !Pinned() &&
                ExportQuick(shelf).SequenceEqual(saved), settingsOnly.ToString());
            var idle = QuickEscape(feature, build, updateWindows: true);
            yield return 5;
            Check("quick with no settings or native action Escape closes the idle unpinned shelf without pausing",
                idle.Raw && idle.VisibleBeforeDelay && idle.Delayed && idle.Consumed && !idle.Paused && !Pinned() &&
                !Active() && !GameObject.Find("BlueprintPlus.QuickBlueprintWindow") && !GameMain.isPaused && !game.escMenu.active &&
                !browser.active && ExportQuick(shelf).SequenceEqual(saved), idle.ToString());
            if (!Active()) DispatchQuickChord();
            yield return 4;

            GameMain.mainPlayer.controller.OpenBlueprintCopyMode(false);
            yield return 5;
            var copy = build.blueprintCopyTool;
            copy.selectedObjIds.Add(selectedObject);
            copy.RefreshBlueprintData();
            bool hadCopy = copy.active && copy.selectedObjIds.Contains(selectedObject);
            var clearCopy = QuickEscape(feature, build);
            yield return 4;
            bool clearedCopy = copy.active && copy.selectedObjIds.Count == 0 && build.blueprintMode == EBlueprintMode.Copy && Active();
            var leaveCopy = QuickEscape(feature, build);
            yield return 4;
            Check("quick Escape leaves the unpinned shelf open while native copy clears its selection then exits",
                hadCopy && clearCopy.NativeTookIt && clearedCopy && leaveCopy.NativeTookIt && !copy.active &&
                build.blueprintMode == EBlueprintMode.None && Active() && !Pinned(), $"clear: {clearCopy}; exit: {leaveCopy}");

            QuickClick(QuickSlot(4));
            yield return 5;
            bool wasPicking = browser.active && GetStatic<int>(feature, "Picking") == 4;
            var pick = QuickEscape(feature, build, updateWindows: true);
            yield return 5;
            Check("quick native blueprint selection consumes Escape before the unpinned shelf",
                wasPicking && pick.NativeTookIt && !browser.active && Active() && !Pinned() &&
                GetStatic<int>(feature, "Picking") == -1 && ExportQuick(shelf).SequenceEqual(saved), pick.ToString());

            game.OpenBlueprintBrowser();
            yield return 4;
            QuickLibraryItem(browser, path).button.onClick.Invoke();
            yield return 4;
            var events = EventSystem.current;
            var field = browser.inspector.shortTextInput;
            var priorSelection = events.currentSelectedGameObject;
            try
            {
                events.SetSelectedGameObject(field.gameObject);
                yield return 3;
                bool focused = field.isActiveAndEnabled && events.currentSelectedGameObject == field.gameObject;
                var typing = QuickEscape(feature, build, updateWindows: true);
                Check("quick the real input-field focus suppresses the native Escape edge before shelf or pause handling",
                    focused && typing.Focused && !typing.Raw && !typing.Delayed && !typing.Consumed && !typing.Paused &&
                    typing.VisibleBeforeDelay && Active() && browser.active && browser.inspector.active, typing.ToString());
            }
            finally
            {
                if (events.currentSelectedGameObject == field.gameObject) events.SetSelectedGameObject(priorSelection);
                if (browser.active) game.ShutBlueprintBrowser();
            }
            yield return 4;

            QuickClick(QuickNode(QuickGear));
            yield return 4;
            bool settingsBeforeModal = QuickSettingsVisible();
            int responses = 0;
            var modal = UIMessageBox.Show("Quick Library Probe", "This temporary modal is canceled by native Escape.", "OK", 0, () => responses++);
            try
            {
                yield return 4;
                bool shown = modal != null && UIMessageBox.TopMessage() == modal;
                var dialog = QuickEscape(feature, build);
                Check("quick native modal consumes Escape once before either the unpinned main window or settings",
                    shown && dialog.NativeTookIt && responses == 1 && UIMessageBox.TopMessage() == null && Active() && !Pinned() &&
                    settingsBeforeModal && QuickSettingsVisible(), dialog.ToString());
            }
            finally { if (modal != null && UIMessageBox.TopMessage() == modal) UIMessageBox.CloseTopMessage(); }
            yield return 4;

            CloseQuickSettings();
            QuickClick(QuickNode("QuickPin"));
            yield return 4;
            QuickClick(QuickNode(QuickGear));
            yield return 4;
            settingsWereOpen = QuickSettingsVisible();
            settingsOnly = QuickEscape(feature, build, updateWindows: true);
            yield return 4;
            Check("quick idle Escape also closes settings before native pause when the main shelf is pinned",
                settingsWereOpen && settingsOnly.Raw && settingsOnly.VisibleBeforeDelay && settingsOnly.Delayed &&
                settingsOnly.Consumed && !settingsOnly.Paused && !QuickSettingsVisible() && Active() && Pinned() &&
                ExportQuick(shelf).SequenceEqual(saved), settingsOnly.ToString());
            var pinned = QuickEscape(feature, build, updateWindows: true);
            yield return 4;
            Check("quick pinned idle shelf yields Escape to native pause without clearing its visibility or bindings",
                pinned.Raw && pinned.VisibleBeforeDelay && pinned.Delayed && pinned.Consumed && pinned.Paused && Pinned() &&
                Active() && !GameMain.isPaused && !game.escMenu.active && ExportQuick(shelf).SequenceEqual(saved), pinned.ToString());

            QuickClick(QuickNode(QuickGear));
            yield return 4;
            settingsWereOpen = QuickSettingsVisible();
            bool hiddenOnPause;
            try
            {
                GameMain.Pause();
                yield return 4;
                hiddenOnPause = GameMain.isPaused && !Active() && !QuickSettingsVisible();
            }
            finally { if (GameMain.isPaused) GameMain.Resume(); }
            yield return 4;
            Check("quick native pause hides both panes and safely restores only the pinned shelf on resume",
                settingsWereOpen && hiddenOnPause && !GameMain.isPaused && Active() && Pinned() && !QuickSettingsVisible() &&
                ExportQuick(shelf).SequenceEqual(saved));
            QuickClick(QuickNode("QuickPin"));
            yield return 4;
        }
    }
}

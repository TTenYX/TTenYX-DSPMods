using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        private void RunSelectAllInputChecks()
        {
            var mod = ModAssembly();
            var cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            var runtime = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            var utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            var factory = GameMain.localPlanet.factory;
            var build = GameMain.mainPlayer.controller.actionBuild;
            var copy = build.blueprintCopyTool;
            bool hasBuildings = ReplayObjectIds(factory, prebuild: false).Count != 0 || ReplayObjectIds(factory, prebuild: true).Count != 0;
            if (hasBuildings) throw new InvalidOperationException("pure decoration input test requires a factory without buildings");
            int tree = Enumerable.Range(1, Math.Min(factory.vegeCursor, factory.vegePool.Length) - 1)
                .First(id => factory.vegePool[id].id == id && factory.vegePool[id].original &&
                    (bool)StaticCall(runtime, "IsCopyableVegetation", factory.vegePool[id]));
            VegeProto railingProto = LDB.veges.Select(1504);
            var snapshot = Activator.CreateInstance(ModType(mod, "BlueprintPlus.Decoration.DecorationVegetationSnapshot"));
            var pos = factory.vegePool[tree].pos;
            Set("ProtoId", (short)railingProto.ID);
            Set("ModelIndex", (short)railingProto.ModelIndex);
            Set("Pos", pos);
            Set("Rot", Maths.SphericalRotation(pos, 0f));
            Set("Scl", Vector3.one);
            int railing = (int)StaticCall(runtime, "RestoreVegetation", factory, snapshot);
            if (!LiveVege(factory, railing)) throw new InvalidOperationException("holographic railing fixture was not planted");
            int expected = CountLiveCopyable(factory, runtime);
            bool gui = VFInput.onGUI, fullscreen = VFInput.inFullscreenGUI, input = VFInput.inputing;
            bool featureWasOn = ConfigBoolValue(cfg, "BlueprintSelectAll");
            var patch = new Harmony("TTenYX.DSP.BlueprintPlus.LiveProbe.SelectAllInput");
            try
            {
                StaticCall(utils, "InitTool", copy);
                build.blueprintMode = EBlueprintMode.Copy;
                copy._Open();
                copy.DetermineSegment();
                Clear();

                // Feed a chord into the real DSPCore matching/dispatch path without sending desktop input.
                var core = BepInEx.Bootstrap.Chainloader.PluginInfos["org.dspmodding.dspcore"].Instance.GetType().Assembly;
                var keyRuntime = ModType(core, "DSPCore.KeyBindRuntime");
                var tap = new HarmonyMethod(AccessTools.Method(typeof(LiveProbePlugin), nameof(SelectAllFixtureInput)));
                patch.Patch(AccessTools.DeclaredMethod(keyRuntime, "CurrentModifiers"), transpiler: tap);
                patch.Patch(AccessTools.DeclaredMethod(keyRuntime, "IsTriggered"), transpiler: tap);
                VFInput.onGUI = true;
                VFInput.inFullscreenGUI = VFInput.inputing = false;
                StaticCall(keyRuntime, "Update");
                bool altOk = CheckSelection(out string alt);
                var firstClipboard = build.blueprintClipboard;
                InvokeUxaSelectAll();
                bool sameFrameDedup = firstClipboard != null && ReferenceEquals(firstClipboard, build.blueprintClipboard);
                Check("default Alt+A dispatch selects a pure railing and natural-vegetation blueprint over HUD", altOk && sameFrameDedup,
                    alt + " sameFrameDedup=" + sameFrameDedup);
                Clear();
                VFInput.inputing = true;
                StaticCall(keyRuntime, "Update");
                bool typingBlocked = IsEmpty();
                VFInput.inputing = false;
                VFInput.inFullscreenGUI = true;
                StaticCall(keyRuntime, "Update");
                bool fullscreenBlocked = IsEmpty();
                VFInput.inFullscreenGUI = false;
                copy.currSelectMethod = BuildTool_BlueprintCopy.SelectMethod.Add;
                StaticCall(keyRuntime, "Update");
                bool dragBlocked = IsEmpty() && copy.currSelectMethod == BuildTool_BlueprintCopy.SelectMethod.Add;
                copy.currSelectMethod = BuildTool_BlueprintCopy.SelectMethod.None;
                Check("all-select chord leaves selection unchanged while typing, in a full-screen UI, or dragging",
                    typingBlocked && fullscreenBlocked && dragBlocked, $"typing={typingBlocked} fullscreen={fullscreenBlocked} drag={dragBlocked}");

                // Exercise the real optional UXA action, independent of the player's UXA on/off preference.
                InvokeUxaSelectAll();
                bool uxaOk = CheckSelection(out string uxaDetail);
                Check("UXAssist select-all action includes vegetation and railings in the same blueprint", uxaOk, uxaDetail);
                Clear();
                SetConfigBoolValue(cfg, "BlueprintSelectAll", false);
                InvokeUxaSelectAll();
                Check("UXAssist selection remains unchanged when the BlueprintPlus all-select feature is off", IsEmpty());
            }
            finally
            {
                patch.UnpatchSelf();
                VFInput.onGUI = gui;
                VFInput.inFullscreenGUI = fullscreen;
                VFInput.inputing = input;
                SetConfigBoolValue(cfg, "BlueprintSelectAll", featureWasOn);
                copy.ClearSelection();
                if (copy.active) copy._Close();
                build.blueprintMode = EBlueprintMode.None;
                StaticCall(runtime, "RemoveVegetation", factory, railing);
            }

            void Set(string name, object value) => snapshot.GetType().GetField(name).SetValue(snapshot, value);
            int[] Selected() => (int[])StaticCall(runtime, "GetSelectedVegetationIds");
            void Clear()
            {
                copy.ClearSelection();
                copy.ClearPreSelection();
                copy.RefreshBlueprintData();
                copy.DeterminePreviews();
            }
            bool IsEmpty() => copy.selectedObjIds.Count == 0 && Selected().Length == 0 && BlueprintData.IsNullOrEmpty(build.blueprintClipboard);
            bool CheckSelection(out string detail)
            {
                var ids = Selected();
                var clipboard = build.blueprintClipboard;
                BlueprintBuilding[] entries = BlueprintData.IsNullOrEmpty(clipboard) ? Array.Empty<BlueprintBuilding>()
                    : BlueprintData.CreateNew(clipboard.ToBase64String()).buildings;
                int plants = entries.Count(entry => (bool)StaticCall(runtime, "IsPlaceholder", entry));
                bool railingCopied = ids.Contains(railing) && entries.Any(e => e.parameters?.Length == 4 && e.parameters[0] == railingProto.ID);
                int treeProto = factory.vegePool[tree].protoId;
                bool treeCopied = ids.Contains(tree) && entries.Any(e => e.parameters?.Length == 4 && e.parameters[0] == treeProto);
                detail = $"built={copy.selectedObjIds.Count} pending={copy.preSelectObjIds.Count} selected={ids.Length}/{expected} wire={plants}/{expected} railing={railingCopied} natural={treeCopied}";
                return copy.selectedObjIds.Count == 0 && copy.preSelectObjIds.Count == 0 && ids.Length == expected && plants == expected &&
                    railingCopied && treeCopied;
            }
        }

        private static void InvokeUxaSelectAll()
        {
            var uxa = BepInEx.Bootstrap.Chainloader.PluginInfos["org.soardev.uxassist"].Instance.GetType().Assembly;
            StaticCall(ModType(uxa, "UXAssist.Functions.FactoryFunctions"), "SelectAllBuildingsInBlueprintCopy");
        }

        private static IEnumerable<CodeInstruction> SelectAllFixtureInput(IEnumerable<CodeInstruction> instructions)
        {
            var held = AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) });
            var down = AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
            var getHeld = AccessTools.Method(typeof(LiveProbePlugin), nameof(SelectAllFixtureHeld));
            var getDown = AccessTools.Method(typeof(LiveProbePlugin), nameof(SelectAllFixtureDown));
            var code = instructions.ToList();
            int replaced = 0;
            foreach (var instruction in code)
            {
                if (instruction.Calls(held)) instruction.operand = getHeld;
                else if (instruction.Calls(down)) instruction.operand = getDown;
                else continue;
                replaced++;
            }
            if (replaced == 0) throw new InvalidOperationException("DSPCore input fixture did not locate a real Unity input call");
            return code;
        }

        public static bool SelectAllFixtureHeld(KeyCode key) => key == KeyCode.LeftAlt;
        public static bool SelectAllFixtureDown(KeyCode key) => key == KeyCode.A;
    }
}

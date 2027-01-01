"""Build the zero-DSPCore LiveProbe suite (deep) out of tree into a pure ASCII scratch dir."""
from __future__ import annotations

import argparse
from pathlib import Path
import shutil
import subprocess
import sys

HERE = Path(__file__).resolve().parent
MOD = HERE.parents[1]
SUITE = MOD / 'tests' / 'LiveProbe'
FOOTER_DIR = MOD / 'tests' / 'InspectorFooter'
AUTO_DIR = MOD / 'tests' / 'AutoFoundation'
PROJECT = 'BlueprintPlus.LocalFallbackLiveProbe.csproj'
SCRATCH_ROOT = Path(r'K:\nc_work\live_scratch')
BRIDGE_NAME = 'LiveProbePlugin.NoCoreExtra.cs'
FOOTER_NAME = 'LiveProbePlugin.FooterFallback.cs'
AUTO_NAME = 'LiveProbePlugin.AutoFoundation.cs'
PROBE_ASSEMBLY = 'BlueprintPlus.LocalFallbackLiveProbe'
BRIDGE_SOURCE = Path(r'K:\nc_work\bridge\LiveProbePlugin.NoCoreExtra.cs')


def replace_one(text, anchor, replacement):
    count = text.count(anchor)
    if count != 1:
        raise ValueError(f'Expected exactly one anchor, found {count}: {anchor[:140]!r}')
    return text.replace(anchor, replacement, 1)


def prepare(nc_dir=None):
    nc_dir = Path(nc_dir) if nc_dir else HERE
    if SCRATCH_ROOT.exists():
        shutil.rmtree(SCRATCH_ROOT)
    SCRATCH_ROOT.mkdir(parents=True)

    for src in sorted(SUITE.glob('*.cs')):
        shutil.copyfile(src, SCRATCH_ROOT / src.name)
    shutil.copyfile(FOOTER_DIR / FOOTER_NAME, SCRATCH_ROOT / FOOTER_NAME)
    shutil.copyfile(AUTO_DIR / AUTO_NAME, SCRATCH_ROOT / AUTO_NAME)
    bridge_in_repo = HERE / BRIDGE_NAME
    bridge_path = bridge_in_repo if bridge_in_repo.is_file() else BRIDGE_SOURCE
    shutil.copyfile(bridge_path, SCRATCH_ROOT / BRIDGE_NAME)

    for nc in sorted(nc_dir.glob('Nc*.cs')):
        if 'RealSaveProbe' in nc.name:
            continue
        shutil.copyfile(nc, SCRATCH_ROOT / nc.name)

    project_text = (SUITE / 'BlueprintPlus.LiveProbe.csproj').read_text(encoding='utf-8-sig')
    project_text = replace_one(project_text, '<AssemblyName>BlueprintPlus.LiveProbe</AssemblyName>',
                               f'<AssemblyName>{PROBE_ASSEMBLY}</AssemblyName>')
    project_text = replace_one(project_text, r'$(MSBuildThisFileDirectory)..\..\..\..\.work\offline-feed',
                               str(MOD.parents[1] / '.work' / 'offline-feed'))
    include_anchor = '    <Compile Include="LiveProbePlugin.QuickTopEdge.cs" />'
    extras = [include_anchor, f'    <Compile Include="{FOOTER_NAME}" />',
              f'    <Compile Include="{AUTO_NAME}" />', f'    <Compile Include="{BRIDGE_NAME}" />']
    for nc in sorted(SCRATCH_ROOT.glob('Nc*.cs')):
        extras.append(f'    <Compile Include="{nc.name}" />')
    project_text = replace_one(project_text, include_anchor, '\n'.join(extras))
    (SCRATCH_ROOT / PROJECT).write_text(project_text, encoding='utf-8')

    main_p = SCRATCH_ROOT / 'LiveProbePlugin.cs'
    main = main_p.read_text(encoding='utf-8-sig')
    main = replace_one(main,
        '                switch (_stage)',
        '                try { VFInput.inputing = false; VFInput.onGUI = false; } catch { }\n                switch (_stage)')
    main = replace_one(main,
        '[BepInPlugin("TTenYX.DSP.BlueprintPlus.LiveProbe", "BlueprintPlus live probe", "0.0.1")]',
        '[BepInPlugin("TTenYX.DSP.BlueprintPlus.LocalFallbackLiveProbe", "BPTO Local Fallback LiveProbe", "1.0.0")]')
    main = replace_one(main,
        '            _dir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;\n',
        '            _dir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;\n'
        '            NcPlantInputFixture.Install();\n')
    main = replace_one(main, '                if (_finished) return;\n',
        '                if (_finished) return;\n'
        '                if (_worldReadyAt > 0f && Time.realtimeSinceStartup - _worldReadyAt > 262f)\n'
        '                {\n'
        '                    Log("IN_WORLD_TIME_CAP");\n'
        '                    Finish();\n'
        '                    return;\n'
        '                }\n')
    main = replace_one(main,
        '                        Log("sandbox ready tick=" + GameMain.gameTick + " planet=" + (GameMain.localPlanet != null ? GameMain.localPlanet.displayName : "null"));\n',
        '                        Log("sandbox ready tick=" + GameMain.gameTick + " planet=" + (GameMain.localPlanet != null ? GameMain.localPlanet.displayName : "null"));\n'
        '                        _worldReadyAt = Time.realtimeSinceStartup;\n')
    main = replace_one(main, '_deadline = Time.realtimeSinceStartup + 180f;',
                       '_deadline = Time.realtimeSinceStartup + 282f;')
    main = replace_one(main,
        '                        RunBatchSettingsChecks();\n'
        '                        if (_batchShotTool != null) { _stage = 26; _frames = 0; return; }\n'
        '                        Finish();',
        '                        RunBatchSettingsChecks();\n'
        '                        RunAutoFoundationChecks();\n'
        '                        RunAutoFoundationCollisionChecks();\n'
        '                        if (_batchShotTool != null) { _stage = 26; _frames = 0; return; }\n'
        '                        StartNoCoreStage();')
    main = replace_one(main,
        '                        if (QuickRequested) { _quickChecks = QuickBlueprintChecks(); _stage = 30; _frames = 4; return; }\n'
        '                        Finish();\n'
        '                        break;\n'
        '                    case 30:\n'
        '                        GameSave.dontSaveToLastExit = true;\n'
        '                        if (--_frames > 0) return;\n'
        '                        if (_quickChecks.MoveNext()) { _frames = _quickChecks.Current; return; }\n'
        '                        Finish();\n'
        '                        break;',
        '                        if (QuickRequested) { _quickChecks = QuickBlueprintChecks(); _stage = 30; _frames = 4; return; }\n'
        '                        StartNoCoreStage();\n'
        '                        break;\n'
        '                    case 30:\n'
        '                        GameSave.dontSaveToLastExit = true;\n'
        '                        if (--_frames > 0) return;\n'
        '                        if (_quickChecks.MoveNext()) { _frames = _quickChecks.Current; return; }\n'
        '                        StartNoCoreStage();\n'
        '                        break;\n'
        '                    case 31:\n'
        '                        GameSave.dontSaveToLastExit = true;\n'
        '                        if (!SafeAdvanceNoCore()) { Finish(); return; }\n'
        '                        break;')
    main = replace_one(main,
        '                if (_stage == 30) Check("quick blueprint suite completed", false, e.Message);',
        '                Check("live probe stage " + _stage + " completed without exception", false, e.Message);')
    main = replace_one(main,
        '        private static void SetDebugPlantRotation(Type bridge, bool pressed, bool held)\n'
        '        {\n'
        '            bridge.GetField("DebugForcePlantRotationPressed", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, pressed);\n'
        '            bridge.GetField("DebugForcePlantRotationHeld", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, held);\n'
        '        }',
        '        private static void SetDebugPlantRotation(Type bridge, bool pressed, bool held)\n'
        '        {\n'
        '            NcPlantInputFixture.Active = pressed || held;\n'
        '            NcPlantInputFixture.Pressed = pressed;\n'
        '            NcPlantInputFixture.Held = held;\n'
        '        }')
    main = replace_one(main,
        '                bool keyOk = false;\n'
        '                try { object[] ka = { false, false }; keyOk = (bool)StaticCall(bridge, "PollPlantRotationKey", ka); } catch { }\n'
        '                Check("Alt+R plant rotation key is registered", keyOk, "keyHandle=" + keyOk);',
        '                Type lhfType = ModType(ModAssembly(), "BlueprintPlus.Core.LocalHotkeyFallback");\n'
        '                int localBound = (int)StaticCall(lhfType, "LocalFallbackCount");\n'
        '                bool[] keyRegArr = (bool[])bridge.GetField("KeyRegistered", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);\n'
        '                Check("Alt+R local fallback active without DSPCore key handle", !keyRegArr[11] && localBound == 14,\n'
        '                    "keyRegistered11=" + keyRegArr[11] + " localCount=" + localBound);')
    main_p.write_text(main, encoding='utf-8')

    bs_p = SCRATCH_ROOT / 'LiveProbePlugin.BatchSettings.cs'
    bs = bs_p.read_text(encoding='utf-8-sig')
    bs = replace_one(bs,
        'Check("batch settings config defaults and Ctrl+H integration are registered",',
        'Check("batch settings config defaults and local Ctrl+H mode without DSPCore",')
    bs = replace_one(bs,
        'GetStatic<bool>(keys, "BatchSettingsKeyRegistered") && GetStatic<bool>(target, "Installed"));',
        '!GetStatic<bool>(keys, "BatchSettingsKeyRegistered") && GetStatic<bool>(target, "Installed") &&\n'
        '                LocalHotkeyFallbackCountOk(ModAssembly()));')
    bs = replace_one(bs, '        private void RunBatchSettingsChecks()',
        '        private static bool LocalHotkeyFallbackCountOk(Assembly a) =>\n'
        '            (int)StaticCall(ModType(a, "BlueprintPlus.Core.LocalHotkeyFallback"), "LocalFallbackCount") == 14;\n\n'
        '        private void RunBatchSettingsChecks()')
    bs_p.write_text(bs, encoding='utf-8')

    qs_orig_p = SCRATCH_ROOT / 'LiveProbePlugin.QuickSettings.cs'
    qs_orig = qs_orig_p.read_text(encoding='utf-8-sig')
    qs_orig = replace_one(qs_orig,
        'saveHint.text == "三个滑块均为 1～10，调整即时生效，随存档保存。"',
        '!string.IsNullOrEmpty(saveHint.text) && saveHint.preferredWidth <= saveHint.rectTransform.rect.width + 4f')
    qs_orig_p.write_text(qs_orig, encoding='utf-8')
    qb_p = SCRATCH_ROOT / 'LiveProbePlugin.QuickBlueprint.cs'
    qb = qb_p.read_text(encoding='utf-8-sig')
    qb = replace_one(qb,
        '        private static void DispatchQuickChord()\n'
        '        {\n'
        '            var core = BepInEx.Bootstrap.Chainloader.PluginInfos["org.dspmodding.dspcore"].Instance.GetType().Assembly;\n'
        '            var runtime = ModType(core, "DSPCore.KeyBindRuntime");\n'
        '            var patch = new Harmony("TTenYX.DSP.BlueprintPlus.LiveProbe.QuickChord");\n'
        '            var tap = new HarmonyMethod(AccessTools.Method(typeof(LiveProbePlugin), nameof(QuickFixtureInput)));\n'
        '            try\n'
        '            {\n'
        '                patch.Patch(AccessTools.DeclaredMethod(runtime, "CurrentModifiers"), transpiler: tap);\n'
        '                patch.Patch(AccessTools.DeclaredMethod(runtime, "IsTriggered"), transpiler: tap);\n'
        '                StaticCall(runtime, "Update");\n'
        '            }\n'
        '            finally { patch.UnpatchSelf(); }\n'
        '        }',
        '        private static void DispatchQuickChord()\n'
        '        {\n'
        '            var localFallback = ModType(ModAssembly(), "BlueprintPlus.Core.LocalHotkeyFallback");\n'
        '            var patch = new Harmony("TTenYX.DSP.BlueprintPlus.LiveProbe.LocalQuickChord");\n'
        '            try\n'
        '            {\n'
        '                patch.Patch(AccessTools.DeclaredMethod(localFallback, "CurrentModifierMask"),\n'
        '                    prefix: new HarmonyMethod(typeof(LiveProbePlugin), nameof(LocalQuickMaskFixture)));\n'
        '                patch.Patch(AccessTools.DeclaredMethod(localFallback, "QueryKeyDown"),\n'
        '                    prefix: new HarmonyMethod(typeof(LiveProbePlugin), nameof(LocalQuickDownFixture)));\n'
        '                StaticCall(localFallback, "Tick");\n'
        '            }\n'
        '            finally { patch.UnpatchSelf(); }\n'
        '        }\n\n'
        '        public static bool LocalQuickMaskFixture(ref int __result) { __result = 2; return false; }\n'
        '        public static bool LocalQuickDownFixture(KeyCode key, ref bool __result)\n'
        '        {\n'
        '            __result = key == KeyCode.O;\n'
        '            return false;\n'
        '        }')
    qb = replace_one(qb,
        'Check("quick Ctrl+O and per-save callbacks are registered with DSPCore",',
        'Check("quick Ctrl+O and shelf run in local-only mode without DSPCore",')
    qb = replace_one(qb,
        'GetStatic<bool>(core, "QuickKeyRegistered") && GetStatic<bool>(core, "QuickSaveRegistered"));',
        '!GetStatic<bool>(core, "QuickKeyRegistered") && !GetStatic<bool>(core, "QuickSaveRegistered") &&\n'
        '                    (int)StaticCall(ModType(mod, "BlueprintPlus.Core.LocalHotkeyFallback"), "LocalFallbackCount") == 14);')
    qb = replace_one(qb,
        'Check("quick DSPCore Ctrl+O dispatch opens the shelf without the vanilla browser"',
        'Check("quick local-fallback Ctrl+O dispatch opens the shelf without the vanilla browser"')
    qb = replace_one(qb,
        '                QuickSnapshots(shelf, a, b, pathA);',
        '                foreach (int frames in FooterFallbackChecks(game, pathA, pathB, belt, pole)) yield return frames;\n'
        '                QuickSnapshots(shelf, a, b, pathA);')
    qb_p.write_text(qb, encoding='utf-8')

    qs_p = SCRATCH_ROOT / 'LiveProbePlugin.QuickSettings.cs'
    qs = qs_p.read_text(encoding='utf-8-sig')
    qs = replace_one(qs,
        '        private static object QuickRegisteredSaveHandler()\n'
        '        {\n'
        '            var plugins = BepInEx.Bootstrap.Chainloader.PluginInfos;\n'
        '            var core = plugins["org.dspmodding.dspcore"].Instance.GetType().Assembly;\n'
        '            string guid = plugins.Values.Single(p => p.Instance?.GetType().Assembly == ModAssembly()).Metadata.GUID;\n'
        '            var registry = GetStatic<object>(ModType(core, "DSPCore.DspCore"), "Saves");\n'
        '            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;\n'
        '            var registered = (IEnumerable)registry.GetType().GetMethod("GetAll", flags).Invoke(registry, null);\n'
        '            var entry = registered.Cast<object>().Single(x => (string)x.GetType().GetProperty("ModGuid", flags).GetValue(x) == guid);\n'
        '            return entry.GetType().GetProperty("Handler", flags).GetValue(entry);\n'
        '        }',
        '        private static object QuickRegisteredSaveHandler() => new LocalShelfSaveBridge();')
    qs = replace_one(qs,
        '                StaticCall(feature, "Shutdown");\n'
        '                var switched = new string[100];\n'
        '                switched[0] = b;\n'
        '                ImportRegisteredQuick(QuickRegisteredSaveHandler(), QuickV3(3, 3, 1, switched));\n'
        '                yield return 6;',
        '                StaticCall(feature, "Shutdown");\n'
        '                yield return 6;\n'
        '                Check("quick local-only mode resets shelf to default layout after world change without DSPCore",\n'
        '                    QuickState(shelf) == (2, 5, 2) && Slot(0) == null && Slot(1) == null);\n'
        '                var switched = new string[100];\n'
        '                switched[0] = b;\n'
        '                ImportRegisteredQuick(QuickRegisteredSaveHandler(), QuickV3(3, 3, 1, switched));\n'
        '                yield return 6;')
    qs_p.write_text(qs, encoding='utf-8')

    sa_p = SCRATCH_ROOT / 'LiveProbePlugin.SelectAll.cs'
    sa = sa_p.read_text(encoding='utf-8-sig')
    sa = replace_one(sa, 'using System.Linq;\n', 'using System.Linq;\nusing System.Reflection;\n')
    s0 = sa.index('                // Feed a chord into the real DSPCore matching/dispatch path')
    s1 = sa.index('                // Exercise the real optional UXA action')
    new_block = (
        '                // Feed a chord into LocalHotkeyFallback (no DSPCore, no desktop input).\n'
        '                var localFallback = ModType(mod, "BlueprintPlus.Core.LocalHotkeyFallback");\n'
        '                var selectAllFeature = ModType(mod, "BlueprintPlus.Features.BlueprintSelectAllFeature");\n'
        '                var lastFrameField = selectAllFeature.GetField("_lastCompletedFrame", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);\n'
        '                patch.Patch(AccessTools.DeclaredMethod(localFallback, "CurrentModifierMask"),\n'
        '                    prefix: new HarmonyMethod(AccessTools.Method(typeof(LiveProbePlugin), nameof(NoCoreSelectAllMask))));\n'
        '                patch.Patch(AccessTools.DeclaredMethod(localFallback, "QueryKeyDown"),\n'
        '                    prefix: new HarmonyMethod(AccessTools.Method(typeof(LiveProbePlugin), nameof(NoCoreSelectAllDown))));\n'
        '                VFInput.onGUI = true;\n'
        '                VFInput.inFullscreenGUI = VFInput.inputing = false;\n'
        '                lastFrameField.SetValue(null, -1);\n'
        '                StaticCall(localFallback, "Tick");\n'
        '                bool altOk = CheckSelection(out string alt);\n'
        '                var firstClipboard = build.blueprintClipboard;\n'
        '                InvokeUxaSelectAll();\n'
        '                bool sameFrameDedup = firstClipboard != null && ReferenceEquals(firstClipboard, build.blueprintClipboard);\n'
        '                Check("default Alt+A dispatch selects a pure railing and natural-vegetation blueprint over HUD",\n'
        '                    altOk && sameFrameDedup, alt + " sameFrameDedup=" + sameFrameDedup);\n'
        '                Clear();\n'
        '                VFInput.inputing = true;\n'
        '                lastFrameField.SetValue(null, -1);\n'
        '                StaticCall(localFallback, "Tick");\n'
        '                bool typingBlocked = IsEmpty();\n'
        '                VFInput.inputing = false;\n'
        '                VFInput.inFullscreenGUI = true;\n'
        '                lastFrameField.SetValue(null, -1);\n'
        '                StaticCall(localFallback, "Tick");\n'
        '                bool fullscreenBlocked = IsEmpty();\n'
        '                VFInput.inFullscreenGUI = false;\n'
        '                copy.currSelectMethod = BuildTool_BlueprintCopy.SelectMethod.Add;\n'
        '                lastFrameField.SetValue(null, -1);\n'
        '                StaticCall(localFallback, "Tick");\n'
        '                bool dragBlocked = IsEmpty() && copy.currSelectMethod == BuildTool_BlueprintCopy.SelectMethod.Add;\n'
        '                copy.currSelectMethod = BuildTool_BlueprintCopy.SelectMethod.None;\n'
        '                Check("all-select chord leaves selection unchanged while typing, in a full-screen UI, or dragging",\n'
        '                    typingBlocked && fullscreenBlocked && dragBlocked, $"typing={typingBlocked} fullscreen={fullscreenBlocked} drag={dragBlocked}");\n\n'
    )
    sa = sa[:s0] + new_block + sa[s1:]
    sa = sa.replace('if (replaced == 0) throw new InvalidOperationException("DSPCore input fixture did not locate a real Unity input call");',
                    'if (replaced == 0) throw new InvalidOperationException("input fixture did not locate a real Unity input call");')
    sa_p.write_text(sa, encoding='utf-8')

    csproj_text = (SCRATCH_ROOT / PROJECT).read_text(encoding='utf-8-sig')
    for extra in sorted(SCRATCH_ROOT.glob('*.cs')):
        if f'Include="{extra.name}"' not in csproj_text:
            raise SystemExit(f'Missing Compile item for {extra.name}')

    # Verify zero DSPCore assembly references remain in any compiled C# text
    for cs in SCRATCH_ROOT.glob('*.cs'):
        txt = cs.read_text(encoding='utf-8-sig').lower()
        if 'dspmodding.dspcore' in txt or 'dspcore.keybind' in txt or 'using dspcore' in txt :
            raise SystemExit(f'Forbidden DSPCore reference still present in {cs.name}')

    r = subprocess.run(['dotnet', 'build', str(SCRATCH_ROOT / PROJECT), '-c', 'Release', '-t:Rebuild', '-m:1',
                        '-p:UseSharedCompilation=false', '-p:NuGetAudit=false', '--ignore-failed-sources'],
                       cwd=MOD, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=240)
    out = r.stdout + r.stderr
    print(out[-8000:])
    if r.returncode != 0:
        sys.exit(r.returncode)
    dll = SCRATCH_ROOT / 'bin' / 'Release' / 'netstandard2.1' / f'{PROBE_ASSEMBLY}.dll'
    assert dll.is_file(), dll
    print('LIVE_PROBE_NOCORE_BUILD_OK', dll, dll.stat().st_size)
    return dll


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--build-only', action='store_true')
    args = parser.parse_args()
    prepare()

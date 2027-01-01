using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.Probe;

[BepInPlugin("TTenYX.DSP.BlueprintPlus.Probe", "BlueprintPlus.Probe", "0.0.1")]
public sealed class ProbePlugin : BaseUnityPlugin
{
    private const int Seed = 62931853;
    private int _stage;
    private int _frames;
    private float _deadline;
    private int _menuWaited;
    private int _preMenuFrames;
    private string _dir;
    private GameDesc _desc;
    private BlueprintData _sampleBlueprint;
    private string _mirrorSigA;
    private RectTransform _ghostShotRoot;

    private void Awake()
    {
        _dir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
        Logger.LogInfo("BlueprintPlus probe awake dir=" + _dir);
    }

    private void Update()
    {
        try
        {
            if (Time.realtimeSinceStartup > _deadline && _deadline > 0f)
            {
                Log("TIMEOUT stage=" + _stage);
                Finish();
                return;
            }

            switch (_stage)
            {
                case 0:
                    if (++_preMenuFrames % 180 == 0)
                    {
                        UIMessageBox pmTop = UIMessageBox.TopMessage();
                        Log("pre-menu wait: dbDone=" + VFPreload.dbDone + " uiMainMenuActive=" +
                            (UIRoot.instance != null && UIRoot.instance.uiMainMenu != null && UIRoot.instance.uiMainMenu.active) +
                            " topMessage=" + (pmTop != null && pmTop.m_TitleText != null ? pmTop.m_TitleText.text : "none"));
                    }
                    if (!TryMenuReady()) return;
                    if (++_menuWaited < 30) return;
                    Log("menu ready");
                    try
                    {
                        UIMessageBox top0 = UIMessageBox.TopMessage();
                        if (top0 != null)
                        {
                            string mt = top0.m_TitleText != null ? top0.m_TitleText.text : "";
                            string mb = top0.m_MessageText != null ? top0.m_MessageText.text : "";
                            Log("MENU NOTICE title=[" + mt + "] body=[" + mb.Replace("\n", "\\n") + "]");
                            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "probe-mainmenu-notice.png"));
                            _stage = 90;
                            _frames = 0;
                            return;
                        }
                        Log("MENU NOTICE none");
                    }
                    catch (Exception e) { Log("menu notice check failed: " + e.GetType().Name); }
                    _launchSandbox();
                    break;

                case 90:
                    if (++_frames < 20) return;
                    UIMessageBox.CloseAllMessage();
                    _launchSandbox();
                    break;

                case 1:
                    GameSave.dontSaveToLastExit = true;
                    if (!GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.data == null || GameMain.mainPlayer == null ||
                        GameMain.data.localLoadedPlanetFactory == null || GameMain.gameTick < 2)
                        return;
                    Log("sandbox ready");
                    _stage = 2;
                    _frames = 0;
                    break;

                case 2:
                    GameSave.dontSaveToLastExit = true;
                    UIMessageBox.CloseAllMessage();
                    if (++_frames < 20) return;
                    Log("opening blueprint browser");
                    UIRoot.instance.uiGame.OpenBlueprintBrowser();
                    _stage = 3;
                    _frames = 0;
                    break;

                case 3:
                    if (++_frames < 20) return;
                    UIMessageBox.CloseAllMessage();
                    UIBlueprintBrowser browser = UIRoot.instance.uiGame.blueprintBrowser;
                    UIBlueprintInspector inspector = browser.inspector;
                    string samplePath = Path.Combine(_dir, "sample-blueprint.txt");
                    _forceUiConfigDefaults();
                    BlueprintData bp = File.Exists(samplePath) ? BlueprintData.CreateFromFile(samplePath) : null;
                    if (bp == null || !bp.isValid)
                    {
                        bp = BlueprintData.CreateNew();
                        bp.desc = "BlueprintPlus probe sample description\nsecond line";
                        bp.dragBoxSize_x = 8;
                        bp.dragBoxSize_y = 3;
                    }
                    else
                    {
                        Log("sample blueprint loaded: " + bp.buildings.Length + " buildings, " + bp.desc.Length + " desc chars");
                    }
                    _sampleBlueprint = bp.Clone();
                    inspector.SetBlueprint(bp, "");
                    AccessTools.Method(typeof(UIBlueprintInspector), "_Open").Invoke(inspector, null);
                    Log("inspector opened");
                    _stage = 4;
                    _frames = 0;
                    break;

                case 4:
                    if (++_frames < 20) return;
                    var sb = new StringBuilder();
                    sb.AppendLine("game=" + GameConfig.gameVersion.ToFullString());
                    sb.AppendLine("inspector_active=" + R(UIRoot.instance.uiGame.blueprintBrowser.inspector.active));
                    Dump("inspector", UIRoot.instance.uiGame.blueprintBrowser.inspector.transform, 0, sb);
                    sb.AppendLine("browser.active=" + R(UIRoot.instance.uiGame.blueprintBrowser.active));
                    Dump("browser", UIRoot.instance.uiGame.blueprintBrowser.transform, 0, sb);
                    File.WriteAllText(Path.Combine(_dir, "probe-report.txt"), sb.ToString(), new UTF8Encoding(false));
                    ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "probe-inspector.png"));
                    Log("hierarchy dumped");
                    _stage = 5;
                    _frames = 0;
                    break;

                case 5:
                    if (++_frames < 20) return;
                    _descRowCheck();
                    _uxaClickCheck();
                    _lockWarnCheck();
                    _topButtonsCheck();
                    _dragGhostCheck();
                    _verifyAnchorClone();
                    var sr = UIRoot.instance.uiGame.blueprintBrowser.inspector.inspectorScroll;
                    Log("scroll before: name=" + sr.name + " enabled=" + sr.enabled + " vertical=" + sr.vertical +
                        " content=" + (sr.content != null) + " viewport=" + (sr.viewport != null) +
                        " contentH=" + (sr.content != null ? sr.content.rect.height : -1f) +
                        " viewH=" + (sr.viewport != null ? sr.viewport.rect.height : -1f) +
                        " norm=" + sr.verticalNormalizedPosition);
                    sr.verticalNormalizedPosition = 0f;
                    Log("scroll after set: norm=" + sr.verticalNormalizedPosition +
                        " contentY=" + (sr.content != null ? sr.content.anchoredPosition.y : -1f));
                    Transform descTitle = _findDeep(UIRoot.instance.uiGame.blueprintBrowser.inspector.transform, "BpDescHeader");
                    if (descTitle != null)
                    {
                        Transform t = _findDeep(descTitle, "title");
                        Transform a = _findDeep(descTitle, "arrow");
                        Log("desc header title.x=" + (t != null ? ((RectTransform)t).anchoredPosition.x : -1f) +
                            " arrow.x=" + (a != null ? ((RectTransform)a).anchoredPosition.x : -1f));
                    }
                    Log("recipe header found=" + (_findDeep(UIRoot.instance.uiGame.blueprintBrowser.inspector.transform, "BpRecipeHeader") != null));
                    _fieldDragSortCheck();
                    _stage = 6;
                    _frames = 0;
                    break;

                case 6:
                    if (_ghostShotRoot != null)
                    {
                        _ghostShotRoot.gameObject.SetActive(false);
                        _ghostShotRoot = null;
                        Log("ghostshot hidden");
                    }
                    if (++_frames < 20) return;
                    if (_frames == 20)
                    {
                        var sr2 = UIRoot.instance.uiGame.blueprintBrowser.inspector.inspectorScroll;
                        Log("scroll at bottom shot: norm=" + sr2.verticalNormalizedPosition +
                            " contentY=" + (sr2.content != null ? sr2.content.anchoredPosition.y : -1f));
                        ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "probe-inspector-bottom.png"));
                        return;
                    }
                    var sr3 = UIRoot.instance.uiGame.blueprintBrowser.inspector.inspectorScroll;
                    sr3.verticalNormalizedPosition = 0.5f;
                    Log("scroll mid before toggle: " + sr3.content.anchoredPosition.y);
                    _toggleHeader("BpDescHeader", true);
                    _toggleHeader("BpLogisticsHeader", true);
                    Log("toggled description+logistics headers");
                    _stage = 7;
                    _frames = 0;
                    break;

                case 7:
                    if (++_frames < 20) return;
                    var sb2 = new StringBuilder();
                    Dump("inspector-collapsed", UIRoot.instance.uiGame.blueprintBrowser.inspector.transform, 0, sb2);
                    File.WriteAllText(Path.Combine(_dir, "probe-report-collapsed.txt"), sb2.ToString(), new UTF8Encoding(false));
                    ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "probe-inspector-collapsed.png"));
                    Log("collapsed dump: descActive=" + UIRoot.instance.uiGame.blueprintBrowser.inspector.descGroupTrans.gameObject.activeSelf);
                    var sr4 = UIRoot.instance.uiGame.blueprintBrowser.inspector.inspectorScroll;
                    Log("scroll after toggle: " + sr4.content.anchoredPosition.y + " contentH=" + sr4.content.rect.height);
                    _stage = 8;
                    _frames = 0;
                    break;

                case 8:
                    if (++_frames < 20) return;
                    _toggleHeader("BpDescHeader", true);
                    _toggleHeader("BpLogisticsHeader", true);
                    Log("restored headers");
                    _stage = 9;
                    _frames = 0;
                    break;

                case 9:
                    if (++_frames < 10) return;
                    Log("key hints header found=" + _toggleHeader("BpKeyHintsHeader", true));
                    UIRoot.instance.uiGame.blueprintBrowser.inspector.inspectorScroll.verticalNormalizedPosition = 0f;
                    _stage = 10;
                    _frames = 0;
                    break;

                case 10:
                    if (++_frames < 20) return;
                    if (_frames == 20)
                    {
                        ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "probe-inspector-keyhints.png"));
                        return;
                    }
                    Text[] texts = UIRoot.instance.uiGame.blueprintBrowser.inspector.GetComponentsInChildren<Text>(true);
                    bool keyText = false;
                    for (int i = 0; i < texts.Length; i++)
                        if (texts[i].text != null && texts[i].text.Contains("Ctrl+Z")) keyText = true;
                    Log("key hints text present=" + keyText);
                    object closeMethod = AccessTools.Method(typeof(UIBlueprintBrowser), "_Close");
                    if (closeMethod != null) ((System.Reflection.MethodInfo)closeMethod).Invoke(UIRoot.instance.uiGame.blueprintBrowser, null);
                    GameMain.history.blueprintLimit = 1000;
                    GameMain.history.bpReformLimit = 1000;
                    try
                    {
                        StorageComponent pkg = GameMain.mainPlayer.package;
                        int kinds = 0;
                        if (_sampleBlueprint != null && _sampleBlueprint.buildings != null)
                        {
                            for (int bi = 0; bi < _sampleBlueprint.buildings.Length; bi++)
                            {
                                int itemId = _sampleBlueprint.buildings[bi].itemId;
                                if (itemId <= 0) continue;
                                int got = pkg.AddItem(itemId, 999, 0, out int remainInc);
                                if (got > 0 || remainInc >= 0) kinds++;
                            }
                        }
                        Log("filled probe package: kinds=" + kinds);
                    }
                    catch (Exception e) { Log("fill package failed: " + e.GetType().Name); }
                    var abPre = GameMain.mainPlayer == null ? null : GameMain.mainPlayer.controller.actionBuild;
                    int bpCount = -1;
                    bool bpEmpty = false;
                    try
                    {
                        if (_sampleBlueprint != null)
                        {
                            bpCount = _sampleBlueprint.buildings == null ? -1 : _sampleBlueprint.buildings.Length;
                            bpEmpty = BlueprintData.IsNullOrEmpty(_sampleBlueprint);
                        }
                    }
                    catch (Exception e) { Log("bp inspect exception: " + e.GetType().Name); }
                    int gasLen = -1;
                    try
                    {
                        if (GameMain.localPlanet != null && GameMain.localPlanet.gasItems != null)
                            gasLen = GameMain.localPlanet.gasItems.Length;
                    }
                    catch (Exception e) { Log("gas inspect exception: " + e.GetType().Name); }
                    Log("prepaste: limit=" + GameMain.history.blueprintLimit + " bpNull=" + (_sampleBlueprint == null) +
                        " bpCount=" + bpCount + " isEmpty=" + bpEmpty + " mode=" + (abPre == null ? "null" : abPre.blueprintMode.ToString()) +
                        " gasItems=" + gasLen);
                    GameMain.mainPlayer.controller.OpenBlueprintPasteMode(_sampleBlueprint, "", false);
                    Log("opened blueprint paste mode; immediate mode=" + (abPre == null ? "null" : abPre.blueprintMode.ToString()) +
                        " toolBlueprint=" + (abPre == null || abPre.blueprintPasteTool == null || abPre.blueprintPasteTool.blueprint == null ? "no" : "yes") +
                        " " + _pasteState());
                    try
                    {
                        if (abPre != null && abPre.blueprintPasteTool != null)
                        {
                            abPre.blueprintPasteTool.ForceDetermineBP();
                            Log("ForceDetermineBP called -> " + _pasteState());
                        }
                    }
                    catch (Exception e) { Log("ForceDetermineBP failed: " + e.GetType().Name); }
                    _stage = 11;
                    _frames = 0;
                    break;

                case 11:
                    if (++_frames < 30) return;
                    var ab = GameMain.mainPlayer.controller.actionBuild;
                    Log("paste mode=" + ab.blueprintMode + " toolBlueprint=" + (ab.blueprintPasteTool.blueprint != null) +
                        " cameraIndex=" + GameCamera.instance.gameBlender.index + " " + _pasteState());
                    _invokeFeature("BlueprintPlus.Features.MirrorFeature", "ToggleLongitude");
                    Log("mirror longitude toggled");
                    _stage = 12;
                    _frames = 0;
                    break;

                case 12:
                    if (++_frames < 30) return;
                    Log("mirror field=" + _readStaticField("BlueprintTweaks.BlueprintUtilsPatch2", "mirrorLong") +
                        " cameraIndex=" + GameCamera.instance.gameBlender.index + " " + _pasteState());
                    _mirrorSigA = _previewSig();
                    Log("mirror preview A (mirror on): " + _mirrorSigA);
                    _invokeFeature("BlueprintPlus.Features.MirrorFeature", "ToggleLongitude");
                    _stage = 21;
                    _frames = 0;
                    break;

                case 21:
                    if (++_frames < 20) return;
                    {
                        string sigB = _previewSig();
                        Log("mirror preview B (mirror off): " + sigB);
                        Log("mirror preview changed=" + (_mirrorSigA != sigB));
                        _invokeFeature("BlueprintPlus.Features.MirrorFeature", "ToggleLongitude");
                    }
                    _invokeFeature("BlueprintPlus.Features.CameraFeature", "Toggle");
                    Log("camera toggled");
                    _stage = 13;
                    _frames = 0;
                    break;

                case 13:
                    if (++_frames < 60) return;
                    Log("cameraIndex after toggle=" + GameCamera.instance.gameBlender.index + " " + _pasteState());
                    _invokeFeature("BlueprintPlus.Features.CameraFeature", "Toggle");
                    _stage = 14;
                    _frames = 0;
                    break;

                case 14:
                    if (++_frames < 60) return;
                    Log("cameraIndex restored=" + GameCamera.instance.gameBlender.index);
                    var pasteTool = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
                    Log("before CreatePrebuilds: bpCursor=" + pasteTool.bpCursor + " dots=" + pasteTool.dotsCursor +
                        " undoCount=" + _undoCount() + " " + _counts());
                    try
                    {
                        var hist = new Dictionary<EBuildCondition, int>();
                        for (int bi = 0; bi < pasteTool.bpCursor; bi++)
                        {
                            EBuildCondition c = pasteTool.bpPool[bi].condition;
                            hist.TryGetValue(c, out int n);
                            hist[c] = n + 1;
                        }
                        string hs = "";
                        foreach (var kv in hist) hs += kv.Key + ":" + kv.Value + " ";
                        Log("preview conditions: " + hs);
                    }
                    catch (Exception e) { Log("preview conditions check failed: " + e.GetType().Name); }
                    pasteTool.CreatePrebuilds();
                    Log("CreatePrebuilds called; undoCount=" + _undoCount() + " " + _counts());
                    try
                    {
                        PlanetFactory pf = GameMain.localPlanet.factory;
                        int asTotal = 0, asRecipe = 0, asLocked = 0;
                        for (int ai = 1; ai < pf.factorySystem.assemblerCursor; ai++)
                        {
                            AssemblerComponent a = pf.factorySystem.assemblerPool[ai];
                            if (a.id != ai) continue;
                            asTotal++;
                            if (a.recipeId > 0)
                            {
                                asRecipe++;
                                if (!GameMain.history.RecipeUnlocked(a.recipeId)) asLocked++;
                            }
                        }
                        int bRecipes = 0;
                        if (_sampleBlueprint != null && _sampleBlueprint.buildings != null)
                            for (int bi = 0; bi < _sampleBlueprint.buildings.Length; bi++)
                                if (_sampleBlueprint.buildings[bi].recipeId > 0) bRecipes++;
                        Log("locked recipe check: assemblers=" + asTotal + " withRecipe=" + asRecipe +
                            " lockedRecipe=" + asLocked + " blueprintRecipeBuildings=" + bRecipes);
                    }
                    catch (Exception e) { Log("locked recipe check exception: " + e.GetType().Name); }
                    _stage = 15;
                    _frames = 0;
                    break;

                case 15:
                    if (++_frames < 20) return;
                    Log("before undo: undoCount=" + _undoCount() + " " + _counts() + " " + _topUndoInfo());
                    _invokeFeature("BlueprintPlus.Features.UndoRedoFeature", "Undo");
                    Log("Undo called; undoCount=" + _undoCount() + " " + _counts());
                    _stage = 16;
                    _frames = 0;
                    break;

                case 16:
                    if (++_frames < 20) return;
                    Log("after undo wait: undoCount=" + _undoCount() + " " + _counts());
                    _invokeFeature("BlueprintPlus.Features.UndoRedoFeature", "Redo");
                    Log("Redo called; undoCount=" + _undoCount() + " " + _counts());
                    _stage = 17;
                    _frames = 0;
                    break;

                case 17:
                    if (++_frames < 30) return;
                    Log("after redo wait: undoCount=" + _undoCount() + " " + _counts());
                    _openSettingsWindow();
                    _stage = 18;
                    _frames = 0;
                    break;

                case 18:
                    if (++_frames < 40) return;
                    var optionWindow = UIRoot.instance.optionWindow;
                    var sb3 = new StringBuilder();
                    Dump("optionwindow", optionWindow.transform, 0, sb3);
                    File.WriteAllText(Path.Combine(_dir, "probe-settings.txt"), sb3.ToString(), new UTF8Encoding(false));
                    ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "probe-settings.png"));
                    Log("settings window active=" + optionWindow.gameObject.activeSelf + " dumped");
                    _clickModButton("BlueprintPlus");
                    _stage = 19;
                    _frames = 0;
                    break;

                case 19:
                    if (++_frames < 40) return;
                    {
                        var sb4 = new StringBuilder();
                        Dump("optionwindow-blueprintplus", UIRoot.instance.optionWindow.transform, 0, sb4);
                        File.WriteAllText(Path.Combine(_dir, "probe-settings-blueprintplus.txt"), sb4.ToString(), new UTF8Encoding(false));
                        ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "probe-settings-blueprintplus.png"));
                        Log("settings blueprintplus page dumped");
                    }
                    _stage = 20;
                    _frames = 0;
                    break;

                case 20:
                    if (++_frames < 20) return;
                    Log("settings test: before CollapseDescription=" + _configValue("CollapseDescription"));
                    Log("settings test: click checkbox=" + _clickSettingCheckBox("折叠「蓝图介绍」", out bool checkedNow) + " checked=" + checkedNow);
                    _stage = 51;
                    _frames = 0;
                    break;

                case 51:
                    if (++_frames < 20) return;
                    Log("settings test: click apply=" + _invokeOptionWindowClick("OnApplyClick"));
                    _stage = 52;
                    _frames = 0;
                    break;

                case 52:
                    if (++_frames < 30) return;
                    Log("settings test: after apply CollapseDescription=" + _configValue("CollapseDescription"));
                    Log("settings test: click checkbox again=" + _clickSettingCheckBox("折叠「蓝图介绍」", out bool ch2) + " checked=" + ch2);
                    _stage = 53;
                    _frames = 0;
                    break;

                case 53:
                    if (++_frames < 20) return;
                    Log("settings test: click apply=" + _invokeOptionWindowClick("OnApplyClick"));
                    _stage = 54;
                    _frames = 0;
                    break;

                case 54:
                    if (++_frames < 30) return;
                    Log("settings test: after revert CollapseDescription=" + _configValue("CollapseDescription"));
                    Log("settings test: click checkbox(recipe)=" + _clickSettingCheckBox("折叠「配方」", out bool cr) + " checked=" + cr);
                    _stage = 55;
                    _frames = 0;
                    break;

                case 55:
                    if (++_frames < 20) return;
                    Log("settings test: click cancel=" + _invokeOptionWindowClick("OnCancelClick"));
                    _stage = 56;
                    _frames = 0;
                    break;

                case 56:
                    if (++_frames < 30) return;
                    Log("settings test: after cancel CollapseRecipe=" + _configValue("CollapseRecipe"));
                    try
                    {
                        var menu = UIRoot.instance.uiGame.buildMenu;
                        var ab2 = GameMain.mainPlayer.controller.actionBuild;
                        Log("dragremove before: category=" + menu.currentCategory + " cursorType=" + ab2.dismantleTool.cursorType +
                            " cmdMode=" + GameMain.mainPlayer.controller.cmd.mode);
                        int oldCat = menu.currentCategory;
                        menu.currentCategory = 10;
                        _invokeFeature("BlueprintPlus.Features.DragRemoveFeature", "Toggle");
                        Log("dragremove after toggle: category=" + menu.currentCategory + " cursorType=" + ab2.dismantleTool.cursorType);
                        int oldCmdMode = GameMain.mainPlayer.controller.cmd.mode;
                        var oldBpMode = GameMain.mainPlayer.controller.actionBuild.blueprintMode;
                        GameMain.mainPlayer.controller.cmd.mode = -1;
                        GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.None;
                        var toolField = _bpToolOptAsm.GetType("BlueprintTweaks.BlueprintTweaksPlugin").GetField("tool",
                            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        object toolObj = toolField != null ? toolField.GetValue(null) : null;
                        if (toolObj != null)
                        {
                            var det = toolObj.GetType().GetMethod("DetermineActive", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                            Log("dragremove DetermineActive=" + (det != null ? det.Invoke(toolObj, null).ToString() : "missing"));
                        }
                        else Log("dragremove tool instance null");
                        GameMain.mainPlayer.controller.cmd.mode = oldCmdMode;
                        GameMain.mainPlayer.controller.actionBuild.blueprintMode = oldBpMode;
                        _invokeFeature("BlueprintPlus.Features.DragRemoveFeature", "Toggle");
                        Log("dragremove after second toggle: cursorType=" + ab2.dismantleTool.cursorType);
                        menu.currentCategory = oldCat;
                    }
                    catch (Exception e) { Log("dragremove check exception: " + e.GetType().Name + " " + e.Message); }
                    try
                    {
                        var locType = _bpToolOptAsm.GetType("BlueprintPlus.UI.Loc");
                        var locL = locType.GetMethod("L", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        int oldLcid = Localization.CurrentLanguageLCID;
                        string zhText = (string)locL.Invoke(null, new object[] { "中文", "English" });
                        Localization.CurrentLanguageLCID = 1033;
                        string enText = (string)locL.Invoke(null, new object[] { "中文", "English" });
                        Localization.CurrentLanguageLCID = oldLcid;
                        Log("language check: lcid=" + oldLcid + " zhLocale -> [" + zhText + "] enLocale -> [" + enText + "]");
                    }
                    catch (Exception e) { Log("language check exception: " + e.GetType().Name + " " + e.Message); }
                    Screen.SetResolution(1600, 900, false);
                    Log("resolution test: requested 1600x900");
                    _stage = 57;
                    _frames = 0;
                    break;

                case 57:
                    if (++_frames < 30) return;
                    Log("resolution test: now " + Screen.width + "x" + Screen.height);
                    ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "probe-res-1600x900.png"));
                    Screen.SetResolution(3200, 1800, false);
                    _stage = 58;
                    _frames = 0;
                    break;

                case 58:
                    if (++_frames < 30) return;
                    Log("resolution test: restored " + Screen.width + "x" + Screen.height);
                    Log("DONE");
                    Finish();
                    break;
            }
        }
        catch (Exception e)
        {
            Log("EXCEPTION " + e);
            Finish();
        }
    }

    private bool TryMenuReady()
    {
        UIRoot root = UIRoot.instance;
        if (root == null || !VFPreload.dbDone || root.uiMainMenu == null || !root.uiMainMenu.active ||
            (GameMain.isRunning && !DSPGame.IsMenuDemo))
            return false;
        return true;
    }

    private void _launchSandbox()
    {
        GameSave.dontSaveToLastExit = true;
        _desc = new GameDesc();
        _desc.SetForNewGame(UniverseGen.algoVersion, Seed, 32, 1, 1f);
        _desc.isPeaceMode = true;
        _desc.isSandboxMode = true;
        _desc.goalLevel = EGoalLevel.Off;
        _deadline = Time.realtimeSinceStartup + 150f;
        _stage = 1;
        DSPGame.StartGameSkipPrologue(_desc);
    }

    private void Dump(string name, Transform t, int depth, StringBuilder sb)
    {
        if (t == null || depth > 10) return;
        var rt = t as RectTransform;
        sb.Append(new string(' ', depth * 2));
        sb.Append(name);
        sb.Append(" active=").Append(R(t.gameObject.activeSelf));
        if (rt != null)
        {
            sb.Append(" pos=").Append(V(rt.anchoredPosition));
            sb.Append(" size=").Append(V(rt.sizeDelta));
            sb.Append(" min=").Append(V(rt.anchorMin));
            sb.Append(" max=").Append(V(rt.anchorMax));
            sb.Append(" pivot=").Append(V(rt.pivot));
        }
        var text = t.GetComponent<Text>();
        if (text != null)
            sb.Append(" TEXT=[").Append((text.text ?? "").Replace("\n", "\\n")).Append("] fontSize=").Append(text.fontSize)
                .Append(" color=").Append(text.color.ToString());
        var input = t.GetComponent<InputField>();
        if (input != null) sb.Append(" INPUT=[").Append((input.text ?? "").Replace("\n", "\\n")).Append("]");
        var image = t.GetComponent<Image>();
        if (image != null) sb.Append(" image=").Append(image.enabled).Append(" color=").Append(image.color.ToString());
        sb.AppendLine();
        for (int i = 0; i < t.childCount; i++)
        {
            Transform c = t.GetChild(i);
            Dump(c.name, c, depth + 1, sb);
        }
    }

    private static string R(bool v) => v ? "1" : "0";
    private static string V(Vector2 v) => "(" + v.x.ToString("0.##") + "," + v.y.ToString("0.##") + ")";

    private static bool _toggleHeader(string name, bool invoke)
    {
        UIBlueprintInspector inspector = UIRoot.instance.uiGame.blueprintBrowser.inspector;
        Transform t = _findDeep(inspector.transform, name);
        if (t == null) return false;
        // The click area may sit on a child ("hit") rather than on the header root.
        UnityEngine.UI.Button b = t.GetComponentInChildren<UnityEngine.UI.Button>(true);
        if (b == null) return false;
        if (invoke) b.onClick.Invoke();
        return true;
    }

    private static void _invokeFeature(string typeName, string methodName)
    {
        System.Reflection.Assembly asm = null;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            if (a.GetName().Name == "BlueprintPlus") { asm = a; break; }
        Type t = asm?.GetType(typeName);
        var m = t?.GetMethod(methodName, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        m?.Invoke(null, null);
    }

    private static void _setConfigBool(string fieldName, bool value)
    {
        System.Reflection.Assembly asm = null;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            if (a.GetName().Name == "BlueprintPlus") { asm = a; break; }
        Type t = asm?.GetType("BlueprintPlus.Config.ModConfig");
        var f = t?.GetField(fieldName, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        object entry = f?.GetValue(null);
        var prop = entry?.GetType().GetProperty("Value");
        prop?.SetValue(entry, value);
    }

    private static string _counts()
    {
        try
        {
            PlanetFactory f = GameMain.localPlanet != null ? GameMain.localPlanet.factory : null;
            if (f == null) return "factory=null";
            int live = 0;
            for (int i = 1; i < f.entityCursor; i++)
            {
                if (f.entityPool[i].id != 0) live++;
            }
            int livePre = 0;
            for (int i = 1; i < f.prebuildCursor; i++)
            {
                if (f.prebuildPool[i].id != 0) livePre++;
            }
            return "entityCount=" + f.entityCount + " prebuildCount=" + f.prebuildCount +
                   " liveEntities=" + live + " livePrebuilds=" + livePre;
        }
        catch (Exception e) { return "counts-error:" + e.GetType().Name; }
    }

    private static string _pasteState()
    {
        try
        {
            PlayerAction_Build ab = GameMain.mainPlayer == null ? null : GameMain.mainPlayer.controller.actionBuild;
            if (ab == null) return "ab=null";
            BuildTool_BlueprintPaste t = ab.blueprintPasteTool;
            var cmd = GameMain.mainPlayer.controller.cmd;
            return "bpCursor=" + t.bpCursor + " dots=" + t.dotsCursor + " cursorValid=" + t.cursorValid +
                   " cmdStage=" + cmd.stage + " cmdMode=" + cmd.mode;
        }
        catch (Exception e) { return "pasteState-error:" + e.GetType().Name; }
    }

    private static void _clickModButton(string labelContains)
    {
        try
        {
            Transform root = UIRoot.instance.optionWindow.transform;
            UnityEngine.UI.Button[] buttons = root.GetComponentsInChildren<UnityEngine.UI.Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                Text t = buttons[i].GetComponentInChildren<Text>(true);
                if (t != null && t.text != null && t.text.Contains(labelContains))
                {
                    buttons[i].onClick.Invoke();
                    return;
                }
            }
        }
        catch (Exception) { }
    }

    private static void _forceUiConfigDefaults()
    {
        _setConfigBool("EnableFolding", true);
        _setConfigBool("CollapseDescription", false);
        _setConfigBool("CollapseSizeAnchor", false);
        _setConfigBool("CollapseFacilities", false);
        _setConfigBool("CollapseLogistics", false);
        _setConfigBool("CollapseBeltHints", false);
        _setConfigBool("CollapseRecipe", false);
        _setConfigBool("CollapseKeyHints", true);
        _setConfigBool("ShowKeyHints", true);
    }

    private static object _readStaticField(string typeName, string fieldName)
    {
        System.Reflection.Assembly asm = null;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            if (a.GetName().Name == "BlueprintPlus") { asm = a; break; }
        Type t = asm?.GetType(typeName);
        var f = t?.GetField(fieldName, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        return f?.GetValue(null);
    }

    private static Transform _findDeep(Transform root, string name)
    {
        if (root == null) return null;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform c = root.GetChild(i);
            if (c.name == name) return c;
            Transform hit = _findDeep(c, name);
            if (hit != null) return hit;
        }
        return null;
    }

    private void _openSettingsWindow()
    {
        try
        {
            System.Reflection.Assembly asm = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "DSPCore") { asm = a; break; }
            Type t = asm?.GetType("DSPCore.Options");
            var m = t?.GetMethod("OpenWindow", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            Log("DSPCore.Options.OpenWindow found=" + (m != null));
            m?.Invoke(null, null);
        }
        catch (Exception e) { Log("open settings exception: " + e); }
    }

    private static int _undoCount()
    {
        try
        {
            System.Reflection.Assembly asm = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "BlueprintPlus") { asm = a; break; }
            Type t = asm?.GetType("BlueprintTweaks.FactoryUndo.UndoManager");
            var data = t?.GetMethod("GetCurrentPlayerData", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.Invoke(null, null);
            var stack = data?.GetType().GetField("undoStack", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(data);
            object count = stack?.GetType().GetProperty("Count")?.GetValue(stack);
            return count is int n ? n : -1;
        }
        catch { return -2; }
    }

    private static string _topUndoInfo()
    {
        try
        {
            System.Reflection.Assembly asm = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "BlueprintPlus") { asm = a; break; }
            Type t = asm?.GetType("BlueprintTweaks.FactoryUndo.UndoManager");
            var get = t?.GetMethod("GetCurrentPlayerData", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object data = get?.Invoke(null, null);
            object stack = data?.GetType().GetField("undoStack", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(data);
            var peek = stack?.GetType().GetMethod("Peek");
            object act = peek?.Invoke(stack, null);
            if (act == null) return "top=null";
            var f = act.GetType().GetField("trackedIds", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            var list = f?.GetValue(act) as System.Collections.IList;
            string head = "";
            if (list != null)
                for (int i = 0; i < Math.Min(3, list.Count); i++) head += list[i] + ",";
            return "top=" + act.GetType().Name + " tracked=" + (list != null ? list.Count : -1) + " first=[" + head + "]";
        }
        catch (Exception e) { return "undoinfo-error:" + e.GetType().Name + ":" + e.Message; }
    }

    private void _descRowCheck()
    {
        try
        {
            var ins = UIRoot.instance.uiGame.blueprintBrowser.inspector;
            Transform hdr = _findDeep(ins.transform, "BpDescHeader");
            Transform uxa = _findDeep(ins.transform, "blueprint-description-options");
            Transform input = _findDeep(ins.transform, "input-desc-text");
            if (hdr == null) { Log("descrow: no BpDescHeader"); return; }
            var hrt = (RectTransform)hdr;
            string s = "descrow: hdrTop=" + hrt.position.y.ToString("F1") + " hdrH=" + hrt.sizeDelta.y +
                " hdrX=" + hrt.position.x.ToString("F1") + " hdrActive=" + hdr.gameObject.activeInHierarchy;
            if (uxa != null)
            {
                var urt = (RectTransform)uxa;
                s += " uxaTop=" + urt.position.y.ToString("F1") + " dy=" + (hrt.position.y - urt.position.y).ToString("F1") +
                     " uxaX=" + urt.position.x.ToString("F1") + " uxaW=" + urt.sizeDelta.x.ToString("F1") +
                     " uxaActive=" + uxa.gameObject.activeInHierarchy;
            }
            else s += " uxa=MISSING";
            if (input != null) s += " inputTop=" + ((RectTransform)input).position.y.ToString("F1");
            Log(s);
        }
        catch (Exception e) { Log("descrow ex: " + e.GetType().Name); }
    }

    private void _uxaClickCheck()
    {
        try
        {
            var ins = UIRoot.instance.uiGame.blueprintBrowser.inspector;
            Transform uxa = _findDeep(ins.transform, "blueprint-description-options");
            Transform panel = _findDeep(ins.transform, "uxassist-blueprint-description-options");
            if (uxa == null) { Log("uxaclick: entry missing"); return; }
            var ub = uxa.GetComponent<UIButton>();
            if (ub == null) { Log("uxaclick: UIButton missing"); return; }
            Log("uxaclick: panelActiveBefore=" + (panel != null && panel.gameObject.activeSelf) +
                " ubButton=" + (ub.button != null));
            if (ub.button != null)
            {
                ub.button.onClick.Invoke();
                Log("uxaclick: after button.onClick.Invoke panelActive=" + (panel != null && panel.gameObject.activeSelf));
                ub.button.onClick.Invoke();
                Log("uxaclick: after second invoke panelActive=" + (panel != null && panel.gameObject.activeSelf));
            }
        }
        catch (Exception e) { Log("uxaclick exception: " + e.GetType().Name + " " + e.Message); }
    }

    /// <summary>Visual probe: show the drag ghost over the browser and screenshot it (no _dragging state).</summary>
    private void _startDragGhostShot()
    {
        try
        {
            UIBlueprintBrowser browser = UIRoot.instance.uiGame.blueprintBrowser;
            UIBlueprintFileItem src = null;
            if (browser.fileItems != null)
                foreach (var it in browser.fileItems)
                    if (it != null && it.inited && it.gameObject.activeInHierarchy && !it.isDirectory && !string.IsNullOrEmpty(it.fullPath)) { src = it; break; }
            MonoBehaviour ctrl = null;
            foreach (var m in browser.GetComponents<MonoBehaviour>()) if (m != null && m.GetType().Name == "BlueprintDragController") ctrl = m;
            if (ctrl == null || src == null) { Log("ghostshot: missing ctrl or source item"); return; }
            var tp = ctrl.GetType();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            tp.GetMethod("EnsureGhost", flags).Invoke(ctrl, null);
            var ghost = tp.GetField("_ghostItem", flags).GetValue(ctrl) as UIBlueprintFileItem;
            var root = tp.GetField("_ghostRoot", flags).GetValue(ctrl) as RectTransform;
            if (ghost == null || root == null) { Log("ghostshot: no ghost item/root"); return; }
            ghost.SetItemLayout(0, src.isDirectory, src.fullPath, src.shortName);
            ghost.rectTrans.anchoredPosition = Vector2.zero;
            root.gameObject.SetActive(true);
            tp.GetMethod("UpdateGhost", flags).Invoke(ctrl, new object[] { new Vector3(Screen.width * 0.45f, Screen.height * 0.55f, 0f) });
            _ghostShotRoot = root;
            Log("ghostshot: src=" + src.shortName + " rootActive=" + root.gameObject.activeInHierarchy +
                " rootPos=" + root.position + " ghostPos=" + ghost.rectTrans.position + " ghostSize=" + ghost.rectTrans.rect.size +
                " localScale=" + ghost.rectTrans.localScale + " short=" + ghost.shortText.text);
            Log("ghostshot: bgImage sprite=" + (ghost.bgImage != null && ghost.bgImage.sprite != null ? ghost.bgImage.sprite.name : "null") +
                " color=" + (ghost.bgImage != null ? ghost.bgImage.color.ToString() : "null") +
                " enabled=" + (ghost.bgImage != null && ghost.bgImage.enabled) +
                " fileSprite=" + (ghost.fileSprite != null ? ghost.fileSprite.name : "null") +
                " buttonEnabled=" + (ghost.button != null && ghost.button.enabled) + " interactable=" + (ghost.button != null && ghost.button.interactable) +
                " | normalItem bg sprite=" + (src.bgImage != null && src.bgImage.sprite != null ? src.bgImage.sprite.name : "null") +
                " color=" + (src.bgImage != null ? src.bgImage.color.ToString() : "null") + " scale=" + src.rectTrans.localScale);
            foreach (string nm in new[] { "iconImage0", "iconImage1", "iconImage2", "iconImage3", "iconImage4" })
            {
                var img = ghost.GetType().GetField(nm).GetValue(ghost) as Image;
                if (img == null) continue;
                Log("ghostshot: " + nm + " sprite=" + (img.sprite != null ? img.sprite.name : "null") + " color=" + img.color +
                    " active=" + img.gameObject.activeInHierarchy + " rect=" + img.rectTransform.rect.size);
            }
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "probe-drag-ghost.png"));
            Log("ghostshot: screenshot requested");
        }
        catch (Exception e) { Log("ghostshot ex: " + e.GetType().Name + " " + e.Message); }
    }

    private void _fieldDragSortCheck()
    {
        try
        {
            const BindingFlags bf = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            UIBlueprintInspector insp = UIRoot.instance.uiGame.blueprintBrowser.inspector;
            if (insp == null) { Log("dragsortcheck: inspector null"); return; }
            if (insp.blueprint == null)
            {
                BlueprintData seed = _sampleBlueprint != null ? _sampleBlueprint.Clone() : BlueprintData.CreateNew();
                insp.SetBlueprint(seed, "");
                insp.Refresh(true, false, true);
                Log("dragsortcheck: re-seeded blueprint; nonNull=" + (insp.blueprint != null));
            }
            Assembly asm = _bpToolOptAsm;
            Type feat = asm.GetType("BlueprintPlus.Features.FieldDragSortFeature");
            object active = feat != null ? feat.GetProperty("Active", bf)?.GetValue(null) : null;
            Type dsType = asm.GetType("BlueprintPlus.Features.DragSession");
            Log("dragsortcheck: featureType=" + (feat != null) + " sessionType=" + (dsType != null) + " Active=" + active + " usage=" + insp.usage);

            FieldInfo fiRows = typeof(UIBlueprintInspector).GetField("fieldEntryList", bf);
            FieldInfo fiCount = typeof(UIBlueprintInspector).GetField("fieldEntryActiveCount", bf);
            if (fiRows == null || fiCount == null) { Log("dragsortcheck: fields rows=" + (fiRows != null) + " count=" + (fiCount != null)); return; }

            Func<string> snap = () =>
            {
                var list = fiRows.GetValue(insp) as System.Collections.IList;
                int cnt = (int)fiCount.GetValue(insp);
                int activeRows = 0, handles = 0; var names = new StringBuilder();
                for (int i = 0; i < cnt && list != null && i < list.Count; i++)
                {
                    var row = list[i] as UIBpFieldEntry;
                    if (row == null || row.rt == null || !row.active) continue;
                    activeRows++;
                    bool h = row.rt.Find("bpt-drag-handle") != null;
                    if (h) handles++;
                    names.Append(row.fieldNameInput != null ? row.fieldNameInput.text : "?").Append(h ? "Y" : "N").Append(" y=").Append(row.rt.anchoredPosition.y.ToString("0")).Append("; ");
                }
                return "rows=" + activeRows + " handles=" + handles + " [" + names + "]";
            };
            Log("dragsortcheck beforeFill: " + snap());
            if (insp.blueprint != null && !snap().StartsWith("rows=4"))
            {
                insp.blueprint.externalFields = "速度:120;标记:测试;优先级:高;备注:第三行;";
                insp.Refresh(true, false, true);
                Log("dragsortcheck afterFill: " + snap() + " externalFields=" + insp.blueprint.externalFields);
            }
            // Simulate a finished drop (row 0 moved below row 3) then call the merged
            // DragSession.ApplyOrder exactly as EndDrag does.
            if (dsType != null)
            {
                var list = fiRows.GetValue(insp) as System.Collections.IList;
                int cnt = (int)fiCount.GetValue(insp);
                var rows = new List<UIBpFieldEntry>();
                for (int i = 0; i < cnt && list != null && i < list.Count; i++)
                {
                    var row = list[i] as UIBpFieldEntry;
                    if (row != null && row.rt != null && row.active) rows.Add(row);
                }
                if (rows.Count >= 2)
                {
                    bool layoutMode = rows[0].rt.parent.GetComponent<LayoutGroup>() != null
                        || (insp.inspectorScroll != null && insp.inspectorScroll.content != null && insp.inspectorScroll.content.GetComponent<LayoutGroup>() != null);
                    if (layoutMode) rows[0].rt.SetAsLastSibling();
                    else
                    {
                        float minY = float.MaxValue;
                        for (int i = 1; i < rows.Count; i++) minY = Mathf.Min(minY, rows[i].rt.anchoredPosition.y);
                        Vector2 p = rows[0].rt.anchoredPosition; p.y = minY - 50f; rows[0].rt.anchoredPosition = p;
                    }
                    dsType.GetField("_insp", bf).SetValue(null, insp);
                    dsType.GetField("_order", bf).SetValue(null, rows);
                    dsType.GetField("_layoutMode", bf).SetValue(null, layoutMode);
                    dsType.GetField("_dragIdx", bf).SetValue(null, 0);
                    dsType.GetField("_target", bf).SetValue(null, rows.Count - 1);
                    dsType.GetMethod("ApplyOrder", bf).Invoke(null, null);
                    Log("dragsortcheck reorder: layoutMode=" + layoutMode + " externalFields=[" + insp.blueprint.externalFields + "]");
                    Log("dragsortcheck afterReorder: " + snap());
                }
            }
        }
        catch (Exception e)
        {
            Exception inner = e is System.Reflection.TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
            Log("dragsortcheck ex: " + inner.GetType().Name + " " + inner.Message);
        }
    }

    private void _lockWarnCheck()
    {
        try
        {
            var asm = _bpToolOptAsm;
            Type t = asm.GetType("BlueprintPlus.Features.PasteLockedFeature");
            var flagsS = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var labW = t.GetMethod("LabWarning", flagsS);
            var asmW = t.GetMethod("AssemblerWarning", flagsS);
            UILabWindow labWin = UIRoot.instance.uiGame.labWindow;
            UIAssemblerWindow asmWin = UIRoot.instance.uiGame.assemblerWindow;
            labW.Invoke(null, new object[] { labWin });
            Log("lockwarn: LabWarning invoked ok labWin=" + (labWin != null));
            asmW.Invoke(null, new object[] { asmWin });
            Log("lockwarn: AssemblerWarning invoked ok asmWin=" + (asmWin != null));
        }
        catch (Exception e)
        {
            Exception inner = e is System.Reflection.TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
            Log("lockwarn ex: " + inner.GetType().Name + " " + inner.Message);
        }
    }

    private void _topButtonsCheck()
    {
        try
        {
            UIBlueprintBrowser b = UIRoot.instance.uiGame.blueprintBrowser;
            var cut = b.cutButton != null ? (RectTransform)b.cutButton.transform : null;
            var nf = b.newFileButton != null ? (RectTransform)b.newFileButton.transform : null;
            var nd = b.newFolderButton != null ? (RectTransform)b.newFolderButton.transform : null;
            var up = b.upLevelButton != null ? (RectTransform)b.upLevelButton.transform : null;
            string names = ""; int extra = 0;
            if (cut != null && cut.parent != null)
                foreach (Transform t in cut.parent) { names += t.name + "|"; if (t.name.StartsWith("BlueprintPlus")) extra++; }
            Log("topbar: cut=" + (cut != null ? cut.anchoredPosition.ToString() : "null") +
                " newFile=" + (nf != null ? nf.anchoredPosition.ToString() : "null") +
                " newFolder=" + (nd != null ? nd.anchoredPosition.ToString() : "null") +
                " up=" + (up != null ? up.anchoredPosition.ToString() : "null") +
                " extraBp=" + extra + " siblings=[" + names + "] addrOffsetMin=" + b.addrTrans.offsetMin);
        }
        catch (Exception e) { Log("topbar ex: " + e.GetType().Name + " " + e.Message); }
    }

    private void _dragGhostCheck()
    {
        try
        {
            UIBlueprintBrowser browser = UIRoot.instance.uiGame.blueprintBrowser;
            var items = browser.fileItems;
            int n = items == null ? -1 : items.Count;
            int ndir = 0, nfile = 0;
            if (items != null) foreach (var it in items) { if (it == null || !it.inited) continue; if (it.isDirectory) ndir++; else nfile++; }
            Log("dragcheck: browserActive=" + browser.active + " items=" + n + " dirs=" + ndir + " files=" + nfile);
            MonoBehaviour ctrl = null;
            foreach (var m in browser.GetComponents<MonoBehaviour>()) if (m != null && m.GetType().Name == "BlueprintDragController") ctrl = m;
            if (ctrl == null) { Log("dragcheck: controller missing"); return; }
            var tp = ctrl.GetType();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            UIBlueprintFileItem src = null; UIBlueprintFileItem dir = null;
            if (items != null) foreach (var it in items)
            {
                if (it == null || !it.inited || !it.gameObject.activeInHierarchy || string.IsNullOrEmpty(it.fullPath)) continue;
                if (!it.isDirectory && src == null) src = it;
                if (it.isDirectory && dir == null) dir = it;
            }
            if (src == null) { Log("dragcheck: no source file item"); return; }
            tp.GetMethod("BeginDrag", flags).Invoke(ctrl, new object[] { src });
            var ghost = tp.GetField("_ghostItem", flags).GetValue(ctrl) as UIBlueprintFileItem;
            var hintRoot = tp.GetField("_hintRoot", flags).GetValue(ctrl) as RectTransform;
            Log("dragcheck: ghostItem=" + (ghost != null) + " active=" + (ghost != null && ghost.gameObject.activeInHierarchy) +
                " ghostText=" + (ghost != null && ghost.shortText != null ? ghost.shortText.text : "null") +
                " hintRoot=" + (hintRoot != null) + " hintShown=" + (hintRoot != null && hintRoot.gameObject.activeSelf) +
                " controllerEnabled=" + ctrl.enabled);
            if (dir != null)
            {
                Camera cam = UIRoot.instance.overlayCanvas != null ? UIRoot.instance.overlayCanvas.worldCamera : null;
                Vector3 sp = RectTransformUtility.WorldToScreenPoint(cam, dir.rectTrans.position);
                bool inside = RectTransformUtility.RectangleContainsScreenPoint(dir.rectTrans, sp, cam);
                Log("dragcheck: dir=" + dir.shortName + " sp=" + sp + " inside=" + inside +
                    " cam=" + (cam == null ? "null" : cam.name) + " screen=" + Screen.width + "x" + Screen.height);
                var findTarget = tp.GetMethod("FindTarget", flags);
                Vector3 hit = Vector3.zero; bool foundHit = false;
                for (float yy = 0; yy < Screen.height && !foundHit; yy += 24)
                    for (float xx = 0; xx < Screen.width && !foundHit; xx += 24)
                    {
                        var cand = new Vector3(xx, yy, 0);
                        var tt = (string)findTarget.Invoke(ctrl, new object[] { cand });
                        if (!string.IsNullOrEmpty(tt)) { hit = cand; foundHit = true; }
                    }
                Log("dragcheck scan: foundHit=" + foundHit + " hit=" + hit);
                if (foundHit)
                {
                    tp.GetMethod("UpdateGhost", flags).Invoke(ctrl, new object[] { hit });
                    try
                    {
                        var grt = tp.GetField("_ghostRoot", flags).GetValue(ctrl) as RectTransform;
                        Canvas ov = UIRoot.instance.overlayCanvas;
                        Vector2 bNull = RectTransformUtility.WorldToScreenPoint(null, grt.position);
                        Vector2 bCam = RectTransformUtility.WorldToScreenPoint(ov.worldCamera, grt.position);
                        Log("ghostpos: hit=" + hit + " rootWorld=" + grt.position + " backNull=" + bNull + " backCam=" + bCam +
                            " renderMode=" + ov.renderMode + " cam=" + (ov.worldCamera != null ? ov.worldCamera.name : "null"));
                    }
                    catch (Exception e) { Log("ghostpos ex: " + e.GetType().Name); }
                    var hover = tp.GetField("_hoverItem", flags).GetValue(ctrl) as UIBlueprintFileItem;
                    var hintText = tp.GetField("_hintText", flags).GetValue(ctrl) as Text;
                    var hi = tp.GetField("_highlightedItem", flags).GetValue(ctrl) as UIBlueprintFileItem;
                    Log("dragcheck after hover: hoverItem=" + (hover != null ? hover.shortName : "null") +
                        " hintShown=" + (hintRoot != null && hintRoot.gameObject.activeSelf) +
                        " hintText=" + (hintText != null ? hintText.text : "null") +
                        " highlighted=" + (hi != null ? hi.shortName : "null") +
                        " bgColor=" + (dir.bgImage != null ? dir.bgImage.color.ToString() : "null"));
                    try
                    {
                        var hrt = tp.GetField("_hintRoot", flags).GetValue(ctrl) as RectTransform;
                        Image hb = hrt != null ? hrt.GetComponent<Image>() : null;
                        Log("hintcolors: bg=" + (hb != null ? hb.color.ToString() : "null") +
                            " text=" + (hintText != null ? hintText.color.ToString() : "null") +
                            " textFontSize=" + (hintText != null ? hintText.fontSize.ToString() : "null"));
                    }
                    catch (Exception e) { Log("hintcolors ex: " + e.GetType().Name); }
                }
            }
            tp.GetMethod("EndDrag", flags).Invoke(ctrl, new object[] { false });
            Log("dragcheck: after EndDrag drag=" + tp.GetField("_dragging", flags).GetValue(ctrl).ToString() +
                " srcActive=" + (src != null && src.gameObject.activeInHierarchy) +
                " dirBg=" + (dir != null && dir.bgImage != null ? dir.bgImage.color.ToString() : "null"));
            try
            {
                var showMoved = tp.GetMethod("ShowMovedMessage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (showMoved == null) { Log("moveconfirm: ShowMovedMessage missing"); return; }
                string mbRoot = Path.Combine(GameConfig.blueprintFolder, "化工");
                showMoved.Invoke(ctrl, new object[] { Path.Combine(mbRoot, "化工厂参数.txt"), mbRoot, false });
                UIMessageBox top = UIMessageBox.TopMessage();
                Log("moveconfirm: file title=[" + (top != null && top.m_TitleText != null ? top.m_TitleText.text : "null") +
                    "] body=[" + (top != null && top.m_MessageText != null ? top.m_MessageText.text.Replace("\n", "\\n") : "null") +
                    "] btn1=[" + (top != null && top.m_Button1 != null ? top.m_Button1.text : "null") +
                    "] btn2=[" + (top != null && top.m_Button2 != null ? top.m_Button2.text : "null") +
                    "] icon=" + (top != null && top.m_IconImage != null && top.m_IconImage.sprite != null ? top.m_IconImage.sprite.name : "null"));
                try
                {
                    var upd = tp.GetMethod("Update", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                    tp.GetField("_pressedItem", flags).SetValue(ctrl, src);
                    upd.Invoke(ctrl, null);
                    object after = tp.GetField("_pressedItem", flags).GetValue(ctrl);
                    Log("modalgate: dialogOpen=" + (UIMessageBox.TopMessage() != null) + " pressedItemCleared=" + (after == null));
                }
                catch (Exception e) { Log("modalgate ex: " + e.GetType().Name + " " + e.Message); }
                if (top != null) top.OnButton2Click();
                Log("moveconfirm: after OK click top=" + (UIMessageBox.TopMessage() != null ? "still-open" : "closed"));
                showMoved.Invoke(ctrl, new object[] { Path.Combine(GameConfig.blueprintFolder, "物流"), Path.Combine(GameConfig.blueprintFolder, "化工\\物流"), true });
                top = UIMessageBox.TopMessage();
                Log("moveconfirm: folder title=[" + (top != null && top.m_TitleText != null ? top.m_TitleText.text : "null") +
                    "] body=[" + (top != null && top.m_MessageText != null ? top.m_MessageText.text.Replace("\n", "\\n") : "null") +
                    "] btn1=[" + (top != null && top.m_Button1 != null ? top.m_Button1.text : "null") +
                    "] btn2=[" + (top != null && top.m_Button2 != null ? top.m_Button2.text : "null") + "]");
                UIMessageBox.CloseAllMessage();

                // UndoMoved: move back temp file/folder between two temp dirs.
                string tmpRoot = Path.Combine(Path.GetTempPath(), "bpToolOptUndoTest");
                string a = Path.Combine(tmpRoot, "src"); string b = Path.Combine(tmpRoot, "dst");
                if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true);
                Directory.CreateDirectory(a); Directory.CreateDirectory(b);
                string sf = Path.Combine(a, "undo_test.txt"); File.WriteAllText(sf, "x");
                string df = Path.Combine(b, "undo_test.txt"); File.Move(sf, df);
                var undoMoved = tp.GetMethod("UndoMoved", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                undoMoved.Invoke(ctrl, new object[] { sf, df, false });
                Log("moveconfirm: undo file moved back=" + File.Exists(sf) + " dstGone=" + !File.Exists(df));
                string sd = Path.Combine(a, "undo_dir"); Directory.CreateDirectory(sd); File.WriteAllText(Path.Combine(sd, "f.txt"), "y");
                string dd = Path.Combine(b, "undo_dir"); Directory.Move(sd, dd);
                undoMoved.Invoke(ctrl, new object[] { sd, dd, true });
                Log("moveconfirm: undo folder moved back=" + Directory.Exists(sd) + " dstGone=" + !Directory.Exists(dd));
                Directory.Delete(tmpRoot, true);
            }
            catch (Exception e) { Log("moveconfirm exception: " + e.GetType().Name + " " + e.Message); }
            _startDragGhostShot();
        }
        catch (Exception e) { Log("dragcheck exception: " + e.GetType().Name + " " + e.Message); }
    }

    private void _verifyAnchorClone()
    {
        try
        {
            BlueprintData bp = UIRoot.instance.uiGame.blueprintBrowser.inspector.blueprint;
            System.Reflection.Assembly asm = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.GetName().Name == "BlueprintPlus") { asm = a; break; }
            }
            if (asm == null || bp == null) { Log("anchor clone: assembly or blueprint missing"); return; }
            Type store = asm.GetType("BlueprintPlus.Data.BlueprintExtStore");
            var set = store.GetMethod("SetAnchor", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            var get = store.GetMethod("GetAnchor", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (set == null || get == null) { Log("anchor clone: store methods missing"); return; }
            set.Invoke(null, new object[] { bp, (byte)2 });
            BlueprintData clone = bp.Clone();
            int got = clone != null ? (byte)get.Invoke(null, new object[] { clone }) : -1;
            Log("anchor clone roundtrip: " + got + " clone=" + (clone != null));
            set.Invoke(null, new object[] { bp, (byte)0 });
        }
        catch (Exception e)
        {
            Log("anchor clone check exception: " + e);
        }
    }

    private static System.Reflection.Assembly _bpToolOptAsm
    {
        get
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "BlueprintPlus") return a;
            return null;
        }
    }

    private static string _previewSig()
    {
        try
        {
            BuildTool_BlueprintPaste t = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            if (t.bpCursor <= 0) return "bpCursor=0";
            var sb = new StringBuilder();
            int n = Math.Min(4, t.bpCursor);
            for (int i = 0; i < n; i++)
            {
                Vector3 p = t.bpPool[i].lpos;
                sb.AppendFormat("({0:F3},{1:F3},{2:F3}) ", p.x, p.y, p.z);
            }
            return "bpCursor=" + t.bpCursor + " " + sb.ToString();
        }
        catch (Exception e) { return "sigerr:" + e.GetType().Name; }
    }

    private static string _configValue(string fieldName)
    {
        try
        {
            System.Reflection.Assembly asm = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "BlueprintPlus") { asm = a; break; }
            Type t = asm?.GetType("BlueprintPlus.Config.ModConfig");
            var f = t?.GetField(fieldName, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object entry = f?.GetValue(null);
            return entry == null ? "null" : entry.GetType().GetProperty("Value").GetValue(entry).ToString();
        }
        catch (Exception e) { return "error:" + e.GetType().Name; }
    }

    private bool _clickSettingCheckBox(string label, out bool checkedAfter)
    {
        checkedAfter = false;
        try
        {
            Transform root = UIRoot.instance.optionWindow.transform;
            Text labelText = null;
            foreach (Text t in root.GetComponentsInChildren<Text>(true))
            {
                if (t.text == label) { labelText = t; break; }
            }
            if (labelText == null) { Log("settings test: label not found: " + label); return false; }
            float labelY = ((RectTransform)labelText.transform).anchoredPosition.y;
            MonoBehaviour best = null;
            float bestDist = float.MaxValue;
            foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null || mb.GetType().Name != "UiCheckBox") continue;
                var rt = mb.transform as RectTransform;
                if (rt == null) continue;
                if (rt.parent != labelText.transform.parent) continue;
                float d = Mathf.Abs(rt.anchoredPosition.y - labelY);
                if (d < bestDist) { bestDist = d; best = mb; }
            }
            if (best == null) { Log("settings test: checkbox not found for " + label); return false; }
            var prop = best.GetType().GetProperty("Checked");
            object before = prop?.GetValue(best);
            var m = best.GetType().GetMethod("OnClick");
            if (m == null) { Log("settings test: OnClick missing"); return false; }
            m.Invoke(best, new object[] { 0 });
            checkedAfter = (bool)(prop?.GetValue(best) ?? false);
            Log("settings test: checkbox " + label + " before=" + before + " after=" + checkedAfter + " dist=" + bestDist);
            return true;
        }
        catch (Exception e)
        {
            Log("settings test checkbox exception: " + e.GetType().Name + " " + e.Message);
            return false;
        }
    }

    private bool _clickButtonByText(string text)
    {
        try
        {
            Transform root = UIRoot.instance.optionWindow.transform;
            foreach (UnityEngine.UI.Button b in root.GetComponentsInChildren<UnityEngine.UI.Button>(true))
            {
                Text t = b.GetComponentInChildren<Text>(true);
                if (t != null && t.text == text)
                {
                    b.onClick.Invoke();
                    return true;
                }
            }
            Log("settings test: button not found: " + text);
            return false;
        }
        catch (Exception e) { Log("settings test button exception: " + e.GetType().Name); return false; }
    }

    private bool _invokeOptionWindowClick(string methodName)
    {
        try
        {
            var m = HarmonyLib.AccessTools.Method(typeof(UIOptionWindow), methodName);
            if (m == null) { Log("settings test: method missing " + methodName); return false; }
            m.Invoke(UIRoot.instance.optionWindow, new object[] { 0 });
            return true;
        }
        catch (Exception e) { Log("settings test: " + methodName + " exception " + e.GetType().Name); return false; }
    }

    private void Log(string text)
    {
        Logger.LogInfo("PROBE " + text);
        try { File.AppendAllText(Path.Combine(_dir, "probe.log"), text + "\n"); } catch { }
    }

    private void Finish()
    {
        _stage = 99;
        try { GameSave.dontSaveToLastExit = true; } catch { }
        Application.Quit();
    }
}

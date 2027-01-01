using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ItemExchanger;
using Bridge = ItemExchanger.IcarusIIBridge;

[BepInPlugin("TTenYX.Tests.ItemExchanger.Replicator", "ItemExchanger.Live", "0.1.0")]
[BepInDependency("TTenYX.DSP.ItemExchanger")]
public sealed partial class ReplicatorProbe : BaseUnityPlugin
{
    private const string Save = "物品兑换器";
    private const string PluginId = "TTenYX.DSP.ItemExchanger";
    private const int Belt = 2001, IronOre = 1001, IronIngot = 1101;

    private sealed class Step
    {
        public string Tag;
        public Action Enter;
        public Func<bool> Done;
    }

    private string _root, _log;
    private bool _menuRequested, _worldInitialized;
    private int _passes, _failures, _frame;
    private float _deadline;
    private StorageComponent _bag;

    private readonly List<Step> _steps = new List<Step>();
    private int _stepIndex;
    private bool _stepEntered;
    private float _stepT0;
    private int _stepFrame0;

    private int _repCount;
    private long _repBalance;
    private (long Produced, long Consumed) _repStats;

    private float _tweenStartRealtime;
    private bool _thumbNotSnapped;
    private float _thumbAtClick, _thumbTargetAtClick;
    private Rect _okRectExchange, _countRectExchange, _okRectOff, _countRectOff;
    private Color _hoverImgColor;
    private long _bagCountBeforeHover, _balanceBeforeHover;
    private int _bagCountBeforeKeys, _multBeforeKeys;
    private long _balBeforeKeys, _ironTaskCountBefore;
    private List<RecipeProto> _lockedRecipes;
    private bool[] _lockedHadBefore;
    private UIButtonTip _helpTipObj;

    private static readonly MethodInfo SetSelectedIndexMethod = AccessTools.Method(typeof(UIReplicatorWindow), "SetSelectedRecipeIndex");
    private static readonly MethodInfo PlusMethod = AccessTools.Method(typeof(UIReplicatorWindow), "OnPlusButtonClick");
    private static readonly MethodInfo MinusMethod = AccessTools.Method(typeof(UIReplicatorWindow), "OnMinusButtonClick");
    private static readonly MethodInfo OkMethod = AccessTools.Method(typeof(UIReplicatorWindow), "OnOkButtonClick");
    private static readonly MethodInfo RefreshIconsMethod = AccessTools.Method(typeof(UIReplicatorWindow), "RefreshRecipeIcons");
    private static readonly FieldInfo IsPointerDownField = AccessTools.Field(typeof(UIButton), "isPointerDown");
    private static readonly PropertyInfo QuantityFocusProp = typeof(Bridge).Assembly
        .GetType("ItemExchanger.ReplicatorShopUi")
        ?.GetProperty("QuantityInputFocused", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    private static string Env(string key) => Environment.GetEnvironmentVariable("IEX_" + key);
    private static bool Same(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'),
        Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    private static string Hash(string path)
    {
        using var input = File.OpenRead(path);
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }

    private void Log(string s) => File.AppendAllText(_log, s + "\n");
    private void Check(bool ok, string test, string detail = "")
    {
        if (ok) _passes++; else _failures++;
        Log((ok ? "PASS " : "FAIL ") + test + " :: " + detail);
    }

    private void Awake()
    {
        if (!Guid.TryParseExact(Env("RUN"), "N", out var id)) return;
        _root = Path.Combine(@"X:\ItemExchanger-Isolated", id.ToString("N"));
        int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
        if (!Same(Application.dataPath, Path.Combine(_root, "game/DSPGAME_Data")) ||
            !Same(Paths.PluginPath, Path.Combine(_root, "TEST/BepInEx/plugins")) ||
            File.ReadAllText(Path.Combine(_root, "RUN_TESTS")).Trim() != Env("RUN") + ":" + pid) return;
        _instance = this;
        _log = Path.Combine(_root, "evidence/selftest.log");
        _deadline = Time.realtimeSinceStartup + 175f;
        Log($"request={Env("RUN")}\npid={pid}");
        GameSave.dontSaveToLastExit = true;
        InstallPrivateSaveGuards();
    }

    private void Finish()
    {
        Log($"SUMMARY PASS={_passes} FAIL={_failures}");
        GameSave.dontSaveToLastExit = true;
        Application.Quit();
    }

    private void Update()
    {
        GameSave.dontSaveToLastExit = true;
        if (_log == null) return;
        try
        {
            if (Time.realtimeSinceStartup > _deadline) throw new TimeoutException("probe deadline at step=" + _stepIndex);
            if (Time.frameCount < _frame) return;

            if (!_menuRequested)
            {
                if (!VFPreload.dbDone || UIRoot.instance?.uiMainMenu == null || !UIRoot.instance.uiMainMenu.active) return;
                var main = Chainloader.PluginInfos[PluginId];
                string stamp = main.Instance.GetType().Assembly.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 8);
                string gameHash = Hash(Path.Combine(Paths.ManagedPath, "Assembly-CSharp.dll"));
                string mainHash = Hash(main.Location), probeHash = Hash(Info.Location);
                Log($"main_sha256={mainHash}\nself_sha256={probeHash}\ngame_sha256={gameHash}\nbuild={stamp}\ngame={GameConfig.gameVersion.ToFullString()}");
                if (!Same(GameConfig.gameSaveFolder, Path.Combine(_root, "documents/Dyson Sphere Program/Save")) ||
                    mainHash != Env("MAIN") || probeHash != Env("PROBE") || gameHash != Env("GAME"))
                    throw new InvalidOperationException("identity");
                Check(true, "isolated-pinned-binaries", "request and hashes match");
                VerifyCoreOffPlugins(main);
                var desc = GameSave.LoadGameDesc(Save) ?? throw new InvalidOperationException("missing fixture");
                AccessTools.Field(typeof(UIMainMenu), "locked")?.SetValue(UIRoot.instance.uiMainMenu, true);
                DSPGame.StartGame(Save);
                GameSave.dontSaveToLastExit = true;
                DSPGame.WillEnableSandboxTools = false;
                DSPGame.LoadWithGoalLevel = desc.goalLevel;
                DSPGame.RecordPlayVersion();
                _menuRequested = true;
                Next(30);
                return;
            }

            if (!GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.localPlanet?.factory == null ||
                GameMain.mainPlayer?.controller == null) return;
            var ui = UIRoot.instance.uiGame;
            if (!ui.active || GameMain.isFullscreenPaused) return;

            if (!_worldInitialized)
            {
                InitWorld(ui);
                return;
            }

            RunSteps();
        }
        catch (Exception e)
        {
            Check(false, "exception", "step=" + _stepIndex + " " + e);
            Finish();
        }
    }

    private void Next(int frames)
    {
        _frame = Time.frameCount + frames;
    }

    private void InitWorld(UIGame ui)
    {
        var player = GameMain.mainPlayer;
        var factory = GameMain.localPlanet.factory;
        Check(GameMain.gameName == Save && factory.planetId == 104, "fixed-world", $"{GameMain.gameName}; planet={factory.planetId}");
        Check(Bridge.EnabledMonitorCount() == 3, "loaded-monitor-keys", Bridge.EnabledMonitorCount().ToString());
        _bag = player.package;
        Localization.CurrentLanguageLCID = Localization.LCID_ZHCN;
        GameMain.sandboxToolsEnabled = false;
        UnlockCatalog();
        ClearBag();
        Points(43800);
        var asm = typeof(Bridge).Assembly;
        Check(asm.GetType("ItemExchanger.ShopUi") == null &&
            asm.GetType("ItemExchanger.ShopUiPatches") == null &&
            asm.GetType("ItemExchanger.ShopPanel") == null &&
            asm.GetType("ItemExchanger.ShopHudEntry") == null,
            "old-shop-types-removed", "legacy shop types absent");
        Check(ui.energyBar.transform.parent.Find("iex-shop-hud") == null &&
            ui.monitorWindow.transform.parent.Find("iex-shop") == null,
            "old-shop-objects-absent", "legacy shop objects absent");
        ui.OpenReplicatorWindow();
        _worldInitialized = true;
        BuildSteps();
        Next(10);
    }

    private void RunSteps()
    {
        if (_stepIndex >= _steps.Count)
        {
            Finish();
            return;
        }
        var step = _steps[_stepIndex];
        if (!_stepEntered)
        {
            _stepEntered = true;
            _stepT0 = Time.realtimeSinceStartup;
            _stepFrame0 = Time.frameCount;
            step.Enter?.Invoke();
        }
        if (!step.Done()) return;
        _stepEntered = false;
        _stepIndex++;
    }

    private void AddStep(string tag, Action enter, Func<bool> done) =>
        _steps.Add(new Step { Tag = tag, Enter = enter, Done = done });

    private void Do(string tag, Action action) => AddStep(tag, action, () => true);

    private void Wait(float seconds, int minFrames = 1)
    {
        AddStep("wait:" + seconds.ToString("0.###"), null,
            () => Time.realtimeSinceStartup - _stepT0 >= seconds && Time.frameCount - _stepFrame0 >= minFrames);
    }

    private void WaitUntil(string tag, float timeoutSeconds, int minFrames, Func<bool> condition)
    {
        AddStep(tag, null, () =>
        {
            bool expired = Time.realtimeSinceStartup - _stepT0 >= timeoutSeconds ||
                           Time.frameCount - _stepFrame0 >= 600;
            return expired || (Time.frameCount - _stepFrame0 >= minFrames && condition());
        });
    }

    private void AfterShot() => Wait(0f, 8);

    private static void Capture(string name)
    {
        ScreenCapture.CaptureScreenshot(Path.Combine(Instance._root, "evidence", name + ".png"));
        Instance.Check(Screen.width >= 800 && Screen.height >= 600, name, $"screen={Screen.width}x{Screen.height}");
    }

    private static ReplicatorProbe Instance => _instance;
    private static ReplicatorProbe _instance;
    private static int _tierMonIdx, _tierMonId, _tierMonOldFilter;

    private static List<RaycastResult> Hits(Vector2 point)
    {
        var es = EventSystem.current;
        var hits = new List<RaycastResult>();
        es.RaycastAll(new PointerEventData(es) { position = point }, hits);
        return hits;
    }

    private static void ClickRaw(Transform target)
    {
        Canvas.ForceUpdateCanvases();
        var point = ScreenBounds((RectTransform)target).center;
        var hits = Hits(point);
        if (hits.Count == 0) throw new InvalidOperationException("no raycast hit: " + target.name);
        var hit = hits[0].gameObject;
        var pointer = new PointerEventData(EventSystem.current)
        {
            position = point, pressPosition = point, button = PointerEventData.InputButton.Left,
            pointerCurrentRaycast = hits[0], pointerPressRaycast = hits[0]
        };
        ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerUpHandler);
        ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerClickHandler);
    }

    private static Rect ScreenBounds(Transform trans) => ScreenBounds(trans as RectTransform);

    private static Rect ScreenBounds(RectTransform trans)
    {
        var min = UIRoot.WorldToScreenPoint(trans.TransformPoint(trans.rect.min));
        var max = UIRoot.WorldToScreenPoint(trans.TransformPoint(trans.rect.max));
        return Rect.MinMaxRect(Mathf.Min(min.x, max.x), Mathf.Min(min.y, max.y),
            Mathf.Max(min.x, max.x), Mathf.Max(min.y, max.y));
    }

    private static UIGame Ui => UIRoot.instance.uiGame;
    private Transform RepWindow => Ui.replicator.transform;
    private Transform RepToggle => RepWindow.GetComponentsInChildren<RectTransform>(true)
        .FirstOrDefault(t => t.name == "iex-exchange-toggle");
    private UISwitch RepSwitch => RepToggle != null ? RepToggle.Find("iex-exchange-switch")?.GetComponent<UISwitch>() : null;
    private Transform RepHelp => RepToggle?.Find("iex-exchange-help");
    private UIButton RepHelpButton => RepHelp?.GetComponent<UIButton>();
    private Text RepToggleLabel => RepToggle?.Find("label")?.GetComponent<Text>();
    private Transform RepQuote => RepWindow.GetComponentsInChildren<RectTransform>(true)
        .FirstOrDefault(t => t.name == "iex-replicator-quote");
    private Transform RepQuantity => RepWindow.GetComponentsInChildren<RectTransform>(true)
        .FirstOrDefault(t => t.name == "iex-replicator-quantity");
    private InputField RepQuantityField => RepQuantity != null ? RepQuantity.GetComponent<InputField>() : null;
    private Text RepTitle => Ui.replicator.windowRect.Find("panel-bg/title-text")?.GetComponent<Text>()
        ?? RepWindow.GetComponentsInChildren<Text>(true)
            .FirstOrDefault(t => t != null && (t.text == "合成器" || t.text == "建筑商店" || t.text == "Replicator" || t.text == "Building shop"));
    private Text RepButtonLabel => Ui.replicator.okButton != null
        ? Ui.replicator.okButton.transform.Find("label")?.GetComponent<Text>() : null;
    private Text RepQuoteTextObj(string name) => RepQuote?.Find(name)?.GetComponent<Text>();
    private string RepText(string name) => RepQuoteTextObj(name)?.text;
    private static RecipeProto RecipeFor(int itemId) => LDB.recipes.dataArray.First(r =>
        r != null && r.Results != null && r.Results.Length == 1 && r.Results[0] == itemId);
    private static int GridState(RecipeProto recipe)
    {
        var states = (uint[])AccessTools.Field(typeof(UIReplicatorWindow), "recipeStateArray").GetValue(Ui.replicator);
        int g = recipe.GridIndex;
        int row = (g % 1000) / 100 - 1, col = g % 100 - 1;
        if (states == null || row < 0 || row >= 8 || col < 0 || col >= 14) return -1;
        return (int)states[row * 14 + col];
    }

    private static void UnlockCatalog()
    {
        foreach (var recipe in LDB.recipes.dataArray)
            if (recipe != null) GameMain.history.recipeUnlocked.Add(recipe.ID);
    }

    private void ClearBag()
    {
        for (int i = 0; i < _bag.size; i++) _bag.grids[i] = default;
    }

    private void Give(int itemId, int stackSize, int count)
    {
        for (int i = 0; i < _bag.size; i++)
            if (_bag.grids[i].itemId == 0 || _bag.grids[i].count == 0)
            {
                _bag.grids[i] = new StorageComponent.GRID { itemId = itemId, stackSize = stackSize, count = count };
                return;
            }
    }

    private static (long Produced, long Consumed) Stats(Player player, int id)
    {
        var s = GameMain.statistics.production.factoryStatPool[player.nearestFactory.index];
        int index = s.productIndices[id];
        return index == 0 ? (0L, 0L) : (s.productPool[index].total[6], s.productPool[index].total[13]);
    }

    private static void Points(long value) => Bridge.AdjustBalance(value - Bridge.Balance());
    private static int Multiplier(int itemId) => Ui.replicator.multipliers.TryGetValue(RecipeFor(itemId).ID, out int m) ? m : 1;
    private static void SetMultiplier(int itemId, int value) => Ui.replicator.multipliers[RecipeFor(itemId).ID] = value;
    private void ToggleSwitch() => ClickRaw(RepSwitch.uiButton != null ? RepSwitch.uiButton.transform : RepToggle);

    private float WindowH => Ui.replicator.windowRect.rect.height;
    private float TreeAlpha => Ui.replicator.treeGroup.alpha;
    private bool TreeActiveSelf => Ui.replicator.treeGroup.gameObject.activeSelf;
    private bool CenterIconActive => Ui.replicator.treeGroup.transform.Find("center-icon")?.gameObject.activeSelf ?? false;
    private bool HLineActive => Ui.replicator.treeGroup.transform.Find("hline")?.gameObject.activeSelf ?? false;
    private bool QuoteVisible => RepQuote != null && RepQuote.gameObject.activeInHierarchy;
    private bool QuantityVisible => RepQuantity != null && RepQuantity.gameObject.activeInHierarchy;
    private bool ButtonVisible => Ui.replicator.okButton != null && Ui.replicator.okButton.gameObject.activeInHierarchy;
    private bool ButtonEnabled => ButtonVisible && Ui.replicator.okButton.button.interactable;
    private bool QuantityFocused => QuantityFocusProp != null && (bool)QuantityFocusProp.GetValue(null);

    private static float ExpectedWindowHeight(float tn)
    {
        if (tn <= 0f) return 656f;
        if (tn >= 0.6f) return 856f;
        float u = tn / 0.6f, u2 = u * u, u3 = u2 * u;
        float h00 = 2f * u3 - 3f * u2 + 1f;
        float h10 = u3 - 2f * u2 + u;
        float h01 = -2f * u3 + 3f * u2;
        float factor = h10 * 0.6f * 2.9756794f + h01;
        return 656f + 200f * factor;
    }

    private static float ColorDist(Color a, Color b) =>
        Vector4.Distance(new Vector4(a.r, a.g, a.b, a.a), new Vector4(b.r, b.g, b.b, b.a));

    private static float RectDiff(Rect a, Rect b) =>
        Mathf.Max(Mathf.Max(Mathf.Abs(a.xMin - b.xMin), Mathf.Abs(a.yMin - b.yMin)),
            Mathf.Max(Mathf.Abs(a.xMax - b.xMax), Mathf.Abs(a.yMax - b.yMax)));

    private static bool HasPlaceholderText()
    {
        foreach (var t in Ui.replicator.GetComponentsInChildren<Text>(true))
            if (t != null && !string.IsNullOrEmpty(t.text) && t.text.Contains("请选择物品")) return true;
        return false;
    }

    private static PointerEventData PedFor(Transform target)
    {
        Vector2 p = ScreenBounds((RectTransform)target).center;
        return new PointerEventData(EventSystem.current) { position = p, pressPosition = p, button = PointerEventData.InputButton.Left };
    }

    private void BuildSteps()
    {
        // Ensure exchange mode starts OFF regardless of cloned TEST cfg value.
        Do("ensure-off", () => { if (RepSwitch != null && RepSwitch.isOn) ToggleSwitch(); });
        Wait(0.45f, 12);

        Do("off-base-and-shot", () =>
        {
            Check(RepTitle?.text == "合成器" && RepButtonLabel?.text == "制造" && RepSwitch != null && !RepSwitch.isOn &&
                !QuoteVisible && !QuantityVisible && !ButtonEnabled &&
                Ui.replicator.multiValueText.enabled && Mathf.Abs(WindowH - 656f) < 1f && TreeAlpha < 0.01f,
                "replicator-off-base",
                $"title={RepTitle?.text}; button={RepButtonLabel?.text}; H={WindowH:F1}; alpha={TreeAlpha:F3}; nativeText={Ui.replicator.multiValueText.enabled}");
            SetMultiplier(Belt, 4);
            Capture("replicator-off");
        });
        AfterShot();

        Do("ensure-building-tab", () => ClickRaw(Ui.replicator.typeButton1.transform));
        Wait(0.4f, 10);
        Do("toggle-on-empty", () =>
        {
            var sw = RepSwitch;
            float before = sw.thumbPosX;
            ToggleSwitch();
            _thumbAtClick = sw.thumbPosX;
            _thumbTargetAtClick = sw.targetThumbPosX;
            _thumbNotSnapped = Mathf.Abs(before - sw.targetThumbPosX) > 1f &&
                               Mathf.Abs(_thumbAtClick - _thumbTargetAtClick) > 1f;
        });
        Wait(0.5f, 12);
        Do("empty-state-and-shot", () =>
        {
            var sw = RepSwitch;
            Check(_thumbNotSnapped && sw != null && Mathf.Abs(sw.thumbPosX - sw.targetThumbPosX) < 0.1f,
                "replicator-switch-glides-not-snaps",
                $"atClick={_thumbAtClick:F2}; targetAtClick={_thumbTargetAtClick:F2}; final={sw?.thumbPosX:F3}; target={sw?.targetThumbPosX:F2}");
            var r = Ui.replicator;
            Check(RepTitle?.text == "建筑商店" && RepButtonLabel?.text == "兑换" && sw != null && sw.isOn &&
                Mathf.Abs(WindowH - 656f) < 1f && TreeAlpha < 0.001f && !TreeActiveSelf &&
                !ButtonVisible && !ButtonEnabled && !QuoteVisible && !QuantityVisible &&
                !r.multiValueText.enabled && !CenterIconActive &&
                r.plusButton != null && r.plusButton.gameObject.activeSelf && !r.plusButton.gameObject.activeInHierarchy &&
                !HasPlaceholderText() && (GridState(RecipeFor(IronIngot)) & 8) != 0,
                "replicator-empty-state",
                $"H={WindowH:F2}; alpha={TreeAlpha:F4}; treeActive={TreeActiveSelf}; okVis={ButtonVisible}; qVis={QuantityVisible}; nativeText={r.multiValueText.enabled}; unlistedRed={GridState(RecipeFor(IronIngot))}");
            Rect wb = ScreenBounds(r.windowRect);
            Log($"winbounds={wb.xMin:F2},{wb.yMin:F2},{wb.xMax:F2},{wb.yMax:F2};screen={Screen.width}x{Screen.height}");
            Capture("replicator-empty");
        });
        AfterShot();

        Do("item-tab-empty", () => ClickRaw(Ui.replicator.typeButton2.transform));
        Wait(0.45f, 12);
        Do("empty-item-state-and-shot", () =>
        {
            Check(RepTitle?.text == "建筑商店" && RepSwitch != null && RepSwitch.isOn &&
                Ui.replicator.typeButton2.button.interactable == false &&
                Mathf.Abs(WindowH - 656f) < 1f && TreeAlpha < 0.001f && !TreeActiveSelf &&
                !ButtonVisible && !QuoteVisible && !QuantityVisible &&
                (GridState(RecipeFor(Belt)) & 8) == 0,
                "replicator-empty-item-tab",
                $"H={WindowH:F2}; alpha={TreeAlpha:F4}; treeActive={TreeActiveSelf}; okVis={ButtonVisible}; beltGrid={GridState(RecipeFor(Belt))}");
            Capture("replicator-empty-item");
        });
        AfterShot();

        // Open tween: mid height growth while alpha still near 0, then full 856 & alpha 1.
        Do("start-select-belt-from-empty", () =>
        {
            _tweenStartRealtime = Time.realtimeSinceStartup;
            Ui.replicator.SetSelectedRecipe(RecipeFor(Belt), true);
        });
        AddStep("open-mid-check-and-shot", null, () =>
        {
            float tn1 = Ui.replicator.treeTweener1.normalizedTime;
            bool inWindow = tn1 > 0.12f && tn1 < 0.45f;
            bool expired = Time.realtimeSinceStartup - _tweenStartRealtime > 1.5f || Time.frameCount - _stepFrame0 > 600;
            if (!inWindow && !expired) return false;
            float tn2 = Ui.replicator.treeTweener2.normalizedTime;
            float expectedH = ExpectedWindowHeight(tn1);
            Check(inWindow && WindowH > 680f && WindowH < 850f &&
                Mathf.Abs(WindowH - expectedH) < 2.5f && Mathf.Abs(tn1 - tn2) < 0.05f &&
                TreeAlpha < 0.001f && TreeActiveSelf && !Ui.replicator.treeGroup.interactable,
                "replicator-tween-open-mid-state",
                $"tn1={tn1:F3}; tn2={tn2:F3}; H={WindowH:F2}; expectedH={expectedH:F2}; alpha={TreeAlpha:F4}; dt={Time.realtimeSinceStartup - _tweenStartRealtime:F3}s");
            Capture("replicator-tween-open-mid");
            return true;
        });
        AfterShot();
        Wait(0.45f, 10);
        Do("open-end-and-normal", () =>
        {
            var r = Ui.replicator;
            Check(Mathf.Abs(WindowH - 856f) < 1f && TreeAlpha > 0.999f && TreeActiveSelf && r.treeGroup.interactable &&
                ButtonVisible && QuoteVisible && QuantityVisible,
                "replicator-tween-open-end-state",
                $"H={WindowH:F2}; alpha={TreeAlpha:F4}; treeActive={TreeActiveSelf}; interactable={r.treeGroup.interactable}");

            Rect okR = ScreenBounds(r.okButton.transform as RectTransform);
            Rect cntR = ScreenBounds(r.minusButton.transform.parent as RectTransform);
            Rect minR = ScreenBounds(r.minusButton.transform as RectTransform);
            Rect plusR = ScreenBounds(r.plusButton.transform as RectTransform);
            Rect trayR = ScreenBounds(r.windowRect.Find("recipe-group/recipe-bg") as RectTransform);
            _okRectExchange = okR;
            _countRectExchange = cntR;

            bool noOverlap = true;
            bool cardLayoutOk = true;
            string[,] cardSpecs = {
                { "affordable-card", "affordable-accent", "affordable-label", "affordable" },
                { "cost-card", "cost-accent", "cost-label", "cost" },
                { "actual-card", "actual-accent", "actual-label", "actual" }
            };
            float prevCardRight = float.NegativeInfinity;
            for (int i = 0; i < 3; i++)
            {
                Transform cardT = RepQuote.Find(cardSpecs[i, 0]);
                Transform accT = RepQuote.Find(cardSpecs[i, 1]);
                Transform lblT = RepQuote.Find(cardSpecs[i, 2]);
                Transform valT = RepQuote.Find(cardSpecs[i, 3]);
                if (cardT == null || accT == null || lblT == null || valT == null) { cardLayoutOk = false; continue; }
                Rect cr = ScreenBounds(cardT), lr = ScreenBounds(lblT), vr = ScreenBounds(valT);
                var cardImg = cardT.GetComponent<Image>();
                var accImg = accT.GetComponent<Image>();
                var lblText = lblT.GetComponent<Text>();
                var valText = valT.GetComponent<Text>();
                if (cardImg == null || cardImg.sprite == null || accImg == null || lblText == null || valText == null)
                {
                    cardLayoutOk = false;
                    continue;
                }
                // Label and hero value share the card inner left edge (12 UI padding).
                if (Mathf.Abs(lr.xMin - (cr.xMin + 12f)) > 1.5f || Mathf.Abs(vr.xMin - (cr.xMin + 12f)) > 1.5f)
                    cardLayoutOk = false;
                // Label above value; hero 20pt bold font differs from regular 13pt label font.
                if (lr.yMin < vr.yMax - 0.5f || valText.fontSize < 19 || lblText.fontSize > 14 ||
                    (valText.font != null && lblText.font != null && valText.font == lblText.font))
                    cardLayoutOk = false;
                if (accImg.color.a < 0.5f || accImg.material != accImg.defaultMaterial ||
                    cardImg.material != cardImg.defaultMaterial) cardLayoutOk = false;
                if (cr.xMin < prevCardRight - 0.5f || vr.xMax > cr.xMax + 0.5f) cardLayoutOk = false;
                if (cr.Overlaps(okR) || cr.Overlaps(cntR) || cr.Overlaps(minR) || cr.Overlaps(plusR) || cr.Overlaps(trayR)) noOverlap = false;
                prevCardRight = cr.xMax;
            }

            bool headerOk = true;
            Rect nameR = ScreenBounds(RepQuote.Find("name"));
            Rect priceLabelR = ScreenBounds(RepQuote.Find("price-label"));
            Rect priceR = ScreenBounds(RepQuote.Find("price"));
            Rect pointsLabelR = ScreenBounds(RepQuote.Find("points-label")), noticeR = ScreenBounds(RepQuote.Find("notice"));
            Rect pointsValR = ScreenBounds(RepQuote.Find("points"));
            var statusT = RepQuote.Find("status-strip");
            Rect statusR = statusT != null ? ScreenBounds(statusT) : Rect.zero;
            if (statusT == null || nameR.yMin < priceLabelR.yMax - 0.5f) headerOk = false;
            if (pointsLabelR.center.y <= pointsValR.center.y || Mathf.Abs(pointsLabelR.xMin - pointsValR.xMin) > 0.5f) headerOk = false;
            if (noticeR.xMin < statusR.xMin - 0.5f || noticeR.xMax > statusR.xMax + 0.5f ||
                noticeR.yMin < statusR.yMin - 0.5f || noticeR.yMax > statusR.yMax + 0.5f) headerOk = false;
            float labelTextW = RepQuoteTextObj("price-label").preferredWidth;
            float priceGap = priceR.xMin - (priceLabelR.xMin + labelTextW);
            if (priceGap < 6f || priceGap > 12f) headerOk = false;

            // Every quote text rect stays clear of native round button, count bar and tray.
            foreach (Transform child in RepQuote)
            {
                if (child.GetComponent<Text>() == null) continue;
                Rect rr = ScreenBounds(child);
                if (rr.Overlaps(okR) || rr.Overlaps(cntR) || rr.Overlaps(minR) || rr.Overlaps(plusR) || rr.Overlaps(trayR)) noOverlap = false;
            }
            bool textSettingsOk = true;
            foreach (Transform child in RepQuote)
            {
                var t = child.GetComponent<Text>();
                if (t == null) continue;
                if (t.verticalOverflow != VerticalWrapMode.Overflow || t.horizontalOverflow != HorizontalWrapMode.Overflow ||
                    t.raycastTarget || t.material != t.defaultMaterial) textSettingsOk = false;
            }
            bool noRootBg = RepQuote.GetComponent<Image>() == null && RepQuantity.GetComponent<Image>() == null &&
                RepQuote.Find("divider") == null;
            Check(cardLayoutOk && headerOk && noOverlap && textSettingsOk && noRootBg &&
                RepQuote.IsChildOf(r.treeGroup.transform) &&
                !CenterIconActive && !HLineActive,
                "replicator-layout-aligned",
                $"cards={cardLayoutOk}; header={headerOk}; noOverlap={noOverlap}; textCfg={textSettingsOk}; cleanRoot={noRootBg}; priceGap={priceGap:F1}");

            bool iconOk = RepQuote.Find("icon-slot/icon")?.GetComponent<Image>() is Image im && im.enabled && im.sprite != null;
            bool colorsOk = ColorDist(RepQuoteTextObj("price").color, new Color32(0xFF, 0xFF, 0xFF, 0xFF)) < 0.02f &&
                            ColorDist(RepQuoteTextObj("actual").color, new Color32(0x63, 0xE8, 0x8B, 0xFF)) < 0.02f &&
                            ColorDist(RepQuoteTextObj("notice").color, new Color32(0xFF, 0xFF, 0xFF, 0xFF)) < 0.02f &&
                            RepQuote.Find("actual-accent") != null &&
                            RepQuote.Find("actual-accent").GetComponent<Image>() != null &&
                            ColorDist(RepQuote.Find("actual-accent").GetComponent<Image>().color, new Color32(0x63, 0xE8, 0x8B, 0xB4)) < 0.02f;
            Check(RepText("name") == LDB.items.Select(Belt)?.name && RepText("price-label") == "单价" && RepText("price") == "4 点" &&
                RepText("points-label") == "共享点数" && RepText("points") == "43,800" &&
                RepText("affordable-label") == "点数可兑" && RepText("affordable") == "10,950 件" &&
                RepText("cost-label") == "本次合计" && RepText("cost") == "48 点" &&
                RepText("actual-label") == "实际可兑" && RepText("actual") == "12 件 / 48 点" &&
                RepText("notice") == "对应原生倍率 4x" &&
                QuoteVisible && QuantityVisible && RepQuantityField?.text == "12" &&
                ButtonEnabled && Multiplier(Belt) == 4 && !r.multiValueText.enabled && iconOk && colorsOk,
                "replicator-recipe-quantity",
                $"price={RepText("price")}; points={RepText("points")}; affordable={RepText("affordable")}; cost={RepText("cost")}; actual={RepText("actual")}; notice={RepText("notice")}; qty={RepQuantityField?.text}; colors={colorsOk}; icon={iconOk}");
            Capture("replicator-tween-open-end");
        });
        AfterShot();
        Do("normal-shot", () =>
        {
            Check(QuoteVisible && QuantityVisible && ButtonEnabled && Mathf.Abs(WindowH - 856f) < 1f,
                "replicator-normal-stable", $"qty={RepQuantityField?.text}; H={WindowH:F2}");
            Capture("replicator-normal");
        });
        AfterShot();

        // Pure-white toggle label, native question-mark icon and native UIButtonTip hover (ZH).
        Do("help-white-and-ready", () =>
        {
            var tl = RepToggleLabel;
            Check(tl != null && tl.text == "商店模式" && tl.color.r > 0.98f && tl.color.g > 0.98f &&
                tl.color.b > 0.98f && tl.color.a > 0.98f && tl.material == tl.defaultMaterial && tl.gameObject.activeInHierarchy,
                "replicator-toggle-label-white",
                $"text={tl?.text}; color={tl?.color}; matDefault={(tl != null && tl.material == tl.defaultMaterial)}");

            var hb = RepHelpButton;
            var hrt = RepHelp as RectTransform;
            bool ok = hb != null && hrt != null && hrt.gameObject.activeInHierarchy;
            var img = hb != null ? hb.GetComponent<Image>() : null;
            var col = hrt != null ? hrt.Find("col") : null;
            var colImg = col != null ? col.GetComponent<Image>() : null;
            if (ok)
            {
                ok = img != null && img.sprite != null && img.sprite.name == "test-question-mark-32px" &&
                     colImg != null && colImg.raycastTarget && !img.raycastTarget &&
                     hb.button == null && hb.transitions != null && hb.transitions.Length > 0 &&
                      hb.transitions[0].target == img && hb.tips.corner == 1 && hb.tips.width == 0f &&
                      Mathf.Abs(hb.tips.delay - 0.3f) < 0.01f &&
                      hb.tips.tipTitle == "商店模式" &&
                      hb.tips.tipText == "来源 MOD：物品兑换器（Item Exchanger）";
            }
            var hits = hrt != null ? Hits(ScreenBounds(hrt).center) : new List<RaycastResult>();
            bool topHitIsHelp = hrt != null && hits.Count > 0 && hits[0].gameObject != null && hits[0].gameObject.transform.IsChildOf(hrt);
            Rect hbR = hrt != null ? ScreenBounds(hrt) : Rect.zero;
            Rect swR = RepSwitch != null ? ScreenBounds(RepSwitch.transform as RectTransform) : Rect.zero;
            Rect tlR = tl != null ? ScreenBounds(tl.rectTransform) : Rect.zero;
            var nativeSwT = Ui.replicator.instantItemSwitch != null ? Ui.replicator.instantItemSwitch.transform as RectTransform : null;
            Rect nativeSwR = nativeSwT != null ? ScreenBounds(nativeSwT) : Rect.zero;
            Rect timerR = Ui.replicator.queueTotalTimeText != null ? ScreenBounds(Ui.replicator.queueTotalTimeText.rectTransform) : Rect.zero;
            // Order [?] [商店模式] [switch]; switch right edge aligned to native sandbox switch right edge.
            bool posOk = hrt != null && RepSwitch != null && tl != null && nativeSwT != null &&
                         !hbR.Overlaps(swR) && !hbR.Overlaps(tlR) && !tlR.Overlaps(swR) &&
                         !hbR.Overlaps(timerR) &&
                         Mathf.Abs(tlR.xMin - hbR.xMax - 8f) < 2f &&
                         Mathf.Abs(swR.xMin - tlR.xMax - 8f) < 2f &&
                         Mathf.Abs(swR.xMax - nativeSwR.xMax) < 1f;
            string firstHit = hits.Count > 0 && hits[0].gameObject != null ? hits[0].gameObject.name : "none";
            Check(ok && topHitIsHelp && posOk, "replicator-help-button-ready",
                $"tipsOk={ok}; raycastTop={topHitIsHelp}(hits={hits.Count}, first={firstHit}); posOk={posOk}; swRight={swR.xMax:F2}/native={nativeSwR.xMax:F2}");
        });
        Do("help-hover-enter-zh", () =>
        {
            if (RepHelpButton != null) RepHelpButton.OnPointerEnter(PedFor(RepHelp));
        });
        Wait(0.5f, 30);
        Do("help-hover-check-zh", () =>
        {
            var activeTip = UnityEngine.Object.FindObjectsOfType<UIButtonTip>()
                .FirstOrDefault(t => t != null && t.gameObject.activeInHierarchy);
            _helpTipObj = activeTip;
            string titleTxt = activeTip != null && activeTip.titleComp != null ? activeTip.titleComp.text : "";
            string bodyTxt = activeTip != null && activeTip.subTextComp != null ? activeTip.subTextComp.text : "";
            Rect tipR = activeTip != null ? ScreenBounds(activeTip.trans) : Rect.zero;
            bool inScreen = activeTip != null && tipR.xMin >= 0f && tipR.xMax <= Screen.width + 1f &&
                            tipR.yMin >= 0f && tipR.yMax <= Screen.height + 1f;
            bool ok = RepHelpButton != null && RepHelpButton.tipShowing && activeTip != null &&
                      titleTxt == "商店模式" &&
                      bodyTxt == "来源 MOD：物品兑换器（Item Exchanger）" &&
                      activeTip.trans.sizeDelta.x >= 200f && activeTip.trans.sizeDelta.x < 460f &&
                      tipR.height > 30f && tipR.height < 100f && inScreen;
            Check(ok, "replicator-help-tip-zh-shown",
                $"tipShowing={RepHelpButton?.tipShowing}; title={titleTxt}; bodyLen={bodyTxt.Length}; rect={tipR}; inScreen={inScreen}");
            Capture("replicator-help-tooltip");
        });
        AfterShot();
        Do("help-hover-exit-zh", () =>
        {
            if (RepHelpButton != null) RepHelpButton.OnPointerExit(PedFor(RepHelp));
        });
        Wait(0.12f, 6);
        Do("help-hover-dismiss-zh", () =>
        {
            Check(RepHelpButton != null && !RepHelpButton.tipShowing &&
                (_helpTipObj == null || !_helpTipObj.gameObject.activeInHierarchy),
                "replicator-help-tip-dismiss", $"tipShowing={RepHelpButton?.tipShowing}");
        });

        // Non-multiple quantity, step buttons.
        Do("set-q4", () => RepQuantityField.text = "4");
        Wait(0.1f, 6);
        Do("free-form-and-nonmultiple-shot", () =>
        {
            Check(RepQuantityField?.text == "4" && RepText("cost") == "16 点" &&
                RepText("actual") == "4 件 / 16 点" && RepText("notice") == "原生 2x（向上取整）" &&
                Multiplier(Belt) == 2 && ButtonEnabled,
                "replicator-free-form-quantity",
                $"qty={RepQuantityField?.text}; cost={RepText("cost")}; actual={RepText("actual")}; notice={RepText("notice")}; native={Multiplier(Belt)}");
            Capture("replicator-nonmultiple");
        });
        AfterShot();

        Do("plus-click", () => ClickRaw(Ui.replicator.plusButton.transform));
        Wait(0.1f, 6);
        Do("step-plus-check", () =>
        {
            Check(RepQuantityField?.text == "7" && RepText("cost") == "28 点" &&
                RepText("actual") == "7 件 / 28 点" && Multiplier(Belt) == 3,
                "replicator-recipe-step-plus",
                $"qty={RepQuantityField?.text}; cost={RepText("cost")}; actual={RepText("actual")}; native={Multiplier(Belt)}");
        });
        Do("minus-click", () => ClickRaw(Ui.replicator.minusButton.transform));
        Wait(0.1f, 6);
        Do("step-minus-check", () =>
        {
            Check(RepQuantityField?.text == "4" && RepText("cost") == "16 点" && Multiplier(Belt) == 2,
                "replicator-recipe-step-minus",
                $"qty={RepQuantityField?.text}; cost={RepText("cost")}; native={Multiplier(Belt)}");
        });

        Do("prep-buy", () =>
        {
            RepQuantityField.text = "12";
            ClearBag();
            Points(43800);
        });
        Wait(0.1f, 6);
        Do("buy-ready-and-click", () =>
        {
            Check(RepQuantityField?.text == "12" && RepText("actual") == "12 件 / 48 点" && ButtonEnabled,
                "replicator-normal-quote-ready", $"qty={RepQuantityField?.text}; actual={RepText("actual")}; enabled={ButtonEnabled}");
            _repCount = _bag.GetItemCount(Belt);
            _repBalance = Bridge.Balance();
            _repStats = Stats(GameMain.mainPlayer, Belt);
            ClickRaw(Ui.replicator.okButton.transform);
        });
        Wait(0.12f, 8);
        Do("buy-verify", () =>
        {
            var after = Stats(GameMain.mainPlayer, Belt);
            Check(_bag.GetItemCount(Belt) - _repCount == 12 && _repBalance - Bridge.Balance() == 48 &&
                after.Produced - _repStats.Produced == 12 && after.Consumed == _repStats.Consumed,
                "replicator-normal-buy",
                $"received={_bag.GetItemCount(Belt) - _repCount}; charged={_repBalance - Bridge.Balance()}; produced={after.Produced - _repStats.Produced}");
        });

        // Poor state: order total stays Price*Q, disabled colors snap to disabledColor.
        Do("poor-setup", () => { Points(1200); RepQuantityField.text = "1000"; });
        Wait(0.45f, 30);
        Do("poor-check-and-shot", () =>
        {
            Check(RepText("price") == "4 点" && RepText("cost") == "4,000 点" && RepText("affordable") == "300 件" &&
                RepText("actual") == "300 件 / 1,200 点" && RepText("notice") == "点数不足" &&
                !ButtonEnabled && RepQuantityField?.text == "1000",
                "replicator-poor-quote",
                $"cost={RepText("cost")}; affordable={RepText("affordable")}; actual={RepText("actual")}; notice={RepText("notice")}; enabled={Ui.replicator.okButton.button.interactable}");
            var okUi = Ui.replicator.okButton;
            var tr0 = okUi.transitions[0];
            var tr1 = okUi.transitions[1];
            Check(!okUi.button.interactable &&
                ColorDist(tr1.target.color, tr1.disabledColor) < 0.005f &&
                ColorDist(tr0.target.color, tr0.disabledColor) < 0.005f,
                "replicator-poor-disabled-colors",
                $"labelCol={tr1.target.color}; labelDis={tr1.disabledColor}; ringCol={tr0.target.color}");
            Capture("replicator-poor");
        });
        AfterShot();
        Do("poor-restore", () => { Points(43800); RepQuantityField.text = "12"; });
        Wait(0.12f, 6);
        Do("poor-recovered-check", () =>
        {
            Check(ButtonEnabled && RepText("cost") == "48 点" && RepText("actual") == "12 件 / 48 点",
                "replicator-poor-recovered", $"cost={RepText("cost")}; enabled={ButtonEnabled}");
        });

        // Hover / press native UIButton transitions on enabled round button.
        var pedOk = PedFor(Ui.replicator.okButton.transform);
        Do("hover-reset", () =>
        {
            _bagCountBeforeHover = _bag.GetItemCount(Belt);
            _balanceBeforeHover = Bridge.Balance();
            Ui.replicator.okButton.OnPointerExit(pedOk);
        });
        Wait(0.25f, 8);
        Do("hover-enter", () => Ui.replicator.okButton.OnPointerEnter(pedOk));
        Wait(0.12f, 5);
        Do("hover-check-and-shot", () =>
        {
            var okUi = Ui.replicator.okButton;
            var tr = okUi.transitions[1];
            float distNowToHover = ColorDist(tr.target.color, tr.mouseoverColor);
            float distNormToHover = ColorDist(tr.normalColor, tr.mouseoverColor);
            Check(okUi._isPointerEnter && distNormToHover > 0.05f &&
                ColorDist(tr.target.color, tr.normalColor) > 0.01f && distNowToHover < distNormToHover - 0.005f,
                "replicator-hover-transition",
                $"enter={okUi._isPointerEnter}; labelCol={tr.target.color}; norm={tr.normalColor}; hover={tr.mouseoverColor}");
            Capture("replicator-hover");
        });
        AfterShot();
        Do("press-down", () =>
        {
            _hoverImgColor = Ui.replicator.okButton.transitions[2].target.color;
            Ui.replicator.okButton.OnPointerDown(pedOk);
        });
        Wait(0.12f, 5);
        Do("press-check-and-shot", () =>
        {
            var okUi = Ui.replicator.okButton;
            bool down = IsPointerDownField != null && (bool)IsPointerDownField.GetValue(okUi);
            var tr = okUi.transitions[2];
            float distToPress = ColorDist(tr.target.color, tr.pressedColor);
            float distHoverToPress = ColorDist(_hoverImgColor, tr.pressedColor);
            Check(okUi._isPointerEnter && down && distHoverToPress > 0.01f &&
                ColorDist(tr.target.color, _hoverImgColor) > 0.002f && distToPress < distHoverToPress,
                "replicator-press-transition",
                $"down={down}; imgCol={tr.target.color}; hoverImg={_hoverImgColor}; press={tr.pressedColor}; bagUnchanged={_bag.GetItemCount(Belt) == _bagCountBeforeHover}");
            Check(_bag.GetItemCount(Belt) == _bagCountBeforeHover && Bridge.Balance() == _balanceBeforeHover,
                "replicator-hover-press-no-trade", $"bag={_bag.GetItemCount(Belt)}; balance={Bridge.Balance()}");
            Capture("replicator-press");
        });
        AfterShot();
        Do("pointer-release", () =>
        {
            Ui.replicator.okButton.OnPointerUp(pedOk);
            Ui.replicator.okButton.OnPointerExit(pedOk);
        });
        Wait(0.4f, 12);
        Do("button-restore-check", () =>
        {
            var okUi = Ui.replicator.okButton;
            bool down = IsPointerDownField != null && (bool)IsPointerDownField.GetValue(okUi);
            var tr = okUi.transitions[1];
            Check(!okUi._isPointerEnter && !down && ColorDist(tr.target.color, tr.normalColor) < 0.02f,
                "replicator-button-color-restored",
                $"enter={okUi._isPointerEnter}; down={down}; labelCol={tr.target.color}; normal={tr.normalColor}");
        });

        // Toggle OFF / ON with selection: native tree restore and controls unmoved.
        Do("toggle-off-selected", () => ToggleSwitch());
        Wait(0.45f, 12);
        Do("toggle-off-check-and-shot", () =>
        {
            _okRectOff = ScreenBounds(Ui.replicator.okButton.transform as RectTransform);
            _countRectOff = ScreenBounds(Ui.replicator.minusButton.transform.parent as RectTransform);
            Check(RepTitle?.text == "合成器" && RepButtonLabel?.text == "制造" && RepSwitch != null && !RepSwitch.isOn &&
                !QuoteVisible && !QuantityVisible && Ui.replicator.multiValueText.enabled &&
                Multiplier(Belt) == 4 && Mathf.Abs(WindowH - 856f) < 1f && TreeAlpha > 0.99f &&
                CenterIconActive && HLineActive,
                "replicator-toggle-off",
                $"title={RepTitle?.text}; button={RepButtonLabel?.text}; H={WindowH:F2}; alpha={TreeAlpha:F3}; center={CenterIconActive}; hline={HLineActive}; nativeText={Ui.replicator.multiValueText.text}");
            Capture("replicator-off-selected");
        });
        Do("native-controls-unmoved-check", () =>
        {
            Check(RectDiff(_okRectExchange, _okRectOff) < 0.5f && RectDiff(_countRectExchange, _countRectOff) < 0.5f,
                "replicator-native-controls-unmoved",
                $"okDiff={RectDiff(_okRectExchange, _okRectOff):F3}; countDiff={RectDiff(_countRectExchange, _countRectOff):F3}");
        });
        AfterShot();
        Do("toggle-on-again", () => ToggleSwitch());
        Wait(0.45f, 12);
        Do("toggle-on-check", () =>
        {
            Check(RepTitle?.text == "建筑商店" && RepSwitch != null && RepSwitch.isOn &&
                QuoteVisible && QuantityVisible && RepQuantityField?.text == "12" &&
                !CenterIconActive && !HLineActive && !Ui.replicator.multiValueText.enabled &&
                TreeAlpha > 0.999f && Mathf.Abs(WindowH - 856f) < 1f,
                "replicator-toggle-preserves-quantity",
                $"title={RepTitle?.text}; qty={RepQuantityField?.text}; center={CenterIconActive}; nativeText={Ui.replicator.multiValueText.enabled}");
        });
        Do("toggle-off-for-native", () => ToggleSwitch());
        Wait(0.45f, 12);
        Do("toggle-off-again-check", () =>
        {
            Check(RepSwitch != null && !RepSwitch.isOn && !QuoteVisible && Ui.replicator.multiValueText.enabled,
                "replicator-toggle-off-again", $"isOn={RepSwitch?.isOn}; nativeText={Ui.replicator.multiValueText.enabled}");
            SetMultiplier(Belt, 10);
        });
        Wait(0.08f, 4);
        Do("native-plus-10", () =>
        {
            Check(Multiplier(Belt) == 10, "native-multiplier-10", Multiplier(Belt).ToString());
            ClickRaw(Ui.replicator.plusButton.transform);
        });
        Wait(0.08f, 4);
        Do("native-plus-11", () =>
        {
            Check(Multiplier(Belt) == 11, "native-multiplier-past-10", Multiplier(Belt).ToString());
            Ui.replicator.SetSelectedRecipe(RecipeFor(IronIngot), true);
            SetMultiplier(IronIngot, 12);
            ClearBag();
            Give(IronOre, 100, 100);
        });
        Wait(0.4f, 10);
        Do("native-craft-click", () =>
        {
            Check(RepTitle?.text == "合成器" && RepButtonLabel?.text == "制造",
                "native-craft-mode", $"title={RepTitle?.text}; button={RepButtonLabel?.text}");
            int rid = RecipeFor(IronIngot).ID;
            _ironTaskCountBefore = 0;
            var tasks = GameMain.mainPlayer.mecha.forge.tasks;
            if (tasks != null) foreach (var t in tasks) if (t != null && t.recipeId == rid) _ironTaskCountBefore += t.count;
            OkMethod.Invoke(Ui.replicator, new object[] { 0, true });
        });
        Wait(0.05f, 3);
        Do("native-craft-check", () =>
        {
            int rid = RecipeFor(IronIngot).ID;
            long after = 0;
            var tasks = GameMain.mainPlayer.mecha.forge.tasks;
            if (tasks != null) foreach (var t in tasks) if (t != null && t.recipeId == rid) after += t.count;
            Check(after - _ironTaskCountBefore == 12,
                "native-craft-over-10", $"tasks={tasks?.Count}; delta={after - _ironTaskCountBefore}");
            ClearBag();
            SetMultiplier(Belt, 1);
        });

        // Unlisted item quote state and red grid state.
        Do("select-unlisted", () =>
        {
            Ui.replicator.SetSelectedRecipe(RecipeFor(IronIngot), true);
            if (RepSwitch != null && !RepSwitch.isOn) ToggleSwitch();
        });
        Wait(0.5f, 12);
        Do("unlisted-check-and-shot", () =>
        {
            string expectedName = LDB.items.Select(IronIngot)?.name;
            Check(!string.IsNullOrEmpty(expectedName) && RepText("name") == expectedName &&
                RepText("price") == "-" && RepText("affordable") == "-" &&
                RepText("cost") == "-" && RepText("actual") == "-" &&
                RepText("notice") == "不可兑换" && !ButtonEnabled &&
                (GridState(RecipeFor(IronIngot)) & 8) != 0 && Mathf.Abs(WindowH - 856f) < 1f,
                "replicator-unlisted-quote",
                $"name={RepText("name")}; notice={RepText("notice")}; stateIron={GridState(RecipeFor(IronIngot))}; enabled={Ui.replicator.okButton.button.interactable}");
            Capture("replicator-unlisted");
        });
        AfterShot();

        // Locked state via reversible recipeUnlocked removal on Belt.
        Do("select-belt-before-lock", () => Ui.replicator.SetSelectedRecipe(RecipeFor(Belt), true));
        Wait(0.45f, 12);
        Do("apply-temp-lock", () =>
        {
            RepQuantityField.text = "12";
            var item = LDB.items.Select(Belt);
            _lockedRecipes = item.recipes;
            _lockedHadBefore = _lockedRecipes.Select(r => GameMain.history.recipeUnlocked.Contains(r.ID)).ToArray();
            foreach (var r in _lockedRecipes) GameMain.history.recipeUnlocked.Remove(r.ID);
        });
        Wait(0.15f, 8);
        Do("locked-check-and-shot", () =>
        {
            Check(!GameMain.history.ItemUnlocked(Belt) && RepText("notice") == "尚未解锁" &&
                !ButtonEnabled && RepText("price") == "4 点" &&
                RepText("actual") == "0 件 / 0 点" && RepText("cost") == "48 点",
                "replicator-locked-quote",
                $"unlocked={GameMain.history.ItemUnlocked(Belt)}; notice={RepText("notice")}; cost={RepText("cost")}; actual={RepText("actual")}");
            Capture("replicator-locked");
        });
        AfterShot();
        Do("restore-unlock", () =>
        {
            for (int i = 0; i < _lockedRecipes.Count; i++)
            {
                if (_lockedHadBefore[i]) GameMain.history.recipeUnlocked.Add(_lockedRecipes[i].ID);
                else GameMain.history.recipeUnlocked.Remove(_lockedRecipes[i].ID);
            }
            RefreshIconsMethod.Invoke(Ui.replicator, null);
        });
        Wait(0.15f, 8);
        Do("locked-restored-check", () =>
        {
            Check(GameMain.history.ItemUnlocked(Belt) && ButtonEnabled && RepText("notice") == "对应原生倍率 4x",
                "replicator-locked-restored",
                $"unlocked={GameMain.history.ItemUnlocked(Belt)}; notice={RepText("notice")}; enabled={ButtonEnabled}");
        });

        // Native pause opens escMenu and UIGame._OnUpdate skips child window updates.
        // Verify exchange is still refused while paused and native UI resumes cleanly.
        Do("pause-game", () =>
        {
            _bagCountBeforeKeys = _bag.GetItemCount(Belt);
            _balBeforeKeys = Bridge.Balance();
            GameMain.Pause();
        });
        Wait(0.25f, 10);
        Do("paused-check-and-shot", () =>
        {
            OkMethod.Invoke(Ui.replicator, new object[] { 0, true });
            Check(GameMain.isPaused && Ui.escMenu != null && Ui.escMenu.active &&
                _bag.GetItemCount(Belt) == _bagCountBeforeKeys && Bridge.Balance() == _balBeforeKeys,
                "replicator-paused-no-trade",
                $"paused={GameMain.isPaused}; escMenu={Ui.escMenu != null && Ui.escMenu.active}; bagDelta={_bag.GetItemCount(Belt) - _bagCountBeforeKeys}; balDelta={Bridge.Balance() - _balBeforeKeys}");
            Capture("replicator-paused");
        });
        AfterShot();
        Do("resume-game", () => GameMain.Resume());
        Wait(0.25f, 10);
        Do("resumed-check", () =>
        {
            Check(!GameMain.isPaused && (Ui.escMenu == null || !Ui.escMenu.active) && ButtonEnabled, "replicator-resumed-ready",
                $"paused={GameMain.isPaused}; escMenu={Ui.escMenu != null && Ui.escMenu.active}; enabled={ButtonEnabled}");
        });

        // Input focus, invalid value and anti-misfire of +/- and OK handlers.
        Do("input-focus-invalid", () =>
        {
            RepQuantityField.Select();
            RepQuantityField.ActivateInputField();
            RepQuantityField.text = "0";
        });
        Wait(0.1f, 6);
        Do("input-focus-check-and-trigger-handlers", () =>
        {
            Check(QuantityFocused && RepQuantityField != null && RepQuantityField.isFocused &&
                RepText("notice") == "请输入 1-1000" && RepText("cost") == "-" &&
                RepText("actual") == "-" && !ButtonEnabled && RepQuantityField.text == "0",
                "replicator-input-focus-state",
                $"focused={QuantityFocused}/{RepQuantityField?.isFocused}; notice={RepText("notice")}; cost={RepText("cost")}; qty={RepQuantityField?.text}");
            _bagCountBeforeKeys = _bag.GetItemCount(Belt);
            _balBeforeKeys = Bridge.Balance();
            _multBeforeKeys = Multiplier(Belt);
            PlusMethod.Invoke(Ui.replicator, new object[] { 0 });
            MinusMethod.Invoke(Ui.replicator, new object[] { 0 });
            OkMethod.Invoke(Ui.replicator, new object[] { 0, true });
        });
        Wait(0.1f, 6);
        Do("input-antimisfire-check-and-shot", () =>
        {
            Check(RepQuantityField?.text == "0" && _bag.GetItemCount(Belt) == _bagCountBeforeKeys &&
                Bridge.Balance() == _balBeforeKeys && Multiplier(Belt) == _multBeforeKeys &&
                RepText("notice") == "请输入 1-1000" && !ButtonEnabled,
                "replicator-input-antimisfire",
                $"qty={RepQuantityField?.text}; bagDelta={_bag.GetItemCount(Belt) - _bagCountBeforeKeys}; balDelta={Bridge.Balance() - _balBeforeKeys}; mult={Multiplier(Belt)}");
            Capture("replicator-input-focus");
        });
        AfterShot();
        Do("input-blur", () => RepQuantityField.DeactivateInputField());
        Wait(0.12f, 8);
        Do("input-blur-revert-check", () =>
        {
            Check(!QuantityFocused && RepQuantityField.text == "12" && ButtonEnabled &&
                RepText("notice") == "对应原生倍率 4x" && RepText("cost") == "48 点",
                "replicator-input-blur-reverts-invalid",
                $"focused={QuantityFocused}; qty={RepQuantityField.text}; notice={RepText("notice")}");
        });

        // Deselect collapse tween: fade out first at H=856, then shrink to 656.
        Do("deselect-belt", () =>
        {
            _tweenStartRealtime = Time.realtimeSinceStartup;
            SetSelectedIndexMethod.Invoke(Ui.replicator, new object[] { -1, true });
        });
        AddStep("close-mid-check-and-shot", null, () =>
        {
            float tn2 = Ui.replicator.treeTweener2.normalizedTime;
            bool inWindow = tn2 < 0.74f && tn2 > 0.60f;
            bool expired = Time.realtimeSinceStartup - _tweenStartRealtime > 1.5f || Time.frameCount - _stepFrame0 > 600;
            if (!inWindow && !expired) return false;
            Check(inWindow && WindowH > 855f && TreeAlpha > 0.008f && TreeAlpha < 0.2f &&
                TreeActiveSelf && !Ui.replicator.treeGroup.interactable,
                "replicator-tween-close-mid-state",
                $"tn2={tn2:F3}; H={WindowH:F2}; alpha={TreeAlpha:F4}; interactable={Ui.replicator.treeGroup.interactable}; dt={Time.realtimeSinceStartup - _tweenStartRealtime:F3}s");
            Capture("replicator-tween-close-mid");
            return true;
        });
        AfterShot();
        Wait(0.45f, 12);
        Do("close-end-check", () =>
        {
            Check(Mathf.Abs(WindowH - 656f) < 1f && TreeAlpha < 0.001f && !TreeActiveSelf &&
                !ButtonVisible && !QuantityVisible && !QuoteVisible && RepSwitch.isOn,
                "replicator-close-empty-end",
                $"H={WindowH:F2}; alpha={TreeAlpha:F4}; treeActive={TreeActiveSelf}; qVis={QuoteVisible}; switch={RepSwitch.isOn}");
        });

        // Re-select Belt after collapse restores remembered quantity (E20).
        Do("reselect-belt", () => Ui.replicator.SetSelectedRecipe(RecipeFor(Belt), true));
        Wait(0.5f, 12);
        Do("reselect-restore-check", () =>
        {
            Check(QuoteVisible && RepQuantityField?.text == "12" && Mathf.Abs(WindowH - 856f) < 1f,
                "replicator-reselect-restores", $"qty={RepQuantityField?.text}; H={WindowH:F2}");
        });

        // Sandbox direct-obtain + batch exchange.
        Do("sandbox-shut", () =>
        {
            GameMain.sandboxToolsEnabled = true;
            Ui.ShutReplicatorWindow();
        });
        Wait(0.12f, 8);
        Do("sandbox-open", () => Ui.OpenReplicatorWindow());
        Wait(0.5f, 30);
        Do("sandbox-mode-setup", () =>
        {
            Points(43800);
            if (!Ui.replicator.isInstantItem) Ui.replicator.OnInstantSwitchClick();
            Ui.replicator.instantItemSwitch.SetToggleNoEvent(Ui.replicator.isInstantItem);
            Ui.replicator.batchSwitch.gameObject.SetActive(Ui.replicator.isInstantItem);
            Ui.replicator.batchSwitch.SetToggleNoEvent(true);
            var repUiType = QuantityFocusProp.DeclaringType;
            var uiComp = Ui.replicator.GetComponent(repUiType);
            (repUiType.GetField("_quantities", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(uiComp) as System.Collections.IDictionary)?.Clear();
            (repUiType.GetField("_nativeSeen", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(uiComp) as System.Collections.IDictionary)?.Clear();
            SetMultiplier(Belt, 1);
            Ui.replicator.SetSelectedRecipe(RecipeFor(Belt), true);
        });
        WaitUntil("wait-sandbox-batch-ready", 2.5f, 10, () =>
        {
            return Ui.replicator.isInstantItem && Ui.replicator.isBatch && RepSwitch != null && RepSwitch.isOn &&
                   RepQuantityField != null && RepQuantityField.text == "300";
        });
        Wait(0.4f, 10);
        Do("sandbox-batch-quote-and-shot", () =>
        {
            var quoteOk = RepText("cost") == "0 点" && RepText("actual") == "300 件 / 0 点" &&
                RepText("notice") == "沙盒免费（每组 300 件）" && RepText("points") == "43,800" &&
                RepText("price") == "4 点" && RepText("affordable") == "10,950 件" && ButtonEnabled;
            Check(quoteOk && RepQuantityField?.text == "300" && Multiplier(Belt) == 1 &&
                Ui.replicator.isInstantItem && Ui.replicator.isBatch &&
                Ui.replicator.batchSwitch.gameObject.activeSelf && Ui.replicator.instantItemSwitch.gameObject.activeSelf &&
                Mathf.Abs(WindowH - 856f) < 1f && TreeAlpha > 0.999f,
                "replicator-sandbox-batch-quote",
                $"qty={RepQuantityField?.text}; cost={RepText("cost")}; actual={RepText("actual")}; notice={RepText("notice")}; batch={Ui.replicator.isBatch}");
            Capture("replicator-sandbox-batch");
        });
        AfterShot();
        Do("sandbox-batch-buy-click", () =>
        {
            ClearBag();
            Points(43800);
            _repCount = _bag.GetItemCount(Belt);
            _repBalance = Bridge.Balance();
            _repStats = Stats(GameMain.mainPlayer, Belt);
            ClickRaw(Ui.replicator.okButton.transform);
        });
        Wait(0.12f, 8);
        Do("sandbox-batch-buy-check", () =>
        {
            var after = Stats(GameMain.mainPlayer, Belt);
            Check(_bag.GetItemCount(Belt) - _repCount == 300 && Bridge.Balance() == _repBalance &&
                after.Produced - _repStats.Produced == 300,
                "replicator-sandbox-batch-buy",
                $"received={_bag.GetItemCount(Belt) - _repCount}; balance={Bridge.Balance()}; produced={after.Produced - _repStats.Produced}");
        });
        Do("sandbox-q201", () => RepQuantityField.text = "201");
        Wait(0.1f, 8);
        Do("sandbox-free-form-quote-and-click", () =>
        {
            Check(RepQuantityField?.text == "201" && RepText("actual") == "201 件 / 0 点" &&
                RepText("notice") == "沙盒免费（每组 300 件）" && ButtonEnabled,
                "replicator-sandbox-free-form-batch",
                $"qty={RepQuantityField?.text}; actual={RepText("actual")}; notice={RepText("notice")}");
            ClearBag();
            Points(43800);
            _repCount = _bag.GetItemCount(Belt);
            _repBalance = Bridge.Balance();
            _repStats = Stats(GameMain.mainPlayer, Belt);
            ClickRaw(Ui.replicator.okButton.transform);
        });
        Wait(0.12f, 8);
        Do("sandbox-free-form-buy-check", () =>
        {
            var after = Stats(GameMain.mainPlayer, Belt);
            Check(_bag.GetItemCount(Belt) - _repCount == 201 && Bridge.Balance() == _repBalance &&
                after.Produced - _repStats.Produced == 201,
                "replicator-sandbox-free-form-buy",
                $"received={_bag.GetItemCount(Belt) - _repCount}; balance={Bridge.Balance()}; produced={after.Produced - _repStats.Produced}");
        });

        // Sandbox with Directly obtain (直接获得) OFF: normal point cost, deduction and Poor gate.
        Do("sandbox-direct-off-toggle", () =>
        {
            Points(43800);
            if (Ui.replicator.isInstantItem) Ui.replicator.OnInstantSwitchClick();
            Ui.replicator.instantItemSwitch.SetToggleNoEvent(Ui.replicator.isInstantItem);
            Ui.replicator.SetSelectedRecipe(RecipeFor(Belt), true);
        });
        Wait(0.5f, 30);
        Do("sandbox-direct-off-q12", () => RepQuantityField.text = "12");
        Wait(0.25f, 12);
        Do("sandbox-direct-off-quote-shot", () =>
        {
            bool ok = GameMain.sandboxToolsEnabled && !Ui.replicator.isInstantItem &&
                !Ui.replicator.batchSwitch.gameObject.activeSelf &&
                RepQuantityField?.text == "12" && RepText("price") == "4 点" &&
                RepText("cost") == "48 点" && RepText("actual") == "12 件 / 48 点" &&
                RepText("notice") == "对应原生倍率 4x" && RepText("affordable") == "10,950 件" &&
                ButtonEnabled && Mathf.Abs(WindowH - 856f) < 1f;
            Check(ok, "replicator-sandbox-direct-off-quote",
                $"sandbox={GameMain.sandboxToolsEnabled}; direct={Ui.replicator.isInstantItem}; qty={RepQuantityField?.text}; cost={RepText("cost")}; actual={RepText("actual")}; notice={RepText("notice")}; btn={ButtonEnabled}");
            Capture("replicator-sandbox-direct-off");
        });
        AfterShot();
        Do("sandbox-direct-off-buy-click", () =>
        {
            ClearBag();
            Points(43800);
            _repCount = _bag.GetItemCount(Belt);
            _repBalance = Bridge.Balance();
            _repStats = Stats(GameMain.mainPlayer, Belt);
            ClickRaw(Ui.replicator.okButton.transform);
        });
        Wait(0.15f, 10);
        Do("sandbox-direct-off-buy-check", () =>
        {
            var after = Stats(GameMain.mainPlayer, Belt);
            Check(_bag.GetItemCount(Belt) - _repCount == 12 && _repBalance - Bridge.Balance() == 48 &&
                after.Produced - _repStats.Produced == 12,
                "replicator-sandbox-direct-off-buy",
                $"received={_bag.GetItemCount(Belt) - _repCount}; charged={_repBalance - Bridge.Balance()}; produced={after.Produced - _repStats.Produced}");
        });
        Do("sandbox-direct-off-poor-setup", () => { Points(10); RepQuantityField.text = "12"; });
        Wait(0.2f, 10);
        Do("sandbox-direct-off-poor-check", () =>
        {
            Check(RepText("notice") == "点数不足" && !ButtonEnabled && RepText("cost") == "48 点",
                "replicator-sandbox-direct-off-poor",
                $"notice={RepText("notice")}; btn={ButtonEnabled}; cost={RepText("cost")}");
        });
        // Restore Directly obtain ON and clean remembered belt state for subsequent EN steps.
        Do("sandbox-direct-on-restore", () =>
        {
            Points(43800);
            if (!Ui.replicator.isInstantItem) Ui.replicator.OnInstantSwitchClick();
            Ui.replicator.instantItemSwitch.SetToggleNoEvent(Ui.replicator.isInstantItem);
            Ui.replicator.batchSwitch.gameObject.SetActive(Ui.replicator.isInstantItem);
            Ui.replicator.batchSwitch.SetToggleNoEvent(true);
            var repUiType = QuantityFocusProp.DeclaringType;
            var uiComp = Ui.replicator.GetComponent(repUiType);
            (repUiType.GetField("_quantities", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(uiComp) as System.Collections.IDictionary)?.Clear();
            (repUiType.GetField("_nativeSeen", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(uiComp) as System.Collections.IDictionary)?.Clear();
            SetMultiplier(Belt, 4);
            Ui.replicator.SetSelectedRecipe(RecipeFor(Belt), true);
            RepQuantityField.text = "12";
        });
        Wait(0.3f, 12);

        // Unit price text colored by merged 7 price tiers (Palette A); label & order-total colors unchanged.
        Do("select-tier-white", () =>
        {
            Points(10000000);
            Ui.replicator.SetSelectedRecipe(RecipeFor(2001), true);
            RepQuantityField.text = "12";
        });
        Wait(0.15f, 8);
        Do("tier-white-color-check", () =>
        {
            Color pc = RepQuoteTextObj("price").color;
            Color lc = RepQuoteTextObj("price-label").color;
            Color cc = RepQuoteTextObj("cost").color;
            Check(RepText("price") == "4 点" && ColorDist(pc, new Color32(0xFF, 0xFF, 0xFF, 0xFF)) < 0.02f &&
                ColorDist(lc, new Color32(0x96, 0x96, 0x96, 0xFF)) < 0.02f &&
                ColorDist(cc, new Color32(0xFD, 0x96, 0x5E, 0xFF)) < 0.02f,
                "replicator-price-tier-white-color",
                $"item=2001; price={RepText("price")}; rgba={ColorUtility.ToHtmlStringRGBA(pc)}; label={ColorUtility.ToHtmlStringRGBA(lc)}; cost={ColorUtility.ToHtmlStringRGBA(cc)}");
            Capture("replicator-price-tier-white");
        });
        AfterShot();
        Do("select-tier-green", () =>
        {
            Points(10000000);
            Ui.replicator.SetSelectedRecipe(RecipeFor(2003), true);
            RepQuantityField.text = "12";
        });
        Wait(0.15f, 8);
        Do("tier-green-color-check", () =>
        {
            Color pc = RepQuoteTextObj("price").color;
            Color lc = RepQuoteTextObj("price-label").color;
            Color cc = RepQuoteTextObj("cost").color;
            Check(RepText("price") == "73 点" && ColorDist(pc, new Color32(0x22, 0xD6, 0x6B, 0xFF)) < 0.02f &&
                ColorDist(lc, new Color32(0x96, 0x96, 0x96, 0xFF)) < 0.02f &&
                ColorDist(cc, new Color32(0xFD, 0x96, 0x5E, 0xFF)) < 0.02f,
                "replicator-price-tier-green-color",
                $"item=2003; price={RepText("price")}; rgba={ColorUtility.ToHtmlStringRGBA(pc)}; label={ColorUtility.ToHtmlStringRGBA(lc)}; cost={ColorUtility.ToHtmlStringRGBA(cc)}");
            Capture("replicator-price-tier-green");
        });
        AfterShot();
        Do("select-tier-blue", () =>
        {
            Points(10000000);
            Ui.replicator.SetSelectedRecipe(RecipeFor(2202), true);
            RepQuantityField.text = "12";
        });
        Wait(0.15f, 8);
        Do("tier-blue-color-check", () =>
        {
            Color pc = RepQuoteTextObj("price").color;
            Color lc = RepQuoteTextObj("price-label").color;
            Color cc = RepQuoteTextObj("cost").color;
            Check(RepText("price") == "170 点" && ColorDist(pc, new Color32(0x38, 0xB6, 0xFF, 0xFF)) < 0.02f &&
                ColorDist(lc, new Color32(0x96, 0x96, 0x96, 0xFF)) < 0.02f &&
                ColorDist(cc, new Color32(0xFD, 0x96, 0x5E, 0xFF)) < 0.02f,
                "replicator-price-tier-blue-color",
                $"item=2202; price={RepText("price")}; rgba={ColorUtility.ToHtmlStringRGBA(pc)}; label={ColorUtility.ToHtmlStringRGBA(lc)}; cost={ColorUtility.ToHtmlStringRGBA(cc)}");
            Capture("replicator-price-tier-blue");
        });
        AfterShot();
        Do("select-tier-purple", () =>
        {
            Points(10000000);
            Ui.replicator.SetSelectedRecipe(RecipeFor(2107), true);
            RepQuantityField.text = "12";
        });
        Wait(0.15f, 8);
        Do("tier-purple-color-check", () =>
        {
            Color pc = RepQuoteTextObj("price").color;
            Color lc = RepQuoteTextObj("price-label").color;
            Color cc = RepQuoteTextObj("cost").color;
            Check(RepText("price") == "568 点" && ColorDist(pc, new Color32(0xB5, 0x6C, 0xFF, 0xFF)) < 0.02f &&
                ColorDist(lc, new Color32(0x96, 0x96, 0x96, 0xFF)) < 0.02f &&
                ColorDist(cc, new Color32(0xFD, 0x96, 0x5E, 0xFF)) < 0.02f,
                "replicator-price-tier-purple-color",
                $"item=2107; price={RepText("price")}; rgba={ColorUtility.ToHtmlStringRGBA(pc)}; label={ColorUtility.ToHtmlStringRGBA(lc)}; cost={ColorUtility.ToHtmlStringRGBA(cc)}");
            Capture("replicator-price-tier-purple");
        });
        AfterShot();
        Do("select-tier-red", () =>
        {
            Points(10000000);
            Ui.replicator.SetSelectedRecipe(RecipeFor(2211), true);
            RepQuantityField.text = "12";
        });
        Wait(0.15f, 8);
        Do("tier-red-color-check", () =>
        {
            Color pc = RepQuoteTextObj("price").color;
            Color lc = RepQuoteTextObj("price-label").color;
            Color cc = RepQuoteTextObj("cost").color;
            Check(RepText("price") == "2,975 点" && ColorDist(pc, new Color32(0xFF, 0x40, 0x40, 0xFF)) < 0.02f &&
                ColorDist(lc, new Color32(0x96, 0x96, 0x96, 0xFF)) < 0.02f &&
                ColorDist(cc, new Color32(0xFD, 0x96, 0x5E, 0xFF)) < 0.02f,
                "replicator-price-tier-red-color",
                $"item=2211; price={RepText("price")}; rgba={ColorUtility.ToHtmlStringRGBA(pc)}; label={ColorUtility.ToHtmlStringRGBA(lc)}; cost={ColorUtility.ToHtmlStringRGBA(cc)}");
            Capture("replicator-price-tier-red");
        });
        AfterShot();
        Do("select-tier-orange", () =>
        {
            Points(10000000);
            Ui.replicator.SetSelectedRecipe(RecipeFor(2210), true);
            RepQuantityField.text = "12";
        });
        Wait(0.15f, 8);
        Do("tier-orange-color-check", () =>
        {
            Color pc = RepQuoteTextObj("price").color;
            Color lc = RepQuoteTextObj("price-label").color;
            Color cc = RepQuoteTextObj("cost").color;
            Check(RepText("price") == "25,160 点" && ColorDist(pc, new Color32(0xED, 0x7D, 0x31, 0xFF)) < 0.02f &&
                ColorDist(lc, new Color32(0x96, 0x96, 0x96, 0xFF)) < 0.02f &&
                ColorDist(cc, new Color32(0xFD, 0x96, 0x5E, 0xFF)) < 0.02f,
                "replicator-price-tier-orange-color",
                $"item=2210; price={RepText("price")}; rgba={ColorUtility.ToHtmlStringRGBA(pc)}; label={ColorUtility.ToHtmlStringRGBA(lc)}; cost={ColorUtility.ToHtmlStringRGBA(cc)}");
            Capture("replicator-price-tier-orange");
        });
        AfterShot();
        Do("select-tier-gold", () =>
        {
            Points(10000000);
            Ui.replicator.SetSelectedRecipe(RecipeFor(2105), true);
            RepQuantityField.text = "12";
        });
        Wait(0.15f, 8);
        Do("tier-gold-color-check", () =>
        {
            Color pc = RepQuoteTextObj("price").color;
            Color lc = RepQuoteTextObj("price-label").color;
            Color cc = RepQuoteTextObj("cost").color;
            Check(RepText("price") == "101,983 点" && ColorDist(pc, new Color32(0xFF, 0xC0, 0x00, 0xFF)) < 0.02f &&
                ColorDist(lc, new Color32(0x96, 0x96, 0x96, 0xFF)) < 0.02f &&
                ColorDist(cc, new Color32(0xFD, 0x96, 0x5E, 0xFF)) < 0.02f,
                "replicator-price-tier-gold-color",
                $"item=2105; price={RepText("price")}; rgba={ColorUtility.ToHtmlStringRGBA(pc)}; label={ColorUtility.ToHtmlStringRGBA(lc)}; cost={ColorUtility.ToHtmlStringRGBA(cc)}");
            Capture("replicator-price-tier-gold");
        });
        AfterShot();
        Do("tier-colors-restore-belt", () =>
        {
            Ui.replicator.SetSelectedRecipe(RecipeFor(Belt), true);
            RepQuantityField.text = "12";
            Points(43800);
        });
        Wait(0.2f, 10);

        // English labels while exchange stays ON, native Localizer restore under EN, back to ZH.
        Do("en-shut-and-locale", () =>
        {
            Ui.ShutReplicatorWindow();
            GameMain.sandboxToolsEnabled = false;
            Localization.CurrentLanguageLCID = Localization.LCID_ENUS;
        });
        Wait(0.2f, 10);
        Do("en-open", () =>
        {
            Points(43800);
            Ui.OpenReplicatorWindow();
        });
        Wait(0.5f, 30);
        Do("en-select-belt", () =>
        {
            Ui.replicator.SetSelectedRecipe(RecipeFor(Belt), true);
            RepQuantityField.text = "12";
        });
        Wait(0.5f, 15);
        Do("en-check-and-shot", () =>
        {
            string toggleLabel = RepToggle?.Find("label")?.GetComponent<Text>()?.text;
            string expectedName = LDB.items.Select(Belt)?.name;
            bool overflowOk = true;
            foreach (Transform child in RepQuote)
            {
                var t = child.GetComponent<Text>();
                if (t != null && t.verticalOverflow != VerticalWrapMode.Overflow) overflowOk = false;
            }
            Check(RepTitle?.text == "Building shop" && RepButtonLabel?.text == "Redeem" && toggleLabel == "Shop mode" &&
                RepText("name") == expectedName &&
                RepText("price-label") == "Unit price" && RepText("price") == "4 pts" &&
                RepText("points-label") == "Shared points" && RepText("points") == "43,800" &&
                RepText("affordable-label") == "Affordable" && RepText("affordable") == "10,950 items" &&
                RepText("cost-label") == "Order total" && RepText("cost") == "48 pts" &&
                RepText("actual-label") == "Actual" && RepText("actual") == "12 / 48 pts" &&
                RepText("notice") == "Native multiplier 4x" && overflowOk,
                "replicator-en-labels",
                $"title={RepTitle?.text}; button={RepButtonLabel?.text}; toggle={toggleLabel}; price={RepText("price")}; cost={RepText("cost")}; actual={RepText("actual")}; notice={RepText("notice")}");
            Capture("replicator-en");
        });
        AfterShot();
        Do("help-hover-enter-en", () =>
        {
            if (RepHelpButton != null) RepHelpButton.OnPointerEnter(PedFor(RepHelp));
        });
        Wait(0.5f, 30);
        Do("help-hover-check-en", () =>
        {
            var activeTip = UnityEngine.Object.FindObjectsOfType<UIButtonTip>()
                .FirstOrDefault(t => t != null && t.gameObject.activeInHierarchy);
            string titleTxt = activeTip != null && activeTip.titleComp != null ? activeTip.titleComp.text : "";
            string bodyTxt = activeTip != null && activeTip.subTextComp != null ? activeTip.subTextComp.text : "";
            Check(RepHelpButton != null && RepHelpButton.tipShowing && activeTip != null &&
                titleTxt == "Shop mode" && bodyTxt == "Source MOD: Item Exchanger" &&
                activeTip.trans.sizeDelta.x >= 150f && activeTip.trans.sizeDelta.x < 460f,
                "replicator-help-tip-en-shown",
                $"tipShowing={RepHelpButton?.tipShowing}; title={titleTxt}; body={bodyTxt}; w={activeTip?.trans.sizeDelta.x:F1}");
            Capture("replicator-help-tooltip-en");
        });
        AfterShot();
        Do("help-hover-exit-en", () =>
        {
            if (RepHelpButton != null) RepHelpButton.OnPointerExit(PedFor(RepHelp));
        });
        Wait(0.12f, 6);
        Do("help-hover-dismiss-en", () =>
        {
            Check(RepHelpButton != null && !RepHelpButton.tipShowing,
                "replicator-help-tip-en-dismiss", $"tipShowing={RepHelpButton?.tipShowing}");
        });
        Do("en-toggle-off", () => ToggleSwitch());
        Wait(0.45f, 12);
        Do("en-native-localizer-check", () =>
        {
            string expectedTitle = "合成器标题".Translate();
            string expectedButton = "制造".Translate();
            Check(RepTitle?.text == expectedTitle && RepButtonLabel?.text == expectedButton &&
                RepTitle.text != "Building shop" && Ui.replicator.multiValueText.enabled,
                "replicator-en-native-localizer",
                $"title={RepTitle?.text} (expected {expectedTitle}); button={RepButtonLabel?.text} (expected {expectedButton})");
        });
        Do("en-toggle-on", () => ToggleSwitch());
        Wait(0.45f, 12);
        Do("back-to-zh", () => Localization.CurrentLanguageLCID = Localization.LCID_ZHCN);
        Wait(0.25f, 12);
        Do("zh-restored-check", () =>
        {
            string toggleLabel = RepToggle?.Find("label")?.GetComponent<Text>()?.text;
            Check(RepTitle?.text == "建筑商店" && RepButtonLabel?.text == "兑换" && toggleLabel == "商店模式" &&
                RepText("price-label") == "单价" && RepText("points-label") == "共享点数" &&
                RepText("cost-label") == "本次合计" && RepText("actual-label") == "实际可兑" &&
                RepText("notice") == "对应原生倍率 4x" && RepQuantityField?.text == "12" && ButtonEnabled,
                "replicator-zh-restored",
                $"title={RepTitle?.text}; button={RepButtonLabel?.text}; toggle={toggleLabel}; notice={RepText("notice")}; qty={RepQuantityField?.text}");
        });

        // The redesigned monitor uses a separate unit-price Text with the same tier palette.
        Do("monitor-tier-prepare", () =>
        {
            Ui.ShutReplicatorWindow();
            var ct = GameMain.localPlanet.factory.cargoTraffic;
            var esType = typeof(Bridge).Assembly.GetType("ItemExchanger.ExchangeSaveData");
            var isEn = esType.GetMethod("IsEnabled", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            _tierMonIdx = -1; _tierMonId = 0; _tierMonOldFilter = 0;
            for (int i = 1; i < ct.monitorPool.Length; i++)
            {
                var m = ct.monitorPool[i];
                if (m.id != i || m.entityId <= 0) continue;
                if ((bool)isEn.Invoke(null, new object[] { GameMain.localPlanet.factory.planetId, m.entityId }))
                {
                    _tierMonIdx = i; _tierMonId = m.id; _tierMonOldFilter = m.cargoFilter;
                    break;
                }
            }
            if (_tierMonIdx < 0) throw new InvalidOperationException("no enabled monitor for tier test");
            ct.monitorPool[_tierMonIdx].cargoFilter = 2003;
            Ui.monitorWindow.monitorId = _tierMonId;
            Ui.OpenMonitorWindow();
        });
        Wait(0.35f, 20);
        Do("monitor-tier-green-check", () =>
        {
            McCheckPriceTier(2003, "73 点/件", new Color32(0x22, 0xD6, 0x6B, 0xFF), "monitor-price-tier-green-color");
            McCheckHeaderBand("monitor-header-zh-band", McSizeIs(620f));
            Capture("monitor-price-tier-green");
        });
        Wait(0f, 20);
        Do("monitor-tier-set-gold", () =>
        {
            Ui.monitorWindow.OnCargoFilterPickerReturn(LDB.items.Select(2105));
        });
        Wait(0.3f, 15);
        Do("monitor-tier-gold-check", () =>
        {
            McCheckPriceTier(2105, "101,983 点/件", new Color32(0xFF, 0xC0, 0x00, 0xFF), "monitor-price-tier-gold-color");
            Capture("monitor-price-tier-gold");
        });
        Wait(0f, 20);
        Do("monitor-tier-english-on", () => Localization.CurrentLanguageLCID = Localization.LCID_ENUS);
        Wait(0.3f, 20);
        Do("monitor-tier-english-check", () =>
        {
            var price = McText("iex-monitor-unit-price");
            var item = McText("iex-monitor-product-name");
            Check(McLayoutActive && McSizeIs(620f) && McCaptionVisible("Item Exchanger") &&
                McTextFits(item) && item.text == LDB.items.Select(2105).name &&
                item.text.IndexOf("Orbital", StringComparison.OrdinalIgnoreCase) >= 0 &&
                McTextFits(price) && price.text == "101,983 pts/item" &&
                McWindow.cargoFilterImage.sprite == LDB.items.Select(2105).iconSprite &&
                McWindow.systemWarningCombo.m_Text.text == "无".Translate() &&
                McWindow.speakerWarningCombo.m_Text.text == "无".Translate(),
                "monitor-layout-a-english-content", $"item={item?.text}; unitPrice={price?.text}; window={McWindow.monitorWindowRect.rect.size}");
            McCheckHeaderBand("monitor-header-en-band", McSizeIs(620f));
            Capture("monitor-layout-a-english");
        });
        Wait(0f, 20);
        AddMonitorHeaderSpeakerSteps();
        Do("monitor-tier-restore", () =>
        {
            Localization.CurrentLanguageLCID = Localization.LCID_ZHCN;
            if (_tierMonIdx >= 0)
                GameMain.localPlanet.factory.cargoTraffic.monitorPool[_tierMonIdx].cargoFilter = _tierMonOldFilter;
            Ui.ShutMonitorWindow();
        });
        Wait(0.2f, 10);

        Do("final-old-shop-check", () =>
        {
            var oldAsm = typeof(Bridge).Assembly;
            Check(oldAsm.GetType("ItemExchanger.ShopUi") == null &&
                oldAsm.GetType("ItemExchanger.ShopUiPatches") == null &&
                oldAsm.GetType("ItemExchanger.ShopPanel") == null &&
                Ui.energyBar.transform.parent.Find("iex-shop-hud") == null &&
                Ui.monitorWindow.transform.parent.Find("iex-shop") == null,
                "old-shop-removed", "legacy shop types and objects remain absent");
        });
        AddMonitorCoreOffSteps();
        AddPrivateSaveRoundTrip();
    }
}

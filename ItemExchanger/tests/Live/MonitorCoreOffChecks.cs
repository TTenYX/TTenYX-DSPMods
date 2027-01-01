using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Bridge = ItemExchanger.IcarusIIBridge;

public sealed partial class ReplicatorProbe
{
    // Real monitor, UI, power network and factory ticks. A parked native CargoPath
    // makes exact quantities reproducible without disturbing the save's own belts.
    private const int MonitorInput = 27, MonitorOutput = 42, MonitorFastBelt = 2002;
    private PlanetFactory _mcFactory;
    private int _mcId, _mcOtherId, _mcBelt, _mcUnpriced, _mcCustomPeriod, _mcRemovedPrice;
    private Dictionary<int, int> _mcTestPrices;
    private CargoPath _mcPath;
    private MonitorComponent _mcOriginal;
    private bool _mcEnabled, _mcOtherEnabled, _mcSandbox, _mcSandboxConsume;
    private long _mcPoints;
    private Rect[] _mcNativeRects;
    private Material _mcNativeGraphMaterial;
    private (long tick, long balance, long produced, long consumed) _mcBefore;
    private readonly List<(CargoTraffic traffic, int id, int entity, byte op, double accumulator)> _mcHeld = new();
    private CargoTraffic McTraffic => _mcFactory.cargoTraffic;
    private UIMonitorWindow McWindow => Ui.monitorWindow;
    private ref MonitorComponent McMonitor => ref McTraffic.monitorPool[_mcId];
    private int McPlanet => _mcFactory.planetId;
    private bool McEnabled => Bridge.IsMonitorEnabled(McPlanet, McMonitor.entityId);

    private UIToggle McToggle(string name) => McWindow.GetComponentsInChildren<UIToggle>(true)
        .Single(toggle => toggle.name == name);

    private UIToggle McTop => McToggle("flow-trade-exchange-toggle");
    private UIToggle McGate => McToggle("flow-trade-mode-gate");
    private Text McText(string name) => McWindow.GetComponentsInChildren<Text>(true).FirstOrDefault(text => text.name == name);
    private RectTransform McRect(string name) => McWindow.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(rect => rect.name == name);
    private bool McLayoutActive => McRect("iex-monitor-layout")?.gameObject.activeInHierarchy ?? false;
    private bool McSharedActive => McText("iex-monitor-shared-value")?.isActiveAndEnabled ?? false;
    private bool McSizeIs(float height) => McWindow.gameObject.activeInHierarchy &&
        Mathf.Abs(McWindow.monitorWindowRect.rect.width - 590f) < 0.5f && Mathf.Abs(McWindow.monitorWindowRect.rect.height - height) < 0.5f;
    private bool McCaptionVisible(string caption) => McWindow.GetComponentsInChildren<Text>(false)
        .Any(text => text.isActiveAndEnabled && text.text == caption);
    private static bool McTextFits(Text t) => t != null && t.isActiveAndEnabled && !t.raycastTarget &&
        !string.IsNullOrEmpty(t.text) && t.preferredWidth <= t.rectTransform.rect.width + 2f;

    private bool McUnquoted()
    {
        var price = McText("iex-monitor-unit-price");
        return price != null && (!price.isActiveAndEnabled || !(price.text ?? "").Any(char.IsDigit));
    }

    private void McCheckPriceTier(int id, string want, Color32 color, string test)
    {
        var price = McText("iex-monitor-unit-price");
        var product = McText("iex-monitor-product-name");
        Rect box = price != null ? ScreenBounds(price.rectTransform) : Rect.zero;
        string topDown = $"{box.xMin:F0},{Screen.height - box.yMax:F0},{box.xMax:F0},{Screen.height - box.yMin:F0}";
        Check(_tierMonIdx >= 0 && McLayoutActive && McTextFits(price) && price.text == want &&
            ((Color32)price.color).Equals(color) && McTextFits(product) && product.text == LDB.items.Select(id).name,
            test, $"idx={_tierMonIdx}; item={product?.text}; unitPrice={price?.text}; color={price?.color}; rectTopDown={topDown}");
    }

    private static bool McTryHit<T>(Transform target, out RaycastResult result, out Vector2 position, out string detail)
        where T : IEventSystemHandler
    {
        result = default;
        position = default;
        if (target == null || !target.gameObject.activeInHierarchy)
        {
            detail = $"{target?.name ?? "missing"}:inactive";
            return false;
        }
        // A row may include decorative margins. Search the hit surfaces without
        // ever clicking through the first raycast to a covered native control.
        var rects = new List<RectTransform>();
        if (target is RectTransform root) rects.Add(root);
        rects.AddRange(target.GetComponentsInChildren<Graphic>(false)
            .Where(graphic => graphic.raycastTarget).Select(graphic => graphic.rectTransform));
        var seen = new HashSet<string>();
        float[] samples = { 0.5f, 0.23f, 0.77f };
        foreach (var rect in rects)
        foreach (float x in samples)
        foreach (float y in samples)
        {
            var bounds = ScreenBounds(rect);
            var point = new Vector2(bounds.x + x * bounds.width, bounds.y + y * bounds.height);
            if (point.x < 0 || point.y < 0 || point.x >= Screen.width || point.y >= Screen.height) continue;
            var hits = Hits(point);
            if (hits.Count == 0) continue;
            GameObject hit = hits[0].gameObject;
            seen.Add(hit.name);
            if (hit.transform != target && !hit.transform.IsChildOf(target)) continue;
            var handler = ExecuteEvents.GetEventHandler<T>(hit);
            if (handler == null || (handler.transform != target && !handler.transform.IsChildOf(target))) continue;
            result = hits[0];
            position = point;
            detail = target.name + "/" + hit.name;
            return true;
        }
        detail = $"{target.name}:top hits={string.Join(",", seen)}";
        return false;
    }

    private static string McClick(Transform target)
    {
        Canvas.ForceUpdateCanvases();
        if (!McTryHit<IPointerClickHandler>(target, out var hit, out var point, out var detail))
            throw new InvalidOperationException("no clickable monitor control: " + detail);
        var data = new PointerEventData(EventSystem.current)
        {
            position = point, pressPosition = point, button = PointerEventData.InputButton.Left,
            pointerCurrentRaycast = hit, pointerPressRaycast = hit
        };
        ExecuteEvents.ExecuteHierarchy(hit.gameObject, data, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.ExecuteHierarchy(hit.gameObject, data, ExecuteEvents.pointerUpHandler);
        ExecuteEvents.ExecuteHierarchy(hit.gameObject, data, ExecuteEvents.pointerClickHandler);
        return detail;
    }

    private Rect[] McSnapshotNative()
    {
        Canvas.ForceUpdateCanvases();
        Rect window = ScreenBounds(McWindow.monitorWindowRect);
        return new Transform[] { McWindow.cargoFilterButton.transform, McWindow.cargoFlowImage.transform,
            McWindow.periodSlider.transform, McWindow.cargoFlowSlider.transform, McWindow.cargoFlowInputField.transform,
            McWindow.operatorCombo.transform, McWindow.speakerWarningCombo.transform, McWindow.systemWarningCombo.transform }
            .Select(t => { Rect rect = ScreenBounds(t); rect.position -= window.position; return rect; }).ToArray();
    }

    private bool McNativeRestored()
    {
        if (!McSizeIs(472f) || McLayoutActive || McSharedActive || !McWindow.cargoFlowImage.isActiveAndEnabled || _mcNativeRects == null)
            return false;
        var now = McSnapshotNative();
        return now.Select((rect, i) => (rect.position - _mcNativeRects[i].position).sqrMagnitude < 2.25f &&
            (rect.size - _mcNativeRects[i].size).sqrMagnitude < 2.25f).All(value => value);
    }

    private static bool McContains(Rect parent, Rect child, float margin = 2f) =>
        child.width > 0 && child.height > 0 && child.xMin >= parent.xMin - margin && child.xMax <= parent.xMax + margin &&
        child.yMin >= parent.yMin - margin && child.yMax <= parent.yMax + margin;

    private static bool McSameRow(Rect a, Rect b)
    {
        float overlap = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
        float smaller = Mathf.Min(a.height, b.height);
        return smaller > 0f && overlap >= smaller * 0.65f &&
            Mathf.Abs(a.center.y - b.center.y) <= Mathf.Max(4f, smaller * 0.35f);
    }

    private bool McSignalOnMonitorRow(Rect window, out string detail)
    {
        var label = McRect("signal-id")?.Find("Text (Legacy)")?.GetComponent<Text>();
        var input = McWindow.digitalSignalIdInput;
        var condition = McWindow.operatorCombo;
        if (label == null || !label.isActiveAndEnabled || label.text.Trim() != "IP" || input == null ||
            !input.isActiveAndEnabled || condition == null || !condition.isActiveAndEnabled)
        {
            detail = $"ip-label={label?.text}; ip-input={input?.isActiveAndEnabled}; condition={condition?.isActiveAndEnabled}";
            return false;
        }
        Rect ip = ScreenBounds(label.rectTransform), field = ScreenBounds(input.transform),
            op = ScreenBounds(condition.transform), amount = ScreenBounds(McWindow.cargoFlowSlider.transform),
            alarm = ScreenBounds(McWindow.systemWarningCombo.transform);
        detail = $"ip-label={ip}; ip-input={field}; condition={op}; amount={amount}; alarm={alarm}";
        return McContains(window, ip) && McContains(window, field) && McSameRow(ip, field) && McSameRow(ip, op) &&
            op.xMax <= ip.center.x && ip.center.x < field.xMin && ip.center.y < amount.center.y && ip.center.y > alarm.center.y;
    }

    private bool McModeSwitchBetweenLabels(out string detail)
    {
        Canvas.ForceUpdateCanvases();
        var native = McWindow.spawnSwitch;
        var bar = native?.barImg;
        var button = native?.uiButton;
        var auto = McText("iex-monitor-auto-label");
        var consume = McText("iex-monitor-consume-label");
        var generate = McText("iex-monitor-generate-label");
        if (bar == null || !bar.isActiveAndEnabled || button == null || !button.isActiveAndEnabled ||
            !McTextFits(auto) || !McTextFits(consume) || !McTextFits(generate))
        {
            detail = $"bar-active={bar?.isActiveAndEnabled}; button-active={button?.isActiveAndEnabled}; " +
                $"auto={auto?.text}; consume={consume?.text}; generate={generate?.text}";
            return false;
        }
        Rect track = ScreenBounds(bar.rectTransform), hit = ScreenBounds(button.transform),
            autoLabel = ScreenBounds(auto.rectTransform), left = ScreenBounds(consume.rectTransform),
            right = ScreenBounds(generate.rectTransform), row = ScreenBounds(McWindow.spawnGroup.transform);
        float leftEdge = Mathf.Max(autoLabel.xMax, left.xMax);
        detail = $"visible-bar={track}; button={hit}; auto-label={autoLabel}; consume-label={left}; generate-label={right}; mode-row={row}";
        return McContains(row, track) && McContains(row, hit) && McSameRow(track, left) && McSameRow(track, right) &&
            McSameRow(track, hit) && Mathf.Min(track.xMin, hit.xMin) >= leftEdge - 2f &&
            Mathf.Max(track.xMax, hit.xMax) <= right.xMin + 2f;
    }

    private void McCheckExpandedIdle()
    {
        Canvas.ForceUpdateCanvases();
        var product = McText("iex-monitor-product-name");
        var points = McText("iex-monitor-shared-value");
        var state = McText("iex-monitor-state");
        var target = McText("iex-monitor-target-value");
        var flow = McText("iex-monitor-flow-value");
        var graph = McRect("iex-monitor-graph-card");
        Rect window = ScreenBounds(McWindow.monitorWindowRect);
        bool signalRow = McSignalOnMonitorRow(window, out var signalGeometry);
        bool ready = McLayoutActive && McSizeIs(620f) && McCaptionVisible("物品兑换器") &&
            McMonitor.spawnItemOperator == 0 && McWindow.periodSlider.interactable && !McGate.isOn && !McWindow.spawnSwitch.gameObject.activeInHierarchy &&
            McTextFits(product) && McTextFits(points) && McTextFits(state) && McTextFits(target) && McTextFits(flow) &&
            points.text == "41,000" && state.text == "自动兑换未启动" && graph != null && graph.gameObject.activeInHierarchy &&
            McWindow.cargoFlowImage.isActiveAndEnabled && _mcNativeGraphMaterial != null &&
            McWindow.cargoFlowImage.material == _mcNativeGraphMaterial;
        string geometry = "unavailable";
        if (ready)
        {
            Rect item = ScreenBounds(product.rectTransform), balance = ScreenBounds(points.rectTransform),
                status = ScreenBounds(state.rectTransform), expected = ScreenBounds(target.rectTransform), measured = ScreenBounds(flow.rectTransform),
                chart = ScreenBounds(graph), nativeChart = ScreenBounds(McWindow.cargoFlowImage.rectTransform),
                slider = ScreenBounds(McWindow.periodSlider.transform), alarm = ScreenBounds(McWindow.systemWarningCombo.transform);
            geometry = $"window={window}; itemRect={item}; balanceRect={balance}; statusRect={status}; " +
                $"targetRect={expected}; flowRect={measured}; chartRect={chart}; nativeChartRect={nativeChart}; sliderRect={slider}; alarmRect={alarm}";
            ready = McContains(new Rect(0, 0, Screen.width, Screen.height), window) &&
                new[] { item, balance, status, expected, measured, chart, slider, alarm }.All(r => McContains(window, r)) &&
                item.xMax <= balance.xMin + 2f && Mathf.Abs(item.center.y - balance.center.y) <= 24f &&
                Mathf.Min(item.yMin, balance.yMin) >= status.yMax - 2f && status.yMin >= Mathf.Max(expected.yMax, measured.yMax) - 2f &&
                expected.xMax <= measured.xMin + 2f && chart.yMax <= Mathf.Min(expected.yMin, measured.yMin) + 2f &&
                McContains(chart, nativeChart) && chart.yMin >= slider.yMax - 2f && slider.center.y > alarm.center.y;
        }
        Check(ready && signalRow, "monitor-layout-a-idle-content", $"size={McWindow.monitorWindowRect.rect.size}; state={state?.text}; " +
            $"item={product?.text}; points={points?.text}; target={target?.text}; flow={flow?.text}; " +
            $"nativeGraph={McWindow.cargoFlowImage.isActiveAndEnabled}; nativeMat={McWindow.cargoFlowImage.material == _mcNativeGraphMaterial}; " +
            $"{geometry}; signal-row={signalRow}; {signalGeometry}");
    }

    private void McControlRays()
    {
        Canvas.ForceUpdateCanvases();
        bool period = McTryHit<IPointerDownHandler>(McWindow.periodSlider.transform, out _, out _, out var pd);
        bool cargo = McTryHit<IPointerDownHandler>(McWindow.cargoFlowSlider.transform, out _, out _, out var cd);
        bool input = McTryHit<IPointerClickHandler>(McWindow.cargoFlowInputField.transform, out _, out _, out var id);
        bool system = McTryHit<IPointerClickHandler>(McWindow.systemWarningCombo.transform, out _, out _, out var wd);
        bool speaker = McTryHit<IPointerClickHandler>(McWindow.speakerWarningCombo.transform, out _, out _, out var sd);
        Check(period && cargo && input && system && speaker, "monitor-layout-a-controls-raycast", $"{pd}; {cd}; {id}; {wd}; {sd}");

        // Execute the real filter press and verify the native picker opens, rather than
        // reading the UI component alone or replacing its original event callback.
        int before = McMonitor.cargoFilter;
        bool opened = false;
        string info;
        try
        {
            if (UIItemPicker.isOpened) UIItemPicker.Close();
            string hit = McClick(McWindow.cargoFilterButton.transform);
            opened = UIItemPicker.isOpened && McMonitor.cargoFilter == before;
            info = $"hit={hit}; picker={UIItemPicker.isOpened}; filter={McMonitor.cargoFilter}";
        }
        catch (InvalidOperationException ex)
        {
            info = ex.Message;
        }
        finally
        {
            if (UIItemPicker.isOpened) UIItemPicker.Close();
        }
        Check(opened, "monitor-layout-a-native-filter-picker", info);
    }

    private void McRateLabels()
    {
        string target = McText("iex-monitor-target-value")?.text;
        string flow = McText("iex-monitor-flow-value")?.text;
        double unit = 360d / Math.Max(1, McMonitor.curPeriodTickCount);
        double actual = McMonitor.cargoFlow * unit, nominal = McMonitor.targetCargoBytes * unit;
        bool values = double.TryParse(target, NumberStyles.Number, CultureInfo.InvariantCulture, out var tv) &&
            double.TryParse(flow, NumberStyles.Number, CultureInfo.InvariantCulture, out var fv) &&
            Math.Abs(tv - nominal) <= 0.11 && Math.Abs(fv - actual) <= 0.11;
        Check(values, "monitor-layout-a-metric-values", $"target={target}/{nominal:F1}; monitor={flow}/{actual:F1}");
    }

    private void McOpen(int id)
    {
        McWindow.monitorId = id;
        Ui.OpenMonitorWindow();
    }

    private void McFilter(int id) => McWindow.OnCargoFilterPickerReturn(id == 0 ? null : LDB.items.Select(id));

    private double McPower
    {
        get
        {
            var power = _mcFactory.powerSystem;
            int net = power.consumerPool[McMonitor.pcId].networkId;
            return net > 0 ? power.netPool[net]?.consumerRatio ?? 0d : 0d;
        }
    }

    private int McStack(int index, int item)
    {
        int found = _mcPath.QueryItemAtIndex(index, out byte stack, out _);
        return found == item ? stack : 0;
    }

    private int McCargoCount() => _mcPath.buffer.Count(value => value == CargoPath.kCargoSign);

    private void McClearPath()
    {
        for (int i = 4; i < _mcPath.pathLength - 5; i++)
            if (_mcPath.buffer[i] == CargoPath.kCargoSign) _mcPath.RemoveCargoAtIndex(i);
    }

    private void McSeed(int index, int item, byte quantity)
    {
        if (!_mcPath.TryInsertItem(index, item, quantity, 0) || McStack(index, item) != quantity)
            throw new InvalidOperationException($"parked cargo seed failed: item={item}, index={index}, count={quantity}");
    }

    private (long tick, long balance, long produced, long consumed) McSample(int item)
    {
        var stat = GameMain.statistics.production.factoryStatPool[_mcFactory.index];
        int index = stat.productIndices[item];
        var totals = index > 0 ? stat.productPool[index].total : null;
        return (GameMain.gameTick, Bridge.Balance(), totals?[6] ?? 0L, totals?[13] ?? 0L);
    }

    private void McStart(int item) => _mcBefore = McSample(item);
    private bool McTicks(int n = 20) => GameMain.gameTick - _mcBefore.tick >= n;
    private void McWaitTicks(string tag) => WaitUntil(tag, 3f, 3, () => McTicks());

    private void McPrepare()
    {
        _mcFactory = GameMain.localPlanet.factory;
        _mcId = Enumerable.Range(1, McTraffic.monitorCursor - 1).First(id =>
            McTraffic.monitorPool[id].id == id && McTraffic.monitorPool[id].entityId == 17);
        _mcOtherId = Enumerable.Range(1, McTraffic.monitorCursor - 1).First(id =>
            id != _mcId && McTraffic.monitorPool[id].id == id);
        if (McMonitor.pcId <= 0 || McPower <= 0.1d)
            throw new InvalidOperationException("the fixture monitor is not powered: " + McPower);

        _mcOriginal = McMonitor;
        _mcSandbox = GameMain.sandboxToolsEnabled;
        _mcEnabled = McEnabled;
        _mcOtherEnabled = Bridge.IsMonitorEnabled(McPlanet, McTraffic.monitorPool[_mcOtherId].entityId);
        _mcPoints = Bridge.Balance();
        // Stop other traders as well as their vanilla operators, so sandbox
        // cannot run them for free when comparing the shared ledger.
        foreach (var factory in GameMain.data.factories)
        {
            var traffic = factory?.cargoTraffic;
            if (traffic == null) continue;
            for (int id = 1; id < traffic.monitorCursor; id++)
            {
                ref MonitorComponent monitor = ref traffic.monitorPool[id];
                if (monitor.id != id) continue;
                _mcHeld.Add((traffic, id, monitor.entityId, monitor.spawnItemOperator, monitor.spawnItemAccumulator));
                monitor.SetSpawnOperator(0);
            }
        }
        Bridge.SetMonitorEnabled(McPlanet, McTraffic.monitorPool[_mcOtherId].entityId, false);
        GameMain.sandboxToolsEnabled = false;

        _mcUnpriced = ItemProto.itemIds.FirstOrDefault(id => id > 0 && id < 12000 && LDB.items.Select(id) != null && Bridge.GetUnitPrice(id) == 0);
        if (_mcUnpriced == 0)
        {
            // All 175 vanilla items have a price in this build. Keep a real item
            // and the real monitor logic, but model another mod adding an item
            // without a price. Change only this private process's price input.
            _mcUnpriced = 2202;
            _mcTestPrices = typeof(Bridge).Assembly.GetType("ItemExchanger.ItemPriceTable", true)
                .GetField("Prices", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as Dictionary<int, int>;
            if (LDB.items.Select(_mcUnpriced) == null || _mcTestPrices == null ||
                !_mcTestPrices.TryGetValue(_mcUnpriced, out _mcRemovedPrice) || !_mcTestPrices.Remove(_mcUnpriced))
                throw new InvalidOperationException("cannot model a valid unpriced item in this build");
        }

        _mcBelt = Enumerable.Range(1, McTraffic.beltPool.Length - 1).Reverse().First(id => McTraffic.beltPool[id].id == 0);
        _mcPath = McTraffic.NewCargoPath();
        // Keep the factory cargo pool: native storage statistics resolve path cargo IDs in this same pool.
        _mcPath.AddBuffer(80, 0, new Vector3[80], Enumerable.Repeat(Quaternion.identity, 80).ToArray(), Vector3.zero);
        McTraffic.beltPool[_mcBelt] = new BeltComponent { id = _mcBelt, segPathId = _mcPath.id, segIndex = 32, speed = 5 };
        McTraffic.ConnectToMonitor(_mcId, _mcBelt, 0);
        Points(41000);
        McOpen(_mcId);
        Check(McWindow.monitorAvailable && McWindow.gameObject.activeInHierarchy && McMonitor.targetBeltId == _mcBelt &&
            ReferenceEquals(McTraffic.GetCargoPath(_mcPath.id), _mcPath) && McPower > 0.1d && Bridge.GetUnitPrice(_mcUnpriced) == 0,
            "monitor-coreoff-fixture", $"entity={McMonitor.entityId}; netRatio={McPower:F3}; parkedPath={_mcPath.id}; unpriced={_mcUnpriced}; fixturePriceRemoved={_mcTestPrices != null}");
    }

    private void McCustomSettings()
    {
        McWindow.periodSlider.value = McWindow.periodSlider.maxValue * 0.1f;
        McWindow.cargoFlowInputField.text = "237";
        McWindow.cargoFlowInputField.onEndEdit.Invoke("237");
        _mcCustomPeriod = McMonitor.curPeriodTickCount;
    }

    private bool McCustomKept() => McWindow.monitorId == _mcId && McWindow.gameObject.activeInHierarchy &&
        McEnabled && McMonitor.spawnItemOperator == 1 && _mcCustomPeriod == 3600 &&
        McMonitor.curPeriodTickCount == _mcCustomPeriod && McMonitor.targetCargoBytes == 2370;

    private void McLifecycle()
    {
        // Native component creation/removal on a disposable entity slot. Do not
        // increment the entity cursor or let this incomplete entity tick/render.
        int entity = Enumerable.Range(1, _mcFactory.entityPool.Length - 1).Reverse().First(id => _mcFactory.entityPool[id].id == 0);
        var oldEntity = _mcFactory.entityPool[entity];
        bool oldKey = Bridge.IsMonitorEnabled(McPlanet, entity);
        int activeId = 0;
        long oldBalance = Bridge.Balance();
        try
        {
            _mcFactory.entityPool[entity].id = entity;
            Bridge.SetMonitorEnabled(McPlanet, entity, true); // stale opt-in for the reused entity slot
            activeId = McTraffic.NewMonitorComponent(entity);
            bool fresh = !Bridge.IsMonitorEnabled(McPlanet, entity) && McTraffic.monitorPool[activeId].spawnItemOperator == 0;
            Bridge.SetMonitorEnabled(McPlanet, entity, true);
            int first = activeId;
            McTraffic.RemoveMonitorComponent(activeId);
            activeId = 0;
            bool removed = !Bridge.IsMonitorEnabled(McPlanet, entity);
            activeId = McTraffic.NewMonitorComponent(entity);
            Check(fresh && removed && activeId == first && !Bridge.IsMonitorEnabled(McPlanet, entity) &&
                McTraffic.monitorPool[activeId].spawnItemOperator == 0 && Bridge.Balance() == oldBalance,
                "monitor-coreoff-component-reuse", $"entity={entity}; newCleared={fresh}; removedCleared={removed}; slot={first}/{activeId}");
        }
        finally
        {
            if (activeId > 0) McTraffic.RemoveMonitorComponent(activeId);
            Bridge.SetMonitorEnabled(McPlanet, entity, oldKey);
            _mcFactory.entityPool[entity] = oldEntity;
        }
    }

    private void McRestore()
    {
        Ui.ShutMonitorWindow();
        _mcTestPrices?.Add(_mcUnpriced, _mcRemovedPrice);
        McClearPath();
        McMonitor.pcId = _mcOriginal.pcId;
        McMonitor.SetTargetBelt(_mcOriginal.targetBeltId, _mcOriginal.offset);
        McMonitor.SetCargoFilter(_mcOriginal.cargoFilter);
        McMonitor.SetPeriodTickCount(_mcOriginal.curPeriodTickCount);
        McMonitor.SetTargetCargoBytes(_mcOriginal.targetCargoBytes);
        McMonitor.lastCargoId = McMonitor.formerCargoId = McMonitor.lastCargoOffset = -1;
        McMonitor.lastCargoStack = 0;
        McTraffic.beltPool[_mcBelt] = default;
        int pathId = _mcPath.id;
        McTraffic.RemoveCargoPath(pathId);
        Bridge.SetMonitorEnabled(McPlanet, McMonitor.entityId, _mcEnabled);
        Bridge.SetMonitorEnabled(McPlanet, McTraffic.monitorPool[_mcOtherId].entityId, _mcOtherEnabled);
        foreach (var entry in _mcHeld)
        {
            ref MonitorComponent monitor = ref entry.traffic.monitorPool[entry.id];
            if (monitor.id != entry.id || monitor.entityId != entry.entity) continue;
            monitor.SetSpawnOperator(entry.op);
            monitor.spawnItemAccumulator = entry.accumulator;
        }
        _mcHeld.Clear();
        GameMain.sandboxToolsEnabled = _mcSandbox;
        Points(_mcPoints);
        Check(!McWindow.gameObject.activeInHierarchy && McTraffic.GetCargoPath(pathId) == null &&
            McMonitor.targetBeltId == _mcOriginal.targetBeltId && McMonitor.pcId == _mcOriginal.pcId &&
            McMonitor.spawnItemOperator == _mcOriginal.spawnItemOperator && Bridge.Balance() == _mcPoints && McEnabled == _mcEnabled &&
            (_mcTestPrices == null || Bridge.GetUnitPrice(_mcUnpriced) == _mcRemovedPrice),
            "monitor-coreoff-fixture-restored", "temporary path removed; original monitor and balance restored in the private world");
    }

    private void AddMonitorCoreOffSteps()
    {
        Do("monitor-coreoff-prepare", McPrepare);
        Wait(0.15f, 12);
        Do("monitor-normal-off", () =>
        {
            if (McTop.isOn) McClick(McTop.transform);
        });
        Wait(0.1f, 20);
        Do("monitor-normal-off-zh", () =>
        {
            Check(!McEnabled && !McTop.isOn && !McWindow.spawnGroup.activeInHierarchy && !McLayoutActive && !McSharedActive,
                "monitor-coreoff-normal-off");
            Check(McSizeIs(472f) && McCaptionVisible("流速监测器") && McWindow.cargoFlowImage.isActiveAndEnabled,
                "monitor-layout-a-off-zh", $"size={McWindow.monitorWindowRect.rect.size}; graph={McWindow.cargoFlowImage.isActiveAndEnabled}");
            McCheckHeaderBand("monitor-header-off-band", !McLayoutActive && McSizeIs(472f));
            Localization.CurrentLanguageLCID = Localization.LCID_ENUS;
        });
        Wait(0.2f, 20);
        Do("monitor-normal-off-en", () =>
        {
            string title = "流速器".Translate();
            Check(!McEnabled && !McLayoutActive && McSizeIs(472f) && title != "流速监测器" && McCaptionVisible(title) &&
                !McWindow.spawnGroup.activeInHierarchy, "monitor-layout-a-off-en", $"title={title}; size={McWindow.monitorWindowRect.rect.size}");
            Localization.CurrentLanguageLCID = Localization.LCID_ZHCN;
        });
        Wait(0.2f, 20);
        Do("monitor-normal-on", () =>
        {
            _mcNativeRects = McSnapshotNative();
            _mcNativeGraphMaterial = McWindow.cargoFlowImage.material;
            McWindow.periodSlider.value = McWindow.periodSlider.maxValue * .20f;
            McWindow.cargoFlowInputField.text = "117";
            McWindow.cargoFlowInputField.onEndEdit.Invoke("117");
            int ticks = McMonitor.curPeriodTickCount, target = McMonitor.targetCargoBytes;
            string hit = McClick(McTop.transform);
            Check(ticks >= 60 && ticks < 3600 && target == 1170 &&
                  McMonitor.curPeriodTickCount == ticks && McMonitor.targetCargoBytes == target && McWindow.periodSlider.interactable,
                "monitor-cycle-top-only-keeps-settings", $"ticks={ticks}/{McMonitor.curPeriodTickCount}; target={target}/{McMonitor.targetCargoBytes}");
            Check(McEnabled && McTop.isOn && McGate.gameObject.activeInHierarchy && !McGate.isOn &&
                McMonitor.spawnItemOperator == 0 && McLayoutActive && McSharedActive,
                "monitor-coreoff-normal-enable-idle", $"operator={McMonitor.spawnItemOperator}; click={hit}");
        });
        Wait(0.15f, 20);
        Do("monitor-layout-a-idle-check", () =>
        {
            McCheckExpandedIdle();
            Capture("monitor-layout-a-idle");
        });
        Wait(0f, 20);
        Do("monitor-layout-a-control-rays", McControlRays);
        Wait(0.1f, 6);
        AddMonitorCycleVisualSteps();
        AddMonitorSettingsCycleSteps();
        Do("monitor-consume-prep", () =>
        {
            McClick(McGate.transform);
            Check(McGate.isOn && McMonitor.spawnItemOperator == 2 && McMonitor.curPeriodTickCount == 3600 &&
                McMonitor.targetCargoBytes == 72000 && McWindow.spawnSwitch.gameObject.activeInHierarchy,
                "monitor-coreoff-consume-preset", $"op={McMonitor.spawnItemOperator}; ticks={McMonitor.curPeriodTickCount}; bytes={McMonitor.targetCargoBytes}");
            McFilter(Belt);
            McMonitor.pcId = 0; // native no-network sentinel, restored for the paired powered case
            McSeed(MonitorInput, Belt, 4);
            McStart(Belt);
        });
        McWaitTicks("monitor-no-power-ticks");
        Do("monitor-unpowered", () =>
        {
            var now = McSample(Belt);
            Check(McTicks() && McPower == 0d && McMonitor.cargoFilter == Belt && McStack(MonitorInput, Belt) == 4 &&
                now.balance == _mcBefore.balance && now.consumed == _mcBefore.consumed,
                "monitor-coreoff-no-power", $"ticks={now.tick - _mcBefore.tick}; power={McPower:F3}; stack={McStack(MonitorInput, Belt)}");
            McMonitor.pcId = _mcOriginal.pcId;
        });
        WaitUntil("monitor-powered-consume-wait", 4f, 3, () => McStack(MonitorInput, Belt) == 0 && McSample(Belt).consumed >= _mcBefore.consumed + 4);
        Wait(0f, 2);
        Do("monitor-consumed", () =>
        {
            var now = McSample(Belt);
            string shown = now.balance.ToString("N0", CultureInfo.InvariantCulture);
            Check(McPower > 0.1d && McStack(MonitorInput, Belt) == 0 && now.balance - _mcBefore.balance == 16 &&
                now.consumed - _mcBefore.consumed == 4 && McText("iex-monitor-shared-value")?.text == shown,
                "monitor-coreoff-consume-paid", $"credit={now.balance - _mcBefore.balance}; consumed={now.consumed - _mcBefore.consumed}; power={McPower:F3}");
            McSeed(MonitorInput, MonitorFastBelt, 1);
            McStart(MonitorFastBelt);
        });
        McWaitTicks("monitor-filter-mismatch-ticks");
        Do("monitor-filter-mismatch", () =>
        {
            var now = McSample(MonitorFastBelt);
            Check(McTicks() && McMonitor.cargoFilter == Belt && McStack(MonitorInput, MonitorFastBelt) == 1 &&
                now.balance == _mcBefore.balance && now.consumed == _mcBefore.consumed,
                "monitor-coreoff-filter-blocked", $"filter={McMonitor.cargoFilter}; cargo={MonitorFastBelt}; stack={McStack(MonitorInput, MonitorFastBelt)}");
            McFilter(0);
        });
        WaitUntil("monitor-empty-filter-consume-wait", 4f, 3, () => McStack(MonitorInput, MonitorFastBelt) == 0 && McSample(MonitorFastBelt).consumed > _mcBefore.consumed);
        Do("monitor-consume-all", () =>
        {
            var now = McSample(MonitorFastBelt);
            Check(McMonitor.cargoFilter == 0 && McUnquoted() &&
                McStack(MonitorInput, MonitorFastBelt) == 0 && now.balance - _mcBefore.balance == 23 && now.consumed - _mcBefore.consumed == 1,
                "monitor-coreoff-empty-filter-consume", $"credit={now.balance - _mcBefore.balance}; consumed={now.consumed - _mcBefore.consumed}");
            Check(McLayoutActive && McText("iex-monitor-product-name")?.text == "全部货物" &&
                McText("iex-monitor-state")?.text == "回收全部货物，仅已定价物品计点" && McUnquoted(),
                "monitor-layout-a-empty-recycle", $"item={McText("iex-monitor-product-name")?.text}; state={McText("iex-monitor-state")?.text}");
            McSeed(MonitorInput, _mcUnpriced, 1);
            McStart(_mcUnpriced);
        });
        WaitUntil("monitor-unpriced-consume-wait", 4f, 3, () => McStack(MonitorInput, _mcUnpriced) == 0 && McSample(_mcUnpriced).consumed > _mcBefore.consumed);
        Do("monitor-unpriced-consumed", () =>
        {
            var now = McSample(_mcUnpriced);
            Check(McStack(MonitorInput, _mcUnpriced) == 0 && now.balance == _mcBefore.balance && now.consumed - _mcBefore.consumed == 1,
                "monitor-coreoff-unpriced-consume", $"item={_mcUnpriced}; credit={now.balance - _mcBefore.balance}; consumed={now.consumed - _mcBefore.consumed}");
            string hit = McClick(McWindow.spawnSwitch.uiButton.transform);
            Check(McMonitor.spawnItemOperator == 1 && McMonitor.curPeriodTickCount == 3600 && McMonitor.targetCargoBytes == 3600,
                "monitor-coreoff-generate-preset", $"op={McMonitor.spawnItemOperator}; ticks={McMonitor.curPeriodTickCount}; bytes={McMonitor.targetCargoBytes}; click={hit}");
            McStart(Belt);
        });
        McWaitTicks("monitor-empty-filter-generate-ticks");
        Do("monitor-empty-filter-generate", () =>
        {
            Check(McTicks() && McMonitor.cargoFilter == 0 && McCargoCount() == 0 && Bridge.Balance() == _mcBefore.balance,
                "monitor-coreoff-empty-filter-generate", $"op={McMonitor.spawnItemOperator}; slots={McCargoCount()}");
            bool switchPosition = McModeSwitchBetweenLabels(out var switchGeometry);
            Check(McLayoutActive && McText("iex-monitor-product-name")?.text == "未选择物品" &&
                McText("iex-monitor-state")?.text == "请选择兑换物品" && McUnquoted() && switchPosition,
                "monitor-layout-a-empty-generate", $"item={McText("iex-monitor-product-name")?.text}; " +
                $"state={McText("iex-monitor-state")?.text}; switch-between={switchPosition}; {switchGeometry}");
            McRateLabels();
            Capture("monitor-layout-a-empty-generate-shot");
        });
        Wait(0f, 20);
        Do("monitor-unpriced-generate-prep", () =>
        {
            McFilter(_mcUnpriced);
            McStart(_mcUnpriced);
        });
        McWaitTicks("monitor-unpriced-generate-ticks");
        Do("monitor-unpriced-generate", () =>
        {
            var now = McSample(_mcUnpriced);
            Check(McTicks() && McMonitor.cargoFilter == _mcUnpriced && McCargoCount() == 0 &&
                now.balance == _mcBefore.balance && now.produced == _mcBefore.produced,
                "monitor-coreoff-unpriced-generate", $"filter={McMonitor.cargoFilter}; slots={McCargoCount()}");
            McFilter(Belt);
            Points(3);
            McStart(Belt);
        });
        WaitUntil("monitor-poor-generate-wait", 4f, 3, () => McTicks() && McMonitor.spawnItemAccumulator >= 1d);
        Do("monitor-poor-generate", () =>
        {
            var now = McSample(Belt);
            Check(McTicks() && McMonitor.spawnItemAccumulator >= 1d && now.balance == 3 && McCargoCount() == 0 && now.produced == _mcBefore.produced,
                "monitor-coreoff-poor-generate", $"balance={now.balance}; due={McMonitor.spawnItemAccumulator:F2}; slots={McCargoCount()}");
            Points(9);
            McStart(Belt);
        });
        WaitUntil("monitor-paid-generate-wait", 4f, 3, () => McTicks() && McStack(MonitorOutput, Belt) == 2 && McSample(Belt).produced >= _mcBefore.produced + 2);
        Do("monitor-paid-generate", () =>
        {
            var now = McSample(Belt);
            Check(McStack(MonitorOutput, Belt) == 2 && McCargoCount() == 1 && now.balance == 1 && now.produced - _mcBefore.produced == 2,
                "monitor-coreoff-generate-paid", $"spent={_mcBefore.balance - now.balance}; produced={now.produced - _mcBefore.produced}; remainder={now.balance}");
            Points(100);
            McStart(Belt);
        });
        WaitUntil("monitor-refill-stack-wait", 4f, 3, () => McTicks() && McStack(MonitorOutput, Belt) == 4 && McMonitor.spawnItemAccumulator >= 1d);
        Do("monitor-full-stack", () =>
        {
            var now = McSample(Belt);
            Check(McTicks() && McStack(MonitorOutput, Belt) == 4 && McCargoCount() == 1 && McMonitor.spawnItemAccumulator >= 1d &&
                now.balance == 92 && now.produced - _mcBefore.produced == 2,
                "monitor-coreoff-fill-and-block", $"stack={McStack(MonitorOutput, Belt)}; remaining={now.balance}; produced={now.produced - _mcBefore.produced}; due={McMonitor.spawnItemAccumulator:F2}");
            string hit = McClick(McTop.transform);
            Check(!McEnabled && McMonitor.spawnItemOperator == 0 && !McWindow.spawnGroup.activeInHierarchy &&
                  McWindow.periodSlider.interactable && McMonitor.curPeriodTickCount == 3600,
                "monitor-coreoff-normal-disable", $"op={McMonitor.spawnItemOperator}; click={hit}");
        });
        Wait(0.1f, 20);
        Do("monitor-normal-layout-restored", () =>
        {
            Check(McNativeRestored() && McCaptionVisible("流速监测器"), "monitor-layout-a-native-restored",
                $"size={McWindow.monitorWindowRect.rect.size}; custom={McLayoutActive}");
            Ui.ShutMonitorWindow();
            McClearPath();
            GameMain.sandboxToolsEnabled = true;
            McOpen(_mcId);
        });
        Wait(0.1f, 8);
        Do("monitor-sandbox-native-check", () =>
        {
            Check(McNativeRestored() && McCaptionVisible("流速监测器") && McWindow.spawnGroup.activeInHierarchy &&
                McWindow.spawnToggle.image.enabled, "monitor-layout-a-sandbox-restored",
                $"size={McWindow.monitorWindowRect.rect.size}; native={McWindow.spawnToggle.image.enabled}; custom={McLayoutActive}");
            Capture("monitor-layout-a-off-sandbox");
        });
        Wait(0f, 20);
        Do("monitor-sandbox-native-start", () =>
        {
            Check(!McEnabled && McWindow.spawnGroup.activeInHierarchy && !McGate.gameObject.activeInHierarchy &&
                McWindow.spawnToggle.image.enabled && !McWindow.spawnToggle.isOn,
                "monitor-coreoff-sandbox-native-off", $"sandbox={GameMain.sandboxToolsEnabled}; nativeVisible={McWindow.spawnToggle.image.enabled}");
            Points(0);
            McStart(Belt);
            McClick(McWindow.spawnToggle.transform);
        });
        WaitUntil("monitor-sandbox-native-wait", 4f, 3, () => McStack(MonitorOutput, Belt) > 0);
        Do("monitor-sandbox-native-result", () =>
        {
            Check(!McEnabled && McMonitor.spawnItemOperator == 1 && McStack(MonitorOutput, Belt) > 0 && Bridge.Balance() == 0,
                "monitor-coreoff-sandbox-native-free", $"op={McMonitor.spawnItemOperator}; units={McStack(MonitorOutput, Belt)}");
            McClick(McWindow.spawnToggle.transform);
            McClearPath();
            McClick(McTop.transform);
            Check(McEnabled && McMonitor.spawnItemOperator == 0 && McGate.gameObject.activeInHierarchy && !McGate.isOn &&
                !McWindow.spawnToggle.image.enabled, "monitor-coreoff-sandbox-mod-idle", $"op={McMonitor.spawnItemOperator}");
        });
        Do("monitor-sandbox-mode-gate", () =>
        {
            McClick(McGate.transform);
            _mcSandboxConsume = McMonitor.spawnItemOperator == 2 && McMonitor.curPeriodTickCount == 3600 && McMonitor.targetCargoBytes == 72000;
        });
        Wait(0.15f, 8);
        Do("monitor-sandbox-mode-switch", () =>
        {
            string hit = McClick(McWindow.spawnSwitch.uiButton.transform);
            Check(_mcSandboxConsume && McMonitor.spawnItemOperator == 1 && McMonitor.curPeriodTickCount == 3600 && McMonitor.targetCargoBytes == 3600,
                "monitor-coreoff-sandbox-presets", $"consume={_mcSandboxConsume}; op={McMonitor.spawnItemOperator}; ticks={McMonitor.curPeriodTickCount}; bytes={McMonitor.targetCargoBytes}; click={hit}");
            McStart(Belt);
        });
        WaitUntil("monitor-sandbox-mod-wait", 4f, 3, () => McTicks() && McMonitor.spawnItemAccumulator >= 1d);
        Do("monitor-sandbox-mod-paid-gate", () =>
        {
            var now = McSample(Belt);
            Check(McTicks() && McMonitor.spawnItemAccumulator >= 1d && McCargoCount() == 0 && now.balance == 0 && now.produced == _mcBefore.produced,
                "monitor-coreoff-sandbox-no-free-exchange", $"ticks={now.tick - _mcBefore.tick}; due={McMonitor.spawnItemAccumulator:F2}; slots={McCargoCount()}");
            McCustomSettings();
            Check(McCustomKept() && McWindow.spawnToggle.isOn, "monitor-coreoff-sandbox-custom-edited",
                $"period={McMonitor.curPeriodTickCount}; bytes={McMonitor.targetCargoBytes}");
            McWindow.monitorId = _mcOtherId;
        });
        Wait(0.05f, 4);
        Do("monitor-sandbox-switch-back", () =>
        {
            bool wasOff = McWindow.monitorId == _mcOtherId && !McWindow.spawnToggle.isOn && !McTop.isOn;
            int edited = _mcCustomPeriod;
            McWindow.monitorId = _mcId; // native monitorId setter => RefreshMonitorWindow
            Check(wasOff && McCustomKept(), "monitor-coreoff-sandbox-switch-keeps-settings",
                $"previousNativeOff={wasOff}; expected={edited}/2370; actual={McMonitor.curPeriodTickCount}/{McMonitor.targetCargoBytes}; op={McMonitor.spawnItemOperator}");
            McCustomSettings(); // independent setup for the close/reopen path below
            McWindow.monitorId = _mcOtherId;
            Ui.ShutMonitorWindow();
            McOpen(_mcId);
            Check(McCustomKept(), "monitor-coreoff-sandbox-reopen-keeps-settings",
                $"expected={_mcCustomPeriod}/2370; actual={McMonitor.curPeriodTickCount}/{McMonitor.targetCargoBytes}");
        });
        Do("monitor-coreoff-reuse", McLifecycle);
        Do("monitor-coreoff-restore", McRestore);
    }
}

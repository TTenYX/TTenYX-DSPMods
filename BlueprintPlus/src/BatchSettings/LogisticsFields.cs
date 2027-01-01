using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using BlueprintPlus.UI;

namespace BlueprintPlus.BatchSettings;

internal static class LogisticsFields
{
    // The payload consumed by BuildingParameters.ApplyPrebuildParametersToEntity in 29659.
    // The vein list of an advanced miner starts *after* the station block.
    private const int StationBlock = 2048, DispenserBlock = 128;
    private const int MaxCargoSlots = 6, MaxPorts = 16, PortBase = 192, StationBase = 320;
    private const long KnownGroups = (1L << 30) - 1;
    private const int Warper = 1210;
    private const string SlotZh = "货槽与供需", SlotEn = "Cargo slots";
    private const string PortZh = "端口与配队", PortEn = "Ports and routes";
    private const string TripZh = "运距与起运量", TripEn = "Range and load";
    private const string GeneralZh = "站点设置", GeneralEn = "Station settings";
    private const string KeepZh = "固定库存", KeepEn = "Fixed inventory";
    private const string DispenserZh = "配送器", DispenserEn = "Dispenser";

    internal static void Register(List<BatchField> fields)
    {
        for (int i = 0; i < MaxCargoSlots; i++) RegisterSlot(fields, i);
        for (int i = 0; i < MaxPorts; i++) RegisterPort(fields, i);
        RegisterStation(fields);
        RegisterDispenser(fields);
    }

    private static BatchField Field(string key, string zh, string en, BatchKind kind, string groupZh, string groupEn,
        Func<BatchTarget, object> read, Func<BatchTarget, object, BatchContext, string> check,
        Func<BatchTarget, object, BatchContext, string> write) =>
        new(key, BatchCategory.Logistics, zh, en, kind, read, check, write) { GroupZh = groupZh, GroupEn = groupEn };

    private static string L(string zh, string en) => Loc.L(zh, en);
    private static string Unavailable => L("当前没有兼容的物流组件", "No compatible logistics component");
    private static string Bounds => L("数值超出该型号或科技允许的范围", "Value is outside this model's or research level's range");
    private static string LostPayload => L("存在未识别的预建参数，不能安全合并", "Unrecognized pending parameters cannot be safely merged");
    private static string FullBag => L("主背包无法完整接收旧货及增产点", "Main inventory cannot accept all old cargo and proliferation points");
    private static GameHistoryData History(BatchTarget t) => t.Factory.gameData.history;
    private static string SlotKey(int i, string suffix) => $"station.slot.{i + 1}.{suffix}";
    private static bool IsRegular(BatchTarget t) => t.Desc.isStation && !t.Desc.isCollectStation && !t.Desc.isVeinCollector;
    private static bool IsInterstellar(BatchTarget t) => IsRegular(t) && t.Desc.isStellarStation;
    private static bool IsVein(BatchTarget t) => t.Desc.isStation && t.Desc.isVeinCollector;
    private static bool HasPiler(BatchTarget t) => IsRegular(t) || IsVein(t);

    private static StationComponent Station(BatchTarget t)
    {
        if (t.IsPrebuild || !t.Desc.isStation) return null;
        int id = t.Entity.stationId;
        StationComponent[] pool = t.Factory.transport.stationPool;
        StationComponent s = id > 0 && id < (pool?.Length ?? 0) ? pool[id] : null;
        return s != null && s.id == id && s.entityId == t.Id ? s : null;
    }

    private static DispenserComponent Dispenser(BatchTarget t)
    {
        if (t.IsPrebuild || !t.Desc.isDispenser) return null;
        int id = t.Entity.dispenserId;
        DispenserComponent[] pool = t.Factory.transport.dispenserPool;
        DispenserComponent d = id > 0 && id < (pool?.Length ?? 0) ? pool[id] : null;
        return d != null && d.id == id && d.entityId == t.Id ? d : null;
    }

    private static int NativeParam(BatchTarget t, int block, int i, int fallback = 0) =>
        t.Prebuild.parameters?.Length >= block ? t.Prebuild.parameters[i] : fallback;

    private static bool CanMerge(BatchTarget t, int block)
    {
        if (!t.IsPrebuild) return true;
        ref PrebuildData p = ref t.Prebuild;
        int length = p.parameters?.Length ?? 0;
        if (length > 65536 || p.paramCount < 0 || p.paramCount > length) return false;
        if (length >= block) return true;
        // The game ignores a short block. Padding a non-empty short block could activate unrelated fields.
        for (int i = 0; i < length; i++) if (p.parameters[i] != 0) return false;
        return true;
    }

    private static void Merge(BatchTarget t, int block, Action<int[]> edit)
    {
        ref PrebuildData p = ref t.Prebuild;
        var copy = new int[Math.Max(block, p.parameters?.Length ?? 0)];
        if (p.parameters != null) Array.Copy(p.parameters, copy, p.parameters.Length);
        edit(copy);
        p.parameters = copy;
        p.paramCount = Math.Max(block, p.paramCount);
    }

    private static int CapacityLimit(BatchTarget t)
    {
        GameHistoryData h = History(t);
        int extra = IsInterstellar(t) ? h.remoteStationExtraStorage : h.localStationExtraStorage;
        return Math.Max(0, t.Desc.stationMaxItemCount + extra);
    }

    private static int CargoSlots(BatchTarget t, StationComponent s)
    {
        if (!t.Desc.isStation) return 0;
        int size = s?.storage?.Length ?? (t.IsPrebuild ? t.Desc.stationMaxItemKinds : 0);
        if (t.Desc.isCollectStation)
            size = Math.Min(size, s?.collectionIds?.Length ?? (t.Factory.planet.gasItems?.Length ?? 0));
        else if (t.Desc.isVeinCollector)
            size = Math.Min(size, s?.collectionIds?.Length ?? 1);
        return Math.Min(MaxCargoSlots, size);
    }

    private static int FixedResource(BatchTarget t, int i)
    {
        if (t.Desc.isCollectStation) return t.Factory.planet.gasItems[i];
        if (!t.Desc.isVeinCollector) return 0;
        if (t.Prebuild.filterId > 0) return t.Prebuild.filterId;
        int resource = 0;
        // Do not pick an arbitrary resource if the pending miner has an ambiguous vein list.
        for (int j = StationBlock; j < Math.Min(t.Prebuild.paramCount, t.Prebuild.parameters?.Length ?? 0); j++)
        {
            int id = t.Param(j);
            if (id <= 0 || id >= t.Factory.veinCursor || t.Factory.veinPool[id].id != id) return 0;
            int product = t.Factory.veinPool[id].productId;
            if (resource != 0 && product != resource) return 0;
            resource = product;
        }
        return resource;
    }

    private static bool TrySlot(BatchTarget t, int i, out StationStore slot)
    {
        slot = default;
        StationComponent s = Station(t);
        if (i >= CargoSlots(t, s)) return false;
        if (s != null) { slot = s.storage[i]; return true; }
        if (!t.IsPrebuild) return false;
        int p = i * 6;
        int item = NativeParam(t, StationBlock, p);
        int local = NativeParam(t, StationBlock, p + 1);
        int remote = NativeParam(t, StationBlock, p + 2);
        if (!IsRegular(t))
        {
            int fixedItem = FixedResource(t, i);
            if (fixedItem <= 0 || (t.Desc.isCollectStation && item > 0 && item != fixedItem)) return false;
            slot.itemId = fixedItem;
            slot.max = CapacityLimit(t);
            slot.localLogic = IsVein(t) ? ELogisticStorage.Supply : ELogisticStorage.None;
            slot.remoteLogic = t.Desc.isCollectStation ? ELogisticStorage.Supply : ELogisticStorage.None;
        }
        if (item <= 0 || local < 0 || local > 2 || remote < 0 || remote > 2) return true;
        if (IsRegular(t)) slot.itemId = item;
        slot.max = Math.Min(CapacityLimit(t), NativeParam(t, StationBlock, p + 3));
        slot.localLogic = (ELogisticStorage)local;
        slot.remoteLogic = t.Desc.isStellarStation ? (ELogisticStorage)remote : ELogisticStorage.None;
        slot.keepMode = NativeParam(t, StationBlock, p + 4);
        slot.keepIncRatio = NativeParam(t, StationBlock, p + 5) * 0.00001f;
        return true;
    }

    private static bool CanMergeSlot(BatchTarget t, int i)
    {
        if (!CanMerge(t, StationBlock)) return false;
        if (!t.IsPrebuild) return true;
        int p = i * 6;
        if (NativeParam(t, StationBlock, p) <= 0) return true;
        return NativeParam(t, StationBlock, p + 1) is >= 0 and <= 2 && NativeParam(t, StationBlock, p + 2) is >= 0 and <= 2;
    }

    private static void RegisterSlot(List<BatchField> fields, int i)
    {
        int n = i + 1;
        string itemKey = SlotKey(i, "item"), capacityKey = SlotKey(i, "capacity"), localKey = SlotKey(i, "local"),
            remoteKey = SlotKey(i, "remote"), keepKey = SlotKey(i, "keep"), incKey = SlotKey(i, "keep-inc");
        fields.Add(new BatchField(itemKey, BatchCategory.Logistics, $"货槽 {n} · 商品", $"Slot {n} · item", BatchKind.Item,
            t => IsRegular(t) && TrySlot(t, i, out var s) ? s.itemId : null,
            (t, v, c) => CheckReplacement(t, i, (int)v, c, reserve: true),
            (t, v, c) => Replace(t, i, (int)v, c))
        {
            GroupZh = SlotZh, GroupEn = SlotEn, Unit = $"station.slot.{n}", Order = 10,
            Related = new[] { capacityKey, localKey, remoteKey, keepKey, incKey },
            Impact = (t, v, c) => ReplacementImpact(t, i, (int)v, c),
            Evidence = (t, v, c) => ReplacementEvidence(t, i, c),
        });
        Add(capacityKey, $"货槽 {n} · 容量", $"Slot {n} · capacity", BatchKind.Integer, 3,
            _ => true, s => s.max, v => (int)v, (t, n0) => n0 >= 0 && n0 <= CapacityLimit(t));
        Add(localKey, $"货槽 {n} · 本地供需", $"Slot {n} · local mode", BatchKind.Choice, 1,
            t => !t.Desc.isCollectStation, s => (int)s.localLogic, v => (int)v,
            (t, n0) => n0 >= 0 && n0 <= (IsVein(t) ? 1 : 2), t => StorageChoices(!IsVein(t)));
        Add(remoteKey, $"货槽 {n} · 星际供需", $"Slot {n} · interstellar mode", BatchKind.Choice, 2,
            t => t.Desc.isStellarStation && !t.Desc.isVeinCollector, s => (int)s.remoteLogic, v => (int)v,
            (t, n0) => n0 >= 0 && n0 <= (t.Desc.isCollectStation ? 1 : 2), t => StorageChoices(!t.Desc.isCollectStation));
        Add(keepKey, $"货槽 {n} · 固定库存", $"Slot {n} · fixed inventory", BatchKind.Choice, 4,
            _ => true, s => s.keepMode, v => (int)v, (_, n0) => n0 >= 0 && n0 <= 3, _ => KeepChoices(), sandbox: true);
        Add(incKey, $"货槽 {n} · 每件增产点", $"Slot {n} · proliferation per item", BatchKind.Number, 5,
            _ => true, s => CanonicalRatio(s.keepIncRatio), v => RoundInt((double)v * 100000d),
            (_, n0) => n0 >= 0 && n0 <= 1000000, sandbox: true);

        void Add(string key, string zh, string en, BatchKind kind, int offset, Func<BatchTarget, bool> applies,
            Func<StationStore, object> read, Func<object, int> encode, Func<BatchTarget, int, bool> valid,
            Func<BatchTarget, IReadOnlyList<BatchChoice>> choices = null, bool sandbox = false)
        {
            var field = Field(key, zh, en, kind, sandbox ? KeepZh : SlotZh, sandbox ? KeepEn : SlotEn,
                t => applies(t) && TrySlot(t, i, out var s) ? read(s) : null,
                (t, v, c) => Check(t, v, c),
                (t, v, c) =>
                {
                    string reason = Check(t, v, c);
                    if (reason != null || !TrySlot(t, i, out var current)) return reason ?? Unavailable;
                    int raw = encode(v);
                    if (t.IsPrebuild)
                    {
                        if (current.itemId == 0) return null; // the selected item field already supplied the neutral value
                        int p = i * 6;
                        Merge(t, StationBlock, a =>
                        {
                            if (a[p] <= 0) WriteSlot(a, p, current); // fixed-resource collector marker/defaults
                            a[p + offset] = raw;
                        });
                    }
                    else
                    {
                        StationComponent station = Station(t);
                        if (station == null) return Unavailable;
                        lock (station.storage)
                        {
                            ref StationStore dst = ref station.storage[i];
                            switch (offset)
                            {
                                case 1: dst.localLogic = (ELogisticStorage)raw; break;
                                case 2: dst.remoteLogic = (ELogisticStorage)raw; break;
                                case 3: dst.max = raw; break;
                                case 4: dst.keepMode = raw; break;
                                case 5: dst.keepIncRatio = raw / 100000f; break;
                            }
                        }
                        if (offset == 1) RefreshLocal(t, c);
                        if (offset == 2) RefreshGalaxy(t, c);
                    }
                    return null;
                });
            field.Unit = $"station.slot.{n}";
            field.Order = 20 + offset;
            field.Sandbox = sandbox;
            field.Choices = choices;
            if (sandbox)
                field.Impact = (_, _, _) => L("沙盒：可生成、移除库存或改变增产点", "Sandbox: may create or remove cargo or change proliferation");
            fields.Add(field);

            string Check(BatchTarget t, object v, BatchContext c)
            {
                if (!applies(t) || !TrySlot(t, i, out var s)) return Unavailable;
                if (sandbox && !GameMain.sandboxToolsEnabled) return L("原版沙盒工具未开启", "Vanilla sandbox tools are disabled");
                if (!CanMergeSlot(t, i)) return LostPayload;
                if (offset == 5 && ((double)v < 0d || (double)v > 10d || Math.Abs(Math.Round((double)v, 5) - (double)v) > 1e-8))
                    return L("每件增产点须为 0–10，最多五位小数", "Use 0–10 proliferation points per item, up to five decimals");
                int raw = encode(v);
                if (!valid(t, raw)) return Bounds;
                int item = c.Next(itemKey) is int chosen ? chosen : s.itemId;
                return item > 0 || raw == 0 ? null : L("先为同一货槽选择商品", "Select an item for this cargo slot first");
            }
        }
    }

    private static double CanonicalRatio(float f) => Math.Round((double)f, 5);
    private static int RoundInt(double d) => (int)Math.Round(d, MidpointRounding.AwayFromZero);

    private static void WriteSlot(int[] a, int p, StationStore s)
    {
        a[p] = s.itemId;
        a[p + 1] = (int)s.localLogic;
        a[p + 2] = (int)s.remoteLogic;
        a[p + 3] = s.max;
        a[p + 4] = s.keepMode;
        a[p + 5] = RoundInt(CanonicalRatio(s.keepIncRatio) * 100000d);
    }

    private static string CheckReplacement(BatchTarget t, int i, int item, BatchContext c, bool reserve)
    {
        if (!IsRegular(t) || !TrySlot(t, i, out StationStore old)) return Unavailable;
        if (item == old.itemId) return null;
        if (!CanMergeSlot(t, i)) return LostPayload;
        if (!ValidItem(t, item)) return L("物品未知、不可选或尚未解锁", "Item is unknown, unavailable or not unlocked");
        if (item == 0 && (Nonzero("capacity") || Nonzero("local") || Nonzero("remote") || Nonzero("keep") || Nonzero("keep-inc")))
            return L("清空货槽与保留其容量、供需或固定库存设置冲突", "Clearing the slot conflicts with keeping its capacity, logistics mode or fixed inventory");
        if (item > 0)
        {
            int count = CargoSlots(t, Station(t));
            for (int j = 0; j < count; j++)
                if (j != i && (c.Next(SlotKey(j, "item")) is int other && other == item ||
                    TrySlot(t, j, out var s) && s.itemId == item))
                    return L("另一货槽已使用该商品；请先清除冲突槽", "Another slot uses this item; clear the conflicting slot first");
        }
        if (t.IsPrebuild) return null;
        StationComponent station = Station(t);
        if (station == null) return Unavailable;
        var flights = Flights(t, station, old.itemId, c);
        if (c.SafeStationReplacement && (old.localOrder != 0 || old.remoteOrder != 0 || flights.HasOrders))
            return L("货槽有在途订单；安全换货已拦截", "Active orders: safe station replacement blocked this slot");
        if (flights.Receiving && !HasReceivingSlot(t, i, old.itemId, c))
            return L("到站或折返的旧货将没有接收货槽", "Incoming or returning old cargo would have no receiving slot");
        if (old.count < 0 || old.inc < 0 || (old.count == 0 && old.inc != 0) || (old.count > 0 && old.itemId <= 0))
            return L("旧货库存异常，不能安全退回", "Inconsistent stock cannot be safely returned");
        if (old.count > 0 && (t.Player?.package == null || reserve && (c.Inventory == null || !c.Inventory.Reserve(old.itemId, old.count, old.inc))))
            return FullBag;
        return null;

        bool Nonzero(string setting) => c.Next(SlotKey(i, setting)) switch
        {
            int integer => integer != 0,
            double ratio => ratio != 0d,
            _ => false,
        };
    }

    private static bool ValidItem(BatchTarget t, int item)
    {
        if (item == 0) return true;
        if (item <= 0 || item == 1099) return false;
        ItemProto p = LDB.items.Select(item);
        return p != null && p.GridIndex >= 1101 && (GameMain.sandboxToolsEnabled || History(t).ItemUnlocked(item));
    }

    private static bool HasReceivingSlot(BatchTarget t, int removingSlot, int item, BatchContext c)
    {
        // Vanilla does not allow duplicates. Only an already-present compatible slot (e.g. an older save)
        // that is not being changed can prove a route for the old item; a proposed future slot cannot.
        for (int j = 0; j < MaxCargoSlots; j++)
            if (j != removingSlot && TrySlot(t, j, out var other) && other.itemId == item &&
                (c.Next(SlotKey(j, "item")) is not int next || next == item)) return true;
        return false;
    }

    private static StationStore Replaced(BatchTarget t, int i, StationStore old, int item, BatchContext context)
    {
        if (item == 0) return default; // Never leave a Supply/Demand pair on the empty item ID (native rematch accepts it).
        if (old.itemId == 0 && old.max <= 0)
        {
            if (!(context.Next(SlotKey(i, "capacity")) is int cap && cap == 0)) old.max = CapacityLimit(t);
            if (!(context.Next(SlotKey(i, "local")) is int local && local == 0)) old.localLogic = ELogisticStorage.Supply;
            if (IsInterstellar(t) && !(context.Next(SlotKey(i, "remote")) is int remote && remote == 0)) old.remoteLogic = ELogisticStorage.Supply;
        }
        old.itemId = item;
        old.count = old.inc = old.localOrder = old.remoteOrder = 0;
        return old;
    }

    private static string Replace(BatchTarget t, int i, int item, BatchContext c)
    {
        if (t.IsPrebuild)
        {
            string error = CheckReplacement(t, i, item, c, reserve: false);
            if (error != null || !TrySlot(t, i, out StationStore before)) return error ?? Unavailable;
            if (before.itemId != item) Merge(t, StationBlock, a =>
            {
                // Replacing a configured product does not normalize or rewrite any of its unselected raw settings.
                if (before.itemId > 0 && item > 0) a[i * 6] = item;
                else WriteSlot(a, i * 6, Replaced(t, i, before, item, c));
            });
            return null;
        }
        StationComponent station = Station(t);
        if (station == null) return Unavailable;
        bool local, remote;
        lock (station.storage)
        {
            string error = CheckReplacement(t, i, item, c, reserve: false);
            if (error != null) return error;
            StationStore old = station.storage[i];
            if (old.itemId == item) return null;
            StationStore next = Replaced(t, i, old, item, c);
            if (old.count > 0 && (c.Inventory == null || !c.Inventory.Return(old.itemId, old.count, old.inc))) return FullBag;
            // Return is all-or-nothing and emits no callbacks. From here to assignment no native setter can drop
            // cargo, clear another slot/port or start a second refund. The transport refresh is deferred.
            station.storage[i] = next;
            local = old.localLogic != 0 || next.localLogic != 0;
            remote = station.isStellar && (old.remoteLogic != 0 || next.remoteLogic != 0);
        }
        if (local) RefreshLocal(t, c);
        if (remote) RefreshGalaxy(t, c);
        return null;
    }

    private static string AffectedPorts(BatchTarget t, int i, bool evidence = false)
    {
        var ports = new List<string>();
        for (int j = 0; j < MaxPorts; j++)
            if (ReadPort(t, j) == i + 1)
                ports.Add(evidence ? FormattableString.Invariant($"{j + 1}:{PortEvidence(t, j)}") : (j + 1).ToString(CultureInfo.InvariantCulture));
        return string.Join(",", ports);
    }

    private static string ReplacementImpact(BatchTarget t, int i, int item, BatchContext c)
    {
        if (!TrySlot(t, i, out var old)) return null;
        var details = new List<string>();
        if (old.count > 0)
        {
            string name = LDB.items.Select(old.itemId)?.name ?? old.itemId.ToString(CultureInfo.InvariantCulture);
            details.Add(L($"退回 {name} ×{old.count}（{old.inc} 增产点）", $"Return {name} ×{old.count} ({old.inc} proliferation points)"));
        }
        var flights = Flights(t, Station(t), old.itemId, c);
        if (old.localOrder != 0 || old.remoteOrder != 0 || flights.HasOrders)
            details.Add(L($"在途拦截关闭：本地净订单 {old.localOrder}、星际净订单 {old.remoteOrder}，涉及 {flights.Count} 个航班；不改写航班",
                $"In-transit guard off: local net order {old.localOrder}, remote net order {old.remoteOrder}, {flights.Count} flights; flights are not rewritten"));
        string ports = AffectedPorts(t, i);
        if (ports.Length > 0)
        {
            string name = item == 0 ? L("无货", "no cargo") : LDB.items.Select(item)?.name;
            details.Add(L($"出货口 {ports} 当前引用此槽；保留筛选时将输出{name}", $"Outputs {ports} point to this slot and will output {name} if their filters stay unchanged"));
        }
        if (old.keepMode > 0 && item > 0 && GameMain.sandboxToolsEnabled)
            details.Add(L("既有沙盒固定库存也会作用于新商品", "Existing sandbox fixed inventory will apply to the replacement item"));
        return details.Count > 0 ? string.Join(" · ", details) : null;
    }

    private static string ReplacementEvidence(BatchTarget t, int i, BatchContext c)
    {
        if (!TrySlot(t, i, out var old)) return null;
        FlightState state = Flights(t, Station(t), old.itemId, c);
        return FormattableString.Invariant($"{old.count}/{old.inc}/{old.localOrder}/{old.remoteOrder}/{old.max}/{(int)old.localLogic}/{(int)old.remoteLogic}/{old.keepMode}/{old.keepIncRatio:R}/{state.Signature:X16}/{AffectedPorts(t, i, true)}");
    }

    private static List<BatchChoice> StorageChoices(bool demand)
    {
        var values = new List<BatchChoice> { new(0, L("仓储", "Storage")), new(1, L("供应", "Supply")) };
        if (demand) values.Add(new BatchChoice(2, L("需求", "Demand")));
        return values;
    }

    private static List<BatchChoice> KeepChoices() => new()
    {
        new(0, L("关闭", "Off")), new(1, L("全满", "Full")), new(2, L("半满", "Half")), new(3, L("清空", "Empty")),
    };

    private static int? ReadPort(BatchTarget t, int port)
    {
        if (!IsRegular(t)) return null; // Large miners output their fixed mined product, not a selectable slot.
        StationComponent s = Station(t);
        if (s != null)
            return port < (s.slots?.Length ?? 0) && s.slots[port].dir == IODir.Output ? s.slots[port].storageIdx : null;
        if (!t.IsPrebuild || port >= (t.Desc.portPoses?.Length ?? 0)) return null;
        int rawDir = NativeParam(t, StationBlock, PortBase + port * 4), filter = NativeParam(t, StationBlock, PortBase + port * 4 + 1);
        int count = CargoSlots(t, null);
        bool warper = filter == 6 && filter > count;
        bool explicitPort = rawDir is >= 0 and <= 2 && filter > 0 && (filter <= count || warper);
        if (explicitPort && (rawDir == (int)IODir.Input || warper && rawDir != (int)IODir.Output)) return null;
        if (explicitPort && rawDir == (int)IODir.Output || HasOutputConnection(t, port)) return explicitPort ? filter : 0;
        return null;
    }

    private static bool HasOutputConnection(BatchTarget t, int port)
    {
        PlanetFactory factory = t.Factory;
        factory.ReadObjectConn(t.Id, port, out bool output, out int other, out _);
        if (!output || other == 0 || other == int.MinValue) return false;
        if (other > 0)
            return other < factory.entityCursor && factory.entityPool[other].id == other && factory.entityPool[other].beltId > 0;
        int p = -other;
        return p < factory.prebuildCursor && factory.prebuildPool[p].id == p && !factory.prebuildPool[p].isDestroyed &&
            LDB.models.Select(factory.prebuildPool[p].modelIndex)?.prefabDesc?.isBelt == true;
    }

    private static void RegisterPort(List<BatchField> fields, int i)
    {
        int n = i + 1;
        var field = Field($"station.output.{n}.filter", $"出货口 {n} · 筛选", $"Output {n} · filter", BatchKind.Choice, PortZh, PortEn,
            t => ReadPort(t, i), (t, v, _) => Check(t, v), (t, v, _) =>
            {
                string error = Check(t, v);
                if (error != null) return error;
                int filter = (int)v;
                if (t.IsPrebuild) Merge(t, StationBlock, a => a[PortBase + i * 4 + 1] = filter);
                else Station(t).slots[i].storageIdx = filter; // UISlotPicker.SetFilterToEntity: index only
                return null;
            });
        field.Order = 40;
        field.Choices = t =>
        {
            var choices = new List<BatchChoice> { new(0, L("无输出", "No output")) };
            int count = CargoSlots(t, Station(t));
            for (int j = 0; j < count; j++) choices.Add(new BatchChoice(j + 1, L($"货槽 {j + 1}", $"Slot {j + 1}")));
            if (CanOutputWarper(t, i, count)) choices.Add(new BatchChoice(count + 1, L("空间翘曲器", "Space warper"), LDB.items.Select(Warper)?.iconSprite));
            return choices;
        };
        field.Evidence = (t, _, _) => PortEvidence(t, i);
        fields.Add(field);

        string Check(BatchTarget t, object value)
        {
            int? before = ReadPort(t, i);
            if (!before.HasValue || value is not int filter) return Unavailable;
            int count = CargoSlots(t, Station(t));
            if (filter < 0 || filter > count && (filter != count + 1 || !CanOutputWarper(t, i, count))) return Bounds;
            if (!t.IsPrebuild) return null;
            if (!CanMerge(t, StationBlock)) return LostPayload;
            int rawDir = NativeParam(t, StationBlock, PortBase + i * 4);
            if (filter != 0 && rawDir != (int)IODir.None && rawDir != (int)IODir.Output)
                return L("预建端口记录的方向与输出冲突", "Pending port directions conflict");
            if (filter == 0 && before != 0 && !HasOutputConnection(t, i))
                return L("清除此预建端口的筛选会改变其输出方向", "Clearing this pending filter would change its port direction");
            return null;
        }
    }

    private static string PortEvidence(BatchTarget t, int i)
    {
        if (!t.IsPrebuild)
        {
            SlotData p = Station(t).slots[i];
            return FormattableString.Invariant($"{p.beltId}/{(int)p.dir}");
        }
        t.Factory.ReadObjectConn(t.Id, i, out bool output, out int other, out int otherSlot);
        return FormattableString.Invariant($"{output}/{other}/{otherSlot}/{NativeParam(t, StationBlock, PortBase + i * 4)}");
    }

    private static bool CanOutputWarper(BatchTarget t, int i, int slots) => IsInterstellar(t) && History(t).logisticShipWarpDrive &&
        (!t.IsPrebuild || slots == 5 && NativeParam(t, StationBlock, PortBase + i * 4) == (int)IODir.Output);

    private static void RegisterStation(List<BatchField> fields)
    {
        fields.Add(Field("station.name", "名称", "Station name", BatchKind.Text, GeneralZh, GeneralEn,
            t => !t.Desc.isStation || !t.IsPrebuild && Station(t) == null ? null : t.IsPrebuild ?
                t.Factory.ReadExtraInfoOnPrebuild(-t.Id) : t.Factory.ReadExtraInfoOnEntity(t.Id),
            (_, v, _) => CheckName((string)v),
            (t, v, _) =>
            {
                string name = (string)v, error = CheckName(name);
                if (error != null) return error;
                if (t.IsPrebuild) t.Factory.WriteExtraInfoOnPrebuild(-t.Id, name);
                else t.Factory.WriteExtraInfoOnEntity(t.Id, name);
                return null;
            }));
        AddCharge(fields, station: true);
        AddStationRaw(fields, "station.drone-range", "无人机运距（°）", "Drone range (°)", BatchKind.Integer, TripZh, TripEn, 1,
            IsRegular, _ => -100000000, s => RoundInt(s.tripRangeDrones * 100000000d), (s, v) => s.tripRangeDrones = v / 100000000d,
            v => RoundInt(Math.Cos((int)v * Math.PI / 180d) * 100000000d), v => RoundInt(Math.Acos(Math.Clamp(v / 100000000d, -1d, 1d)) * 180d / Math.PI),
            (_, v) => (int)v is >= 0 and <= 180);
        AddStationRaw(fields, "station.ship-range", "运输船运距（光年）", "Vessel range (ly)", BatchKind.Choice, TripZh, TripEn, 2,
            IsInterstellar, _ => 240000000, s => RoundInt(s.tripRangeShips / 100d), (s, v) => s.tripRangeShips = v * 100d,
            v => (int)v * 24000, v => RoundInt(v / 24000d),
            (_, v) => (int)v == 10000 || (int)v is >= 1 and <= 20 || (int)v is >= 22 and <= 60 && (int)v % 2 == 0,
            choices: _ => VesselRangeChoices(), format: v => (int)v == 10000 ? L("不限", "Unlimited") : v.ToString());
        AddStationToggle(fields, "station.include-collectors", "包含轨道采集器", "Include orbital collectors", TripZh, TripEn, 3,
            IsInterstellar, true, s => s.includeOrbitCollector, (s, v) => s.includeOrbitCollector = v, signed: true);
        AddStationRaw(fields, "station.warp-distance", "启用曲速距离（AU）", "Warp threshold (AU)", BatchKind.Number, TripZh, TripEn, 4,
            IsInterstellar, _ => 480000, s => RoundInt(s.warpEnableDist), (s, v) => s.warpEnableDist = v,
            v => RoundInt((double)v * 40000d), v => v / 40000d, (_, v) => ValidWarp((double)v));
        AddStationToggle(fields, "station.require-warper", "必须有曲速器", "Require warpers", TripZh, TripEn, 5,
            IsInterstellar, true, s => s.warperNecessary, (s, v) => s.warperNecessary = v, signed: true);
        AddInt("station.drone-load", "无人机起运量（%）", "Minimum drone load (%)", TripZh, TripEn, 6, IsRegular, 10,
            s => s.deliveryDrones, (s, v) => s.deliveryDrones = v, (_, v) => v is >= 1 and <= 100);
        AddInt("station.ship-load", "运输船起运量（%）", "Minimum vessel load (%)", TripZh, TripEn, 7, IsInterstellar, 100,
            s => s.deliveryShips, (s, v) => s.deliveryShips = v, (_, v) => v is >= 1 and <= 100);
        AddStationRaw(fields, "station.piler", "出货堆叠", "Output stacking", BatchKind.Choice, PortZh, PortEn, 8,
            HasPiler, _ => 0, s => s.pilerCount, (s, v) => s.pilerCount = v, v => (int)v, v => v,
            (t, v) => (int)v >= 0 && (int)v <= Math.Max(1, History(t).stationPilerLevel), choices: PilerChoices);
        fields.Add(Field("station.mining-speed", "采矿速度（%）", "Mining speed (%)", BatchKind.Integer, GeneralZh, GeneralEn,
            t => !IsVein(t) ? null : t.IsPrebuild ? ReadStationRaw(t, 9, 10000) / 100 :
                MinerId(t) > 0 ? t.Factory.factorySystem.minerPool[MinerId(t)].speed / 100 : null,
            (t, v, _) => MiningCheck(t, (int)v), (t, v, _) =>
            {
                int speed = (int)v;
                string reason = MiningCheck(t, speed);
                if (reason != null) return reason;
                if (t.IsPrebuild) SetStationRaw(t, 9, speed * 100);
                else t.Factory.factorySystem.minerPool[MinerId(t)].speed = speed * 100;
                return null;
            }));
        AddStationToggle(fields, "station.drone-auto", "自动补充无人机", "Auto-replenish drones", PortZh, PortEn, 10,
            IsRegular, false, s => s.droneAutoReplenish, (s, v) => s.droneAutoReplenish = v);
        AddStationToggle(fields, "station.ship-auto", "自动补充运输船", "Auto-replenish vessels", PortZh, PortEn, 11,
            IsInterstellar, false, s => s.shipAutoReplenish, (s, v) => s.shipAutoReplenish = v);
        fields.Add(Field("station.route-groups", "星际分组", "Interstellar groups", BatchKind.Text, PortZh, PortEn,
            t => IsInterstellar(t) && (t.IsPrebuild || Station(t) != null) ? FormatGroups(GroupMask(t)) : null,
            (t, v, _) => CheckGroup(t, (string)v),
            (t, v, c) =>
            {
                string reason = CheckGroup(t, (string)v);
                if (reason != null) return reason;
                TryParseGroups((string)v, out long selected);
                long mask = GroupMask(t) & ~KnownGroups | selected;
                if (t.IsPrebuild)
                    Merge(t, StationBlock, a =>
                    {
                        EnableStationBlock(t, a);
                        // The original window exposes 30 groups; preserve all other raw bits/words.
                        a[StationBase + 12] = (a[StationBase + 12] & ~(int)KnownGroups) | (int)selected;
                    });
                else { Station(t).remoteGroupMask = mask; RefreshGalaxy(t, c); }
                return null;
            }));
        AddStationRaw(fields, "station.route-priority", "路线优先", "Route priority", BatchKind.Choice, PortZh, PortEn, 14,
            IsInterstellar, _ => (int)ERemoteRoutePriority.Prioritize, s => (int)s.routePriority, (s, v) => s.routePriority = (ERemoteRoutePriority)v,
            v => (int)v, v => v, (_, v) => (int)v is >= 1 and <= 4, choices: _ => RouteChoices(), refreshGalaxy: true);

        void AddInt(string key, string zh, string en, string gZh, string gEn, int offset, Func<BatchTarget, bool> applies,
            int fallback, Func<StationComponent, int> read, Action<StationComponent, int> write, Func<BatchTarget, int, bool> allowed) =>
            AddStationRaw(fields, key, zh, en, BatchKind.Integer, gZh, gEn, offset, applies, _ => fallback, read, write,
                v => (int)v, v => v, (t, v) => allowed(t, (int)v));
    }

    private static void AddStationToggle(List<BatchField> fields, string key, string zh, string en, string gZh, string gEn, int offset,
        Func<BatchTarget, bool> applies, bool fallback, Func<StationComponent, bool> read, Action<StationComponent, bool> write, bool signed = false) =>
        AddStationRaw(fields, key, zh, en, BatchKind.Toggle, gZh, gEn, offset, applies, _ => fallback ? 1 : signed ? -1 : 0,
            s => read(s) ? 1 : signed ? -1 : 0, (s, v) => write(s, v > 0), v => (bool)v ? 1 : signed ? -1 : 0, v => v > 0, (_, _) => true);

    private static void AddStationRaw(List<BatchField> fields, string key, string zh, string en, BatchKind kind, string gZh, string gEn,
        int offset, Func<BatchTarget, bool> applies, Func<BatchTarget, int> fallback, Func<StationComponent, int> read,
        Action<StationComponent, int> write, Func<object, int> encode, Func<int, object> decode, Func<BatchTarget, object, bool> allowed,
        Func<BatchTarget, IReadOnlyList<BatchChoice>> choices = null, Func<object, string> format = null, bool refreshGalaxy = false)
    {
        var field = Field(key, zh, en, kind, gZh, gEn,
            t => !applies(t) ? null : t.IsPrebuild ? decode(ReadStationRaw(t, offset, fallback(t))) : Station(t) is StationComponent s ? decode(read(s)) : null,
            (t, v, _) => Check(t, v), (t, v, c) =>
            {
                string reason = Check(t, v);
                if (reason != null) return reason;
                int raw = encode(v);
                if (t.IsPrebuild) SetStationRaw(t, offset, raw);
                else { write(Station(t), raw); if (refreshGalaxy) RefreshGalaxy(t, c); }
                return null;
            });
        field.Choices = choices;
        field.Format = format;
        if (offset is 10 or 11)
            field.Impact = (_, v, _) => (bool)v ? ReplenishImpact() : null;
        fields.Add(field);

        string Check(BatchTarget t, object v)
        {
            if (!applies(t) || !t.IsPrebuild && Station(t) == null) return Unavailable;
            if (!allowed(t, v)) return Bounds;
            return t.IsPrebuild && !CanEnableStationBlock(t, offset) ? LostPayload : null;
        }
    }

    private static int ReadStationRaw(BatchTarget t, int offset, int fallback)
    {
        if (NativeParam(t, StationBlock, StationBase) <= 0) return fallback;
        int raw = NativeParam(t, StationBlock, StationBase + offset);
        return offset switch
        {
            2 or 4 or 6 or 7 or 9 or 14 => raw > 0 ? raw : fallback,
            3 or 5 => raw is 1 or -1 ? raw : fallback,
            8 => raw >= 0 && raw <= History(t).stationPilerLevel ? raw : fallback,
            10 or 11 => raw > 0 ? 1 : 0,
            _ => raw,
        };
    }

    private static bool CanEnableStationBlock(BatchTarget t, int offset)
    {
        if (!CanMerge(t, StationBlock)) return false;
        if (NativeParam(t, StationBlock, StationBase) > 0) return true;
        if (t.Desc.workEnergyPerTick <= 0 || t.Desc.workEnergyPerTick > int.MaxValue) return false;
        // A positive power word activates the whole native general-parameter section. Never awaken stale settings.
        for (int i = 1; i <= 14; i++)
        {
            if (i == offset || IsVein(t) && i != 8 && i != 9) continue;
            int raw = NativeParam(t, StationBlock, StationBase + i);
            if (raw != 0 && !(i == 1 && raw == -100000000)) return false;
        }
        return true;
    }

    private static void EnableStationBlock(BatchTarget t, int[] a)
    {
        if (a[StationBase] > 0) return;
        a[StationBase] = (int)t.Desc.workEnergyPerTick;
        // Drone range is the only unconditional, non-zero default in this section.
        if (IsRegular(t)) a[StationBase + 1] = -100000000;
    }

    private static void SetStationRaw(BatchTarget t, int offset, int raw) => Merge(t, StationBlock, a =>
    {
        EnableStationBlock(t, a);
        a[StationBase + offset] = raw;
    });

    private static int MinerId(BatchTarget t)
    {
        int id = Station(t)?.minerId ?? 0;
        FactorySystem f = t.Factory.factorySystem;
        return id > 0 && id < f.minerCursor && f.minerPool[id].id == id && f.minerPool[id].entityId == t.Id ? id : 0;
    }

    private static string MiningCheck(BatchTarget t, int v)
    {
        if (!IsVein(t) || !t.IsPrebuild && MinerId(t) == 0) return Unavailable;
        if (v < 100 || v > 300 || v % 10 != 0) return L("采矿速度为 100%–300%，每档 10%", "Mining speed is 100%–300%, in steps of 10%");
        return t.IsPrebuild && !CanEnableStationBlock(t, 9) ? LostPayload : null;
    }

    private static bool ValidWarp(double v) => v == 0.2d || v == 60d || v is >= 0.5d and <= 3d && v * 2d == Math.Floor(v * 2d) ||
        v is >= 4d and <= 12d && v == Math.Floor(v) || v is >= 14d and <= 20d && v / 2d == Math.Floor(v / 2d);

    private static string CheckName(string name)
    {
        if (name.Length > 128 || name != name.Trim()) return L("请输入不超过 128 字的单行名称，去掉首尾空格", "Use a trimmed, single-line name of up to 128 characters");
        foreach (char ch in name) if (char.IsControl(ch)) return L("名称不能包含换行或控制字符", "The name cannot contain newlines or control characters");
        return null;
    }

    private static List<BatchChoice> PilerChoices(BatchTarget t)
    {
        var list = new List<BatchChoice> { new(0, L("随科技", "Use technology level")) };
        for (int i = 1; i <= Math.Clamp(History(t).stationPilerLevel, 1, 16); i++) list.Add(new BatchChoice(i, i.ToString(CultureInfo.InvariantCulture)));
        return list;
    }

    private static List<BatchChoice> VesselRangeChoices()
    {
        var list = new List<BatchChoice> { new(10000, L("不限", "Unlimited")) };
        for (int i = 1; i <= 60; i += i < 20 ? 1 : 2) list.Add(new BatchChoice(i, i.ToString(CultureInfo.InvariantCulture) + " ly"));
        return list;
    }

    private static List<BatchChoice> RouteChoices() => new()
    {
        new(1, L("忽略路线", "Ignore routes")), new(2, L("优先路线", "Prioritize routes")),
        new(3, L("仅走路线", "Routes only")), new(4, L("指定路线", "Designated routes")),
    };

    private static long GroupMask(BatchTarget t)
    {
        if (!t.IsPrebuild) return Station(t).remoteGroupMask;
        if (NativeParam(t, StationBlock, StationBase) <= 0) return 0;
        int low = NativeParam(t, StationBlock, StationBase + 12), high = NativeParam(t, StationBlock, StationBase + 13);
        return DecodeGroupWords(low, high);
    }

    // Vanilla widens a negative lower word with sign extension, and ignores two non-positive words.
    private static long DecodeGroupWords(int low, int high) => low <= 0 && high <= 0 ? 0L :
        low < 0 ? low : (long)(uint)low | ((long)high << 32);

    private static string FormatGroups(long mask)
    {
        var groups = new List<int>();
        for (int i = 0; i < 30; i++) if ((mask & (1L << i)) != 0) groups.Add(i + 1);
        return string.Join(",", groups);
    }

    private static bool TryParseGroups(string text, out long mask)
    {
        mask = 0;
        if (text.Length == 0) return true;
        int previous = 0;
        foreach (string token in text.Split(','))
        {
            if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int i) || i <= previous || i > 30 ||
                token != i.ToString(CultureInfo.InvariantCulture)) return false;
            mask |= 1L << (i - 1);
            previous = i;
        }
        return true;
    }

    private static string CheckGroup(BatchTarget t, string text)
    {
        if (!IsInterstellar(t) || !t.IsPrebuild && Station(t) == null) return Unavailable;
        if (!TryParseGroups(text, out long selected)) return L("请输入 1–30 的递增组号（如 1,3），留空表示不分组", "Enter ascending groups 1–30 (e.g. 1,3); blank means no groups");
        if (!t.IsPrebuild) return null;
        if (!CanEnableStationBlock(t, 12)) return LostPayload;
        long mask = GroupMask(t) & ~KnownGroups | selected;
        int low = NativeParam(t, StationBlock, StationBase + 12) & ~(int)KnownGroups | (int)selected;
        int high = NativeParam(t, StationBlock, StationBase + 13);
        return DecodeGroupWords(low, high) == mask ? null : LostPayload;
    }

    private static void AddCharge(List<BatchField> fields, bool station)
    {
        int block = station ? StationBlock : DispenserBlock, offset = station ? StationBase : 2;
        int step = station ? 50000 : 5000;
        bool Applies(BatchTarget t) => station ? IsRegular(t) : t.Desc.isDispenser;
        int Id(BatchTarget t) => station ? Station(t)?.pcId ?? 0 : Dispenser(t)?.pcId ?? 0;
        long Current(BatchTarget t) => t.IsPrebuild ?
            station ? ReadStationRaw(t, 0, (int)t.Desc.workEnergyPerTick) : NativeParam(t, block, offset, (int)t.Desc.workEnergyPerTick) :
            t.Factory.powerSystem.consumerPool[Id(t)].workEnergyPerTick;
        fields.Add(Field(station ? "station.charge-mw" : "dispenser.charge-mw", "充电功率（MW）", "Charging power (MW)", BatchKind.Number,
            station ? GeneralZh : DispenserZh, station ? GeneralEn : DispenserEn,
            t => Applies(t) && (t.IsPrebuild || HasConsumer(t, Id(t))) ? Current(t) * 0.00006d : null,
            (t, v, _) => Check(t, (double)v), (t, v, _) =>
            {
                string reason = Check(t, (double)v);
                if (reason != null) return reason;
                long energy = (long)Math.Round((double)v / 0.00006d);
                if (!t.IsPrebuild) t.Factory.powerSystem.consumerPool[Id(t)].workEnergyPerTick = energy;
                else if (station) SetStationRaw(t, 0, (int)energy);
                else MergeDispenser(t, a => a[offset] = (int)energy);
                return null;
            }));

        string Check(BatchTarget t, double mw)
        {
            if (!Applies(t) || !t.IsPrebuild && !HasConsumer(t, Id(t))) return Unavailable;
            long standard = t.Desc.workEnergyPerTick;
            long min = standard / 2 / step * step, max = standard * 5 / step * step;
            double energy = mw / 0.00006d;
            if (mw < 0 || Math.Abs(Math.Round(energy) - energy) > 1e-5d || energy > int.MaxValue || station && energy < 1 ||
                (energy < min - 1e-5d || energy > max + 1e-5d) && Math.Abs(energy - standard) > 1e-5d) return Bounds;
            if (t.IsPrebuild && !(station ? CanEnableStationBlock(t, 0) : CanMergeDispenser(t))) return LostPayload;
            return null;
        }
    }

    private static bool HasConsumer(BatchTarget t, int id)
    {
        PowerConsumerComponent[] pool = t.Factory.powerSystem.consumerPool;
        return id > 0 && id < (pool?.Length ?? 0) && pool[id].id == id && pool[id].entityId == t.Id;
    }

    private static string ReplenishImpact() => GameMain.sandboxToolsEnabled ?
        L("只改补充开关；原版沙盒随后会自动填充空余机位", "Only changes the switch; vanilla sandbox will fill free vehicle slots") :
        L("只改自动补充开关，不立即搬运库存", "Only changes auto-replenishment; no immediate inventory transfer");

    private static void RegisterDispenser(List<BatchField> fields)
    {
        AddCharge(fields, station: false);
        const string playerKey = "dispenser.player-mode", storeKey = "dispenser.storage-mode", filterKey = "dispenser.filter", recycleKey = "dispenser.recycle-all";
        Add(playerKey, "与机甲配送", "Mecha delivery", BatchKind.Choice, 0,
            t => (int)PlayerMode(t), (_, v) => v is int n && n >= 0 && n <= 3, _ => new List<BatchChoice>
            {
                new(0, L("关闭", "Off")), new(1, L("回收", "Recycle")), new(2, L("双向", "Both")), new(3, L("供应", "Supply")),
            });
        Add(storeKey, "与仓库配送", "Storage delivery", BatchKind.Choice, 1,
            t => (int)DispenserMode(t), (_, v) => v is int n && n >= 0 && n <= 2,
            _ => new List<BatchChoice> { new(0, L("关闭", "Off")), new(1, L("供应", "Supply")), new(2, L("需求", "Demand")) });
        Add(filterKey, "筛选商品", "Item filter", BatchKind.Item, 2,
            t => FilterItem(RawFilter(t)), (t, v) => ValidItem(t, (int)v));
        Add(recycleKey, "回收全部物品", "Recycle all items", BatchKind.Toggle, 3,
            t => RawFilter(t) < 0, (_, _) => true);

        var auto = Field("dispenser.courier-auto", "自动补充配送机", "Auto-replenish bots", BatchKind.Toggle, DispenserZh, DispenserEn,
            t => !t.Desc.isDispenser ? null : t.IsPrebuild ? NativeParam(t, DispenserBlock, 3) > 0 : Dispenser(t)?.courierAutoReplenish,
            (t, _, _) => CheckAvailability(t), (t, v, _) =>
            {
                string reason = CheckAvailability(t);
                if (reason != null) return reason;
                if (t.IsPrebuild) MergeDispenser(t, a => a[3] = (bool)v ? 1 : 0);
                else Dispenser(t).courierAutoReplenish = (bool)v;
                return null;
            });
        auto.Impact = (_, v, _) => (bool)v ? ReplenishImpact() : null;
        fields.Add(auto);

        void Add(string key, string zh, string en, BatchKind kind, int which, Func<BatchTarget, object> read,
            Func<BatchTarget, object, bool> valid, Func<BatchTarget, IReadOnlyList<BatchChoice>> choices = null)
        {
            var field = Field(key, zh, en, kind, DispenserZh, DispenserEn,
                t => t.Desc.isDispenser && (t.IsPrebuild || Dispenser(t) != null) ? read(t) : null,
                (t, v, c) => Check(t, v, c), (t, v, c) =>
                {
                    string reason = Check(t, v, c);
                    if (reason != null) return reason;
                    int raw = RawFilter(t);
                    if (which == 2) raw = EncodeFilter((int)v, raw < 0);
                    if (which == 3) raw = EncodeFilter(FilterItem(raw), (bool)v);
                    if (t.IsPrebuild)
                    {
                        if (which <= 1) MergeDispenser(t, a => a[which] = (int)v);
                        else
                        {
                            if ((t.Prebuild.parameters?.Length ?? 0) < DispenserBlock) MergeDispenser(t, _ => { });
                            t.Prebuild.filterId = raw;
                        }
                    }
                    else
                    {
                        DispenserComponent d = Dispenser(t);
                        if (which == 0) d.playerMode = (EPlayerDeliveryMode)(int)v;
                        else if (which == 1) d.storageMode = (EStorageDeliveryMode)(int)v;
                        else d.filter = raw;
                        // The keyed setter rematches active couriers. The no-key refresh only rebuilds future pairs.
                        c.OnCommit(("dispenser", t.Factory), () => t.Factory.transport.RefreshDispenserTraffic());
                    }
                    return null;
                });
            field.Order = 50 + which;
            field.Unit = "dispenser.modes";
            field.Choices = choices;
            fields.Add(field);

            string Check(BatchTarget t, object v, BatchContext c)
            {
                string reason = CheckAvailability(t, allowDormantFilter: which == 2);
                if (reason != null) return reason;
                if (!valid(t, v)) return Bounds;
                int player = c.Next(playerKey) is int p ? p : (int)PlayerMode(t);
                int store = c.Next(storeKey) is int s ? s : (int)DispenserMode(t);
                bool recycle = c.Next(recycleKey) is bool r ? r : RawFilter(t) < 0;
                return recycle && (player != (int)EPlayerDeliveryMode.Recycle || store != (int)EStorageDeliveryMode.None) ?
                    L("回收全部仅可在机甲回收、仓库配送关闭时使用", "Recycle all requires mecha recycle mode and storage delivery off") : null;
            }
        }
    }

    private static bool CanMergeDispenser(BatchTarget t, bool allowDormantFilter = false) => CanMerge(t, DispenserBlock) &&
        (allowDormantFilter || (t.Prebuild.parameters?.Length ?? 0) >= DispenserBlock || t.Prebuild.filterId == 0);

    private static string CheckAvailability(BatchTarget t, bool allowDormantFilter = false) => !t.Desc.isDispenser || !t.IsPrebuild && Dispenser(t) == null ? Unavailable :
        t.IsPrebuild && !CanMergeDispenser(t, allowDormantFilter) ? LostPayload : null;

    private static EPlayerDeliveryMode PlayerMode(BatchTarget t) => t.IsPrebuild ?
        (EPlayerDeliveryMode)NativeParam(t, DispenserBlock, 0, (int)EPlayerDeliveryMode.Both) : Dispenser(t).playerMode;
    private static EStorageDeliveryMode DispenserMode(BatchTarget t) => t.IsPrebuild ?
        (EStorageDeliveryMode)NativeParam(t, DispenserBlock, 1) : Dispenser(t).storageMode;
    private static int RawFilter(BatchTarget t) => t.IsPrebuild ?
        (t.Prebuild.parameters?.Length >= DispenserBlock ? t.Prebuild.filterId : 0) : Dispenser(t).filter;
    private static int FilterItem(int raw) => raw is -1 or int.MinValue ? 0 : Math.Abs(raw);
    private static int EncodeFilter(int item, bool recycle) => recycle ? -Math.Max(1, item) : item;

    private static void MergeDispenser(BatchTarget t, Action<int[]> edit)
    {
        bool missing = (t.Prebuild.parameters?.Length ?? 0) < DispenserBlock;
        Merge(t, DispenserBlock, a =>
        {
            if (missing) { a[0] = (int)EPlayerDeliveryMode.Both; a[2] = (int)t.Desc.workEnergyPerTick; }
            edit(a);
        });
    }

    private static void RefreshLocal(BatchTarget t, BatchContext c) =>
        c.OnCommit(("station-local", t.Factory), () => t.Factory.transport.RefreshStationTraffic());
    private static void RefreshGalaxy(BatchTarget t, BatchContext c) =>
        c.OnCommit(("station-galaxy", t.Factory.gameData), () => t.Factory.gameData.galacticTransport.RefreshTraffic());

    private struct FlightState
    {
        internal bool HasOrders => Count > 0;
        internal bool Receiving;
        internal int Count;
        internal ulong Signature;

        internal void Add(bool receiving, int origin, int destination, int worker, int direction, int cargo, int inc, int own, int peer)
        {
            Count++;
            Receiving |= receiving;
            unchecked
            {
                ulong hash = Signature == 0 ? 14695981039346656037ul : Signature;
                hash = Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(hash, origin), destination), worker), direction), cargo), inc), own), peer);
                Signature = hash;
            }
        }

        internal FlightState Combine(FlightState other) => new()
        {
            Count = Count + other.Count, Receiving = Receiving || other.Receiving,
            Signature = unchecked(Signature * 1099511628211ul ^ other.Signature),
        };

        private static ulong Mix(ulong hash, int value) => unchecked((hash ^ (uint)value) * 1099511628211ul);
    }

    // One index per read-only planning/commit pass. Keyed refreshes can rewrite native orders, so adapters use
    // unkeyed refreshes and flush only after all units. Running jobs are never edited here.
    private static readonly ConditionalWeakTable<BatchInventory, FlightIndex> FlightIndexes = new();

    private static FlightState Flights(BatchTarget t, StationComponent s, int item, BatchContext c) => s == null || item <= 0 ? default :
        (c.Inventory == null ? new FlightIndex(t.Factory) : FlightIndexes.GetValue(c.Inventory, _ => new FlightIndex(t.Factory))).For(s, item);

    private sealed class FlightIndex
    {
        private readonly Dictionary<(bool remote, int station, int item), FlightState> _flight = new();

        internal FlightIndex(PlanetFactory factory)
        {
            PlanetTransport local = factory.transport;
            for (int id = 1; id < Math.Min(local.stationCursor, local.stationPool?.Length ?? 0); id++)
            {
                StationComponent s = local.stationPool[id];
                if (s == null || s.id != id) continue;
                int count = Math.Min(s.workDroneCount, Math.Min(s.workDroneDatas?.Length ?? 0, s.workDroneOrders?.Length ?? 0));
                for (int j = 0; j < count; j++)
                {
                    ref DroneData data = ref s.workDroneDatas[j];
                    ref LocalLogisticOrder order = ref s.workDroneOrders[j];
                    Add(false, id, data.endId, order.otherStationId, j, Math.Sign(data.direction), data.itemId,
                        order.itemId, data.itemCount, data.inc, order.thisOrdered, order.otherOrdered);
                }
            }
            GalacticTransport galaxy = factory.gameData.galacticTransport;
            if (galaxy == null) return;
            for (int id = 1; id < Math.Min(galaxy.stationCursor, galaxy.stationPool?.Length ?? 0); id++)
            {
                StationComponent s = galaxy.stationPool[id];
                if (s == null || s.gid != id) continue;
                int count = Math.Min(s.workShipCount, Math.Min(s.workShipDatas?.Length ?? 0, s.workShipOrders?.Length ?? 0));
                for (int j = 0; j < count; j++)
                {
                    ref ShipData data = ref s.workShipDatas[j];
                    ref RemoteLogisticOrder order = ref s.workShipOrders[j];
                    Add(true, id, data.otherGId, order.otherStationGId, j, Math.Sign(data.direction), data.itemId,
                        order.itemId, data.itemCount, data.inc, order.thisOrdered, order.otherOrdered);
                }
            }
        }

        private void Add(bool remote, int from, int to, int orderTo, int worker, int direction, int item, int orderItem, int count, int inc, int own, int peer)
        {
            if (count <= 0 && !(direction > 0 && (to > 0 || orderTo > 0)) && own == 0 && peer == 0) return;
            if (item <= 0) item = orderItem;
            if (item <= 0) return;
            // Loaded flights must retain a receiving slot at the origin too: a removed destination or
            // changed demand may turn a loaded outbound flight around. An empty outbound fetch likewise
            // needs a receiver at its origin once it collects cargo. No native flight is rewritten here.
            AddEnd(from, item, count > 0 || direction > 0 && to > 0);
            if (to > 0 && direction > 0) AddEnd(to, item, count > 0);
            if (orderTo > 0 && (orderTo != to || direction <= 0) && (own != 0 || peer != 0)) AddEnd(orderTo, orderItem, false);
            if (orderItem > 0 && orderItem != item && (own != 0 || peer != 0)) AddEnd(from, orderItem, false);

            void AddEnd(int id, int proto, bool receives)
            {
                if (id <= 0 || proto <= 0) return;
                var key = (remote, id, proto);
                _flight.TryGetValue(key, out FlightState state);
                state.Add(receives, from, to, worker, direction, count, inc, own, peer);
                _flight[key] = state;
            }
        }

        internal FlightState For(StationComponent s, int item)
        {
            _flight.TryGetValue((false, s.id, item), out FlightState local);
            _flight.TryGetValue((true, s.gid, item), out FlightState remote);
            return local.Combine(remote);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using BlueprintPlus.UI;
using UnityEngine;

namespace BlueprintPlus.BatchSettings;

internal static class UtilityFields
{
    private const string BeltIconKey = "belt.icon";
    private const string BeltNumberKey = "belt.number";
    private const string SplitterOutKey = "splitter.output";
    private const string SplitterFilterKey = "splitter.filter";
    private const string MonitorPeriodKey = "monitor.period";
    private const string MonitorTargetKey = "monitor.target";
    private const string MonitorFilterKey = "monitor.filter";
    private const string MonitorSpawnKey = "monitor.spawn";
    private const string SpeakerToneKey = "monitor.tone";
    private const string SpeakerPitchKey = "monitor.pitch";
    private const string SpeakerRepeatKey = "monitor.repeat";
    private const string SpeakerNearKey = "monitor.falloffNear";
    private const string SpeakerFarKey = "monitor.falloffFar";
    private const string MarkerIconKey = "marker.icon";
    private const string MarkerWordKey = "marker.word";
    private const int MonitorSize = 128;
    private const int MarkerSize = 2048;
    private const int MarkerColorLength = 47;
    private const int MarkerColorStart = 48;

    private static readonly (BatchCategory Category, string Zh, string En)
        StorageGroup = (BatchCategory.Transport, "储物仓", "Storage"),
        StorageFilterGroup = (BatchCategory.Transport, "储物仓格筛选", "Storage slot filters"),
        TankGroup = (BatchCategory.Transport, "储液罐", "Tank"),
        InserterGroup = (BatchCategory.Transport, "分拣器", "Sorter"),
        SplitterGroup = (BatchCategory.Transport, "四向分流器", "Splitter"),
        BeltGroup = (BatchCategory.Transport, "传送带手工标记", "Manual belt labels"),
        GammaGroup = (BatchCategory.Energy, "射线接收站", "Ray receiver"),
        ExchangerGroup = (BatchCategory.Energy, "能量枢纽", "Energy exchanger"),
        EjectorGroup = (BatchCategory.Energy, "电磁轨道弹射器", "Rail ejector"),
        SiloGroup = (BatchCategory.Energy, "垂直发射井", "Launch silo"),
        StarGroup = (BatchCategory.Energy, "人造恒星", "Artificial star"),
        MonitorGroup = (BatchCategory.Monitoring, "流速监测器", "Traffic monitor"),
        SpeakerGroup = (BatchCategory.Monitoring, "监测声音", "Monitor audio"),
        MarkerGroup = (BatchCategory.Monitoring, "标记显示", "Marker display"),
        MarkerTextGroup = (BatchCategory.Monitoring, "标记文本", "Marker text");

    internal static void Register(List<BatchField> fields)
    {
        RegisterTransport(fields);
        RegisterEnergy(fields);
        RegisterMonitoring(fields);
        RegisterMarkers(fields);
    }

    // All indices below refer to the 29659 native completion reader in BuildingParameters.
    // Keep the whole carrier (including unknown indices) and never use its full-setting paste path.
    private static void Field<T>(List<BatchField> fields, (BatchCategory Category, string Zh, string En) group,
        string key, string zh, string en, BatchKind kind, Func<BatchTarget, bool> applies, Func<BatchTarget, T> read,
        Action<BatchTarget, T, BatchContext> write, Func<BatchTarget, T, BatchContext, string> check = null,
        int order = 0, string unit = null, bool sandbox = false,
        Func<BatchTarget, IReadOnlyList<BatchChoice>> choices = null, Func<BatchTarget, T, BatchContext, string> impact = null,
        Func<object, string> format = null, bool carrier = true, string[] related = null,
        Func<BatchTarget, T, BatchContext, string> evidence = null)
    {
        string Check(BatchTarget t, object value, BatchContext context)
        {
            if (!applies(t) || !(value is T typed)) return L("此目标或值不适用", "Not valid for this target");
            if (sandbox && !GameMain.sandboxToolsEnabled) return L("未开启原版沙盒工具", "Native sandbox tools are disabled");
            return (carrier && t.IsPrebuild ? CheckCarrier(t) : null) ?? check?.Invoke(t, typed, context);
        }
        fields.Add(new BatchField(key, group.Category, zh, en, kind, t => applies(t) ? (object)read(t) : null, Check,
            (t, v, c) =>
            {
                string reason = Check(t, v, c);
                if (reason == null) write(t, (T)v, c);
                return reason;
            })
        {
            GroupZh = group.Zh, GroupEn = group.En, Order = order, Unit = unit, Sandbox = sandbox,
            Choices = choices, Impact = impact == null ? null : (t, v, c) => impact(t, (T)v, c), Format = format, Related = related,
            Evidence = evidence == null ? null : (t, v, c) => evidence(t, (T)v, c),
        });
    }

    private static string L(string zh, string en) => Loc.L(zh, en);
    private static BatchChoice Pick(int value, string zh, string en) => new BatchChoice(value, L(zh, en));
    private static bool InPool<T>(T[] pool, int id) => id > 0 && id < (pool?.Length ?? 0);
    private static string Range(bool allowed, string zh, string en) => allowed ? null : L(zh, en);
    private static T Next<T>(BatchContext c, string key, T current) => c?.Next(key) is T requested ? requested : current;

    // Array length determines which completion branches run, while paramCount determines serialization.
    // A nonzero, unrecorded tail would represent different settings before/after loading. Don't activate it.
    private static string CheckCarrier(BatchTarget t)
    {
        ref var p = ref t.Prebuild;
        int length = p.parameters?.Length ?? 0;
        if (p.paramCount < 0 || p.paramCount > length || length > 65536)
            return L("预建参数长度异常", "Invalid prebuild parameter length");
        for (int i = p.paramCount; i < length; i++)
            if (p.parameters[i] != 0) return L("预建有未登记的参数", "Prebuild has unrecorded parameters");
        return null;
    }

    private static int ReadParam(BatchTarget t, int index, int fallback = 0)
    {
        var p = t.Prebuild.parameters;
        return p != null && index >= 0 && index < p.Length ? p[index] : fallback;
    }

    private static void EditParams(BatchTarget t, int minimum, Action<int[]> edit, Action<int[]> initialize = null)
    {
        ref var p = ref t.Prebuild;
        int oldLength = p.parameters?.Length ?? 0;
        var result = new int[Math.Max(minimum, oldLength)];
        if (oldLength < minimum) initialize?.Invoke(result);
        if (oldLength > 0) Array.Copy(p.parameters, result, oldLength);
        edit(result);
        p.parameters = result;
        p.paramCount = Math.Max(p.paramCount, minimum);
    }

    private static string CheckItem(BatchTarget _, int value, BatchContext __) => Range(
        value == 0 || (value > 0 && value < ItemProto.kMaxProtoId && value != 1099 && LDB.items.Select(value) != null),
        "无效货物编号", "Invalid cargo item ID");

    private static string CheckSignal(BatchTarget _, int value, BatchContext __) => Range(
        value == 0 || (value > 0 && value != 1099 && LDB.signals.IconSprite(value) != null), "无效信号图标", "Invalid signal icon");

    private static void RegisterTransport(List<BatchField> fields)
    {
        Field(fields, StorageGroup, "storage.bans", "禁用格数", "Disabled slots", BatchKind.Integer, HasStorage,
            t => t.IsPrebuild ? ReadParam(t, 0) : Storage(t).bans,
            (t, v, _) =>
            {
                if (t.IsPrebuild) EditParams(t, 1, p => p[0] = v);
                else { Storage(t).SetBans(v); Storage(t).NotifyStorageChange(); }
            }, (t, v, _) => Range(v >= 0 && v <= StorageSize(t), "超出储物仓格数", "Exceeds the storage size"));

        // Vanilla's storage parameter segment has 100 reserved slots from index 10.
        for (int i = 0; i < 100; i++)
        {
            int slot = i;
            Field(fields, StorageFilterGroup, "storage.filter." + (i + 1), $"第 {i + 1} 格", $"Slot {i + 1}",
                BatchKind.Item, t => HasStorage(t) && slot < StorageSize(t), t => ReadStorageFilter(t, slot),
                (t, v, _) => WriteStorageFilter(t, slot, v), (t, v, c) => CheckStorageFilter(t, slot, v, c), order: i);
        }

        Field(fields, TankGroup, "tank.output", "允许输出", "Allow output", BatchKind.Toggle, HasTank,
            t => t.IsPrebuild ? ReadTankSwitch(t, 0) : Tank(t).outputSwitch,
            (t, v, _) =>
            {
                if (t.IsPrebuild) EditParams(t, 2, p => p[0] = v ? 1 : -1);
                else if (v) Tank(t).SetOutputSwitchOpen(); else Tank(t).SetOutputSwitchClose();
            });
        Field(fields, TankGroup, "tank.input", "允许输入", "Allow input", BatchKind.Toggle, HasTank,
            t => t.IsPrebuild ? ReadTankSwitch(t, 1) : Tank(t).inputSwitch,
            (t, v, _) =>
            {
                if (t.IsPrebuild) EditParams(t, 2, p => p[1] = v ? 1 : -1);
                else if (v) Tank(t).SetInputSwitchOpen(); else Tank(t).SetInputSwitchClose();
            }, (t, _, _) => Range(!t.IsPrebuild || (t.Prebuild.parameters?.Length ?? 0) != 1 || ReadParam(t, 0) != -1,
                "扩展预建会同时启用旧的输出禁用参数", "Expanding this prebuild would also activate a dormant output restriction"));

        Field(fields, InserterGroup, "inserter.filter", "货物筛选", "Item filter", BatchKind.Item, HasInserter,
            t => t.IsPrebuild ? t.Prebuild.filterId : t.Factory.factorySystem.inserterPool[t.Entity.inserterId].filter,
            (t, v, _) =>
            {
                if (t.IsPrebuild) t.Prebuild.filterId = v;
                else
                {
                    t.Factory.factorySystem.inserterPool[t.Entity.inserterId].filter = v;
                    ref var sign = ref t.Factory.entitySignPool[t.Id];
                    sign.iconId0 = (uint)v;
                    sign.iconType = v > 0 ? 1u : 0u;
                }
            }, CheckItem, carrier: false);

        Field(fields, SplitterGroup, "splitter.input", "输入优先口", "Priority input", BatchKind.Choice, HasSplitter,
            t => ReadSplitterPort(t, false), (t, v, _) => WriteSplitterPort(t, false, v),
            (t, v, c) => CheckSplitterPort(t, false, v, c), choices: SplitterChoices, evidence: (t, _, _) => SplitterTopology(t));
        Field(fields, SplitterGroup, SplitterOutKey, "输出优先口", "Priority output", BatchKind.Choice, HasSplitter,
            t => ReadSplitterPort(t, true), (t, v, _) => WriteSplitterPort(t, true, v),
            (t, v, c) => CheckSplitterPort(t, true, v, c), order: 1, unit: "splitter-output", choices: SplitterChoices,
            related: new[] { SplitterFilterKey }, evidence: (t, _, _) => SplitterTopology(t));
        Field(fields, SplitterGroup, SplitterFilterKey, "输出优先口货筛", "Priority output filter", BatchKind.Item, HasSplitter,
            ReadSplitterFilter, (t, v, _) =>
            {
                if (t.IsPrebuild)
                {
                    EditParams(t, 6, p => p[5] = 0);
                    t.Prebuild.filterId = v;
                }
                else if (SplitterConnection(t, ReadSplitterPort(t, true) - 1, true) == SplitterPortKind.Pending)
                    Splitter(t).outFilterPreset = v;
                else Splitter(t).outFilter = v;
            }, CheckSplitterFilter, order: 2, unit: "splitter-output", evidence: (t, _, _) => SplitterTopology(t));

        Field(fields, BeltGroup, BeltIconKey, "信号图标", "Signal icon", BatchKind.Signal, HasBelt,
            ReadBeltIcon, (t, v, _) =>
            {
                if (t.IsPrebuild) EditParams(t, 2, p => { p[0] = v; if (v == 0) p[1] = 0; });
                else t.Factory.cargoTraffic.SetBeltSignalIcon(t.Id, v);
            }, (t, v, c) => CheckSignal(t, v, c) ?? CheckManualBelt(t) ?? Range(v != 0 || Next(c, BeltNumberKey, ReadBeltNumber(t)) == 0,
                "移除图标时须同时将数字设为 0", "Set the number to 0 when clearing its icon"),
            unit: "belt-label", related: new[] { BeltNumberKey });
        Field(fields, BeltGroup, BeltNumberKey, "显示数字", "Label number", BatchKind.Number, HasBelt,
            ReadBeltNumber, (t, v, _) =>
            {
                if (t.IsPrebuild) EditParams(t, 2, p => p[1] = (int)v);
                else t.Factory.cargoTraffic.SetBeltSignalNumber(t.Id, (float)v);
            }, CheckBeltNumber, order: 1, unit: "belt-label");
    }

    private static StorageComponent Storage(BatchTarget t)
    {
        var pool = t.Factory.factoryStorage?.storagePool;
        int id = t.Entity.storageId;
        if (t.Entity.battleBaseId != 0 || !InPool(pool, id)) return null;
        var storage = pool[id];
        return storage?.id == id && storage.entityId == t.Id && storage.size > 0 && storage.grids?.Length >= storage.size &&
            (storage.type == EStorageType.Default || storage.type == EStorageType.Filtered)
            ? storage : null;
    }

    private static bool HasStorage(BatchTarget t) => t.IsPrebuild
        ? t.Desc.isStorage && !t.Desc.isBattleBase && StorageSize(t) > 0 : Storage(t) != null;
    private static int StorageSize(BatchTarget t) => t.IsPrebuild ? t.Desc.storageCol * t.Desc.storageRow : Storage(t)?.size ?? 0;
    private static int ReadStorageFilter(BatchTarget t, int slot) => t.IsPrebuild
        ? (ReadParam(t, 1) == 0 ? 0 : ReadParam(t, 10 + slot)) : Storage(t).grids[slot].filter;

    private static string CheckStorageFilter(BatchTarget t, int slot, int value, BatchContext c)
    {
        string reason = CheckItem(t, value, c);
        if (reason != null) return reason;
        int[] stacks = StorageComponent.itemStackCount;
        if (value > 0 && (stacks == null || value >= stacks.Length || stacks[value] <= 0))
            return L("货物不能用作储物仓筛选", "Item cannot be used as a storage filter");
        if (t.IsPrebuild && value > 0 && ReadParam(t, 1) == 0)
        {
            for (int i = 0; i < StorageSize(t); i++)
                if (i != slot && ReadParam(t, 10 + i) != 0)
                    return L("启用筛选会激活其他未选格的旧参数", "Enabling filters would activate an unselected slot's dormant setting");
        }
        if (!t.IsPrebuild && value > 0)
        {
            var grid = Storage(t).grids[slot];
            if (grid.count != 0 && (grid.itemId != value || grid.count > stacks[value]))
                return L("该格已有不兼容的货物", "The slot holds incompatible cargo");
        }
        return null;
    }

    private static void WriteStorageFilter(BatchTarget t, int slot, int value)
    {
        if (t.IsPrebuild)
        {
            int size = StorageSize(t);
            EditParams(t, 110, p =>
            {
                p[10 + slot] = value;
                if (value > 0 && p[1] == 0) p[1] = 9; // BuildingParameters' filtered-storage wire mode.
                if (value != 0 || p[1] == 0) return;
                for (int i = 10; i < Math.Min(p.Length, 10 + size); i++)
                    if (p[i] != 0) return;
                p[1] = 0;
            });
            return;
        }
        var storage = Storage(t);
        if (value > 0) storage.type = EStorageType.Filtered;
        storage.SetFilter(slot, value);
        if (value == 0)
        {
            bool any = false;
            for (int i = 0; i < storage.size; i++) any |= storage.grids[i].filter != 0;
            if (!any) storage.type = EStorageType.Default;
        }
        storage.NotifyStorageChange();
    }

    private static ref TankComponent Tank(BatchTarget t) => ref t.Factory.factoryStorage.tankPool[t.Entity.tankId];
    private static bool HasTank(BatchTarget t) => t.IsPrebuild ? t.Desc.isTank :
        InPool(t.Factory.factoryStorage?.tankPool, t.Entity.tankId) && Tank(t).id == t.Entity.tankId && Tank(t).entityId == t.Id;
    private static bool ReadTankSwitch(BatchTarget t, int index) => (t.Prebuild.parameters?.Length ?? 0) < 2 || ReadParam(t, index) != -1;

    private static bool HasInserter(BatchTarget t)
    {
        if (t.IsPrebuild) return t.Desc.isInserter;
        var pool = t.Factory.factorySystem?.inserterPool;
        int id = t.Entity.inserterId;
        return InPool(pool, id) && pool[id].id == id && pool[id].entityId == t.Id && InPool(t.Factory.entitySignPool, t.Id);
    }

    private static ref SplitterComponent Splitter(BatchTarget t) => ref t.Factory.cargoTraffic.splitterPool[t.Entity.splitterId];
    private static bool HasSplitter(BatchTarget t) => t.IsPrebuild ? t.Desc.isSplitter :
        InPool(t.Factory.cargoTraffic?.splitterPool, t.Entity.splitterId) && Splitter(t).id == t.Entity.splitterId && Splitter(t).entityId == t.Id;

    private static IReadOnlyList<BatchChoice> SplitterChoices(BatchTarget _) => new[]
    {
        Pick(0, "无优先口", "No priority"), Pick(1, "A 口", "Port A"), Pick(2, "B 口", "Port B"),
        Pick(3, "C 口", "Port C"), Pick(4, "D 口", "Port D"),
    };

    private enum SplitterPortKind { Missing, Pending, Live }

    private static SplitterPortKind SplitterConnection(BatchTarget t, int slot, bool output)
    {
        if (slot < 0 || slot >= 4) return SplitterPortKind.Missing;
        t.Factory.ReadObjectConn(t.Id, slot, out bool isOutput, out int other, out int otherSlot);
        if (other == 0 || other == int.MinValue || isOutput != output || otherSlot < 0 || otherSlot >= 16) return SplitterPortKind.Missing;
        if (other > 0)
        {
            var entities = t.Factory.entityPool;
            if (!InPool(entities, other) || entities[other].id != other || entities[other].beltId <= 0) return SplitterPortKind.Missing;
            t.Factory.ReadObjectConn(other, otherSlot, out bool backOutput, out int back, out int backSlot);
            if (back != t.Id || backSlot != slot || backOutput == output) return SplitterPortKind.Missing;
            if (t.IsPrebuild) return SplitterPortKind.Pending;
            ref var s = ref Splitter(t);
            int belt = s.GetSlotBelt(slot);
            bool matches = belt > 0 && belt == entities[other].beltId && (output
                ? belt == s.output0 || belt == s.output1 || belt == s.output2 || belt == s.output3
                : belt == s.input0 || belt == s.input1 || belt == s.input2 || belt == s.input3);
            return matches ? SplitterPortKind.Live : SplitterPortKind.Missing;
        }
        var prebuilds = t.Factory.prebuildPool;
        if (!InPool(prebuilds, -other) || prebuilds[-other].id != -other || prebuilds[-other].isDestroyed ||
            LDB.models.Select(prebuilds[-other].modelIndex)?.prefabDesc?.isBelt != true || (!t.IsPrebuild && Splitter(t).GetSlotBelt(slot) != 0))
            return SplitterPortKind.Missing;
        t.Factory.ReadObjectConn(other, otherSlot, out bool pOutput, out int pBack, out int pSlot);
        return pBack == t.Id && pSlot == slot && pOutput != output ? SplitterPortKind.Pending : SplitterPortKind.Missing;
    }

    private static int ReadSplitterPort(BatchTarget t, bool output)
    {
        if (t.IsPrebuild)
        {
            int length = t.Prebuild.parameters?.Length ?? 0;
            int presets = length >= 6 ? ReadParam(t, 4) : 0;
            for (int slot = 3; slot >= 0; slot--)
                if (((length >= 4 && ReadParam(t, slot) == 1) || (presets & (1 << slot)) != 0) &&
                    SplitterConnection(t, slot, output) != SplitterPortKind.Missing)
                    return slot + 1;
            return 0;
        }
        int mask = Splitter(t).prioritySlotPresets;
        // A splitter can complete before a linked belt. The native pending preset still carries the setting.
        for (int slot = 3; slot >= 0; slot--)
            if ((mask & (1 << slot)) != 0 && SplitterConnection(t, slot, output) == SplitterPortKind.Pending) return slot + 1;
        return ReadActiveSplitterPort(t, output);
    }

    private static int ReadActiveSplitterPort(BatchTarget t, bool output)
    {
        ref var s = ref Splitter(t);
        int belt = output ? (s.outPriority ? s.output0 : 0) : (s.inPriority ? s.input0 : 0);
        if (belt > 0)
            for (int slot = 0; slot < 4; slot++)
                if (s.GetSlotBelt(slot) == belt) return slot + 1;
        return 0;
    }

    private static int ReadSplitterFilter(BatchTarget t) => t.IsPrebuild
        ? t.Prebuild.filterId != 0 ? t.Prebuild.filterId : (t.Prebuild.parameters?.Length ?? 0) >= 6 ? ReadParam(t, 5) : 0
        : SplitterConnection(t, ReadSplitterPort(t, true) - 1, true) == SplitterPortKind.Pending ? Splitter(t).outFilterPreset : Splitter(t).outFilter;

    private static string SplitterTopology(BatchTarget t)
    {
        var parts = new string[4];
        for (int slot = 0; slot < parts.Length; slot++)
        {
            t.Factory.ReadObjectConn(t.Id, slot, out bool output, out int other, out int otherSlot);
            parts[slot] = $"{other}:{otherSlot}:{output}";
        }
        return string.Join(";", parts);
    }

    private static string CheckSplitterCarrier(BatchTarget t)
    {
        if (!t.IsPrebuild) return null;
        int length = t.Prebuild.parameters?.Length ?? 0;
        if (length < 4)
            for (int slot = 0; slot < length; slot++)
                if (ReadParam(t, slot) == 1) return L("扩展预建会激活其他旧优先口", "Expanding this prebuild would enable another dormant priority");
        return length == 5 && ReadParam(t, 4) != 0 ? L("分流器优先参数不完整", "Incomplete splitter priority preset") : null;
    }

    private static string CheckSplitterFilter(BatchTarget t, int value, BatchContext c) => CheckItem(t, value, c) ?? CheckSplitterCarrier(t) ??
        Range(value == 0 || Next(c, SplitterOutKey, ReadSplitterPort(t, true)) != 0,
            "请先指定输出优先口", "A priority output is required");

    private static string CheckSplitterPort(BatchTarget t, bool output, int value, BatchContext c)
    {
        string reason = CheckSplitterCarrier(t);
        if (reason != null) return reason;
        if (value < 0 || value > 4 || (value > 0 && SplitterConnection(t, value - 1, output) == SplitterPortKind.Missing))
            return L("该口未接对应方向的传送带", "The port has no matching belt direction");
        if (output && value == 0 && Next(c, SplitterFilterKey, ReadSplitterFilter(t)) != 0)
            return L("取消输出优先时须同时清除货筛", "Clear the item filter when removing priority output");
        return null;
    }

    private static void WriteSplitterPort(BatchTarget t, bool output, int value)
    {
        if (t.IsPrebuild)
        {
            EditParams(t, 6, p =>
            {
                for (int slot = 0; slot < 4; slot++)
                {
                    if (SplitterConnection(t, slot, output) == SplitterPortKind.Missing) continue;
                    p[4] &= ~(1 << slot);
                    if (slot + 1 == value) p[slot] = 1;
                    else if (p[slot] == 1) p[slot] = 0;
                }
            });
            return;
        }
        int previous = ReadSplitterPort(t, output);
        if (previous == value) return;
        ref var s = ref Splitter(t);
        int preset = s.outFilterPreset;
        int filter = output ? ReadSplitterFilter(t) : preset;
        int active = ReadActiveSplitterPort(t, output);
        SplitterPortKind kind = SplitterConnection(t, value - 1, output);
        for (int slot = 0; slot < 4; slot++)
            if (slot + 1 != value && (s.prioritySlotPresets & (1 << slot)) != 0 && SplitterConnection(t, slot, output) == SplitterPortKind.Pending)
                s.prioritySlotPresets &= (byte)~(1 << slot);
        // SetPriority reorders scheduling lists, not the four physical connections.
        if (active > 0 && kind != SplitterPortKind.Live) s.SetPriority(active - 1, false, 0);
        if (value > 0) s.SetPriority(value - 1, true, filter);
        s.outFilterPreset = kind == SplitterPortKind.Pending && output ? filter : preset;
    }

    private static bool HasBelt(BatchTarget t)
    {
        if (t.IsPrebuild) return t.Desc.isBelt;
        var pool = t.Factory.cargoTraffic?.beltPool;
        int id = t.Entity.beltId;
        return InPool(pool, id) && pool[id].id == id && pool[id].entityId == t.Id && InPool(t.Factory.entitySignPool, t.Id);
    }

    private static int ReadBeltIcon(BatchTarget t) => t.IsPrebuild ? ReadParam(t, 0) :
        t.Factory.entitySignPool[t.Id].iconType == 4 ? (int)t.Factory.entitySignPool[t.Id].iconId0 : 0;

    private static double ReadBeltNumber(BatchTarget t) => ReadBeltIcon(t) == 0 ? 0d :
        t.IsPrebuild ? ReadParam(t, 1) : HumanFloat(t.Factory.entitySignPool[t.Id].count0);

    private static double HumanFloat(float value) => double.Parse(value.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string CheckManualBelt(BatchTarget t) => t.IsPrebuild ? null : Range(
        t.Factory.entitySignPool[t.Id].iconType == 0 || t.Factory.entitySignPool[t.Id].iconType == 4,
        "该传送带显示的是非手工标记", "The belt is displaying a non-manual icon");

    private static string CheckBeltNumber(BatchTarget t, double value, BatchContext c)
    {
        string reason = CheckManualBelt(t);
        if (reason != null) return reason;
        if (float.IsNaN((float)value) || float.IsInfinity((float)value)) return L("数字超出范围", "Number is out of range");
        if (t.IsPrebuild && (value < int.MinValue || value > int.MaxValue || Math.Truncate(value) != value || (double)(float)value != value))
            return L("预建数字必须是完工后可无损显示的整数", "Prebuild labels need an integer that survives completion exactly");
        if (!t.IsPrebuild && !BatchField.Equal(value, HumanFloat((float)value)))
            return L("数字超出原版显示精度", "Number exceeds the native display precision");
        return Range(value == 0 || Next(c, BeltIconKey, ReadBeltIcon(t)) > 0,
            "请先设置传送带信号图标", "A belt signal icon is required");
    }

    private static void RegisterEnergy(List<BatchField> fields)
    {
        // Values are native product IDs (0 = power), so the same readback works across completion.
        Field(fields, GammaGroup, "gamma.mode", "接收模式", "Receiver mode", BatchKind.Choice, HasGamma,
            t => t.IsPrebuild ? ReadParam(t, 0) : Generator(t).productId,
            (t, v, _) => { if (t.IsPrebuild) EditParams(t, 1, p => p[0] = v); else Generator(t).productId = v; },
            CheckGammaMode, choices: t => new[] { Pick(0, "发电", "Power generation"),
                new BatchChoice(t.Desc.powerProductId, L("光子生成", "Photon generation"), LDB.items.Select(t.Desc.powerProductId)?.iconSprite) });

        Field(fields, ExchangerGroup, "exchanger.mode", "能量模式", "Energy mode", BatchKind.Choice, HasExchanger,
            t => t.IsPrebuild ? ReadParam(t, 0) : Mathf.RoundToInt(Exchanger(t).targetState),
            (t, v, _) => { if (t.IsPrebuild) EditParams(t, 1, p => p[0] = v); else Exchanger(t).targetState = v; },
            (_, v, _) => Range(v >= -1 && v <= 1, "无效能量模式", "Invalid energy mode"),
            choices: _ => new[] { Pick(-1, "放电", "Discharge"), Pick(0, "待机", "Standby"), Pick(1, "充电", "Charge") });

        Field(fields, EjectorGroup, "ejector.orbit", "弹射轨道", "Sail orbit", BatchKind.Choice, HasEjector,
            t => t.IsPrebuild ? ReadParam(t, 0) : Ejector(t).orbitId,
            (t, v, _) => { if (t.IsPrebuild) EditParams(t, 1, p => p[0] = v); else Ejector(t).SetOrbit(v); },
            (t, v, _) => Range(v == 0 || OrbitEnabled(t.Factory.dysonSphere?.swarm, v), "轨道未启用或不存在", "Orbit is unavailable or disabled"),
            choices: OrbitChoices, impact: (t, _, _) => !t.IsPrebuild && Ejector(t).direction == 1
                ? L("原版换轨会中断本轮充能", "Native orbit switching interrupts the current charge") : null);
        Field(fields, EjectorGroup, "ejector.autoOrbit", "自动换轨", "Automatic orbit", BatchKind.Toggle, HasEjector,
            t => t.IsPrebuild ? ReadParam(t, 2) == 1 : Ejector(t).autoOrbit,
            (t, v, _) => { if (t.IsPrebuild) EditParams(t, 3, p => p[2] = v ? 1 : 0); else Ejector(t).autoOrbit = v; });
        Field(fields, EjectorGroup, "ejector.boost", "弹射加速", "Ejector boost", BatchKind.Toggle, HasEjector,
            t => t.IsPrebuild ? ReadParam(t, 1) > 0 : Ejector(t).boost,
            (t, v, _) => { if (t.IsPrebuild) EditParams(t, 2, p => p[1] = v ? 1 : 0); else Ejector(t).SetBoost(v); }, sandbox: true);
        Field(fields, SiloGroup, "silo.boost", "发射加速", "Launch boost", BatchKind.Toggle, HasSilo,
            t => t.IsPrebuild ? ReadParam(t, 0) == 1 : Silo(t).boost,
            (t, v, _) => { if (t.IsPrebuild) EditParams(t, 1, p => p[0] = v ? 1 : 0); else Silo(t).SetBoost(v); }, sandbox: true);
        Field(fields, StarGroup, "star.boost", "发电加速", "Generation boost", BatchKind.Toggle, HasStar,
            t => t.IsPrebuild ? ReadParam(t, 0) == 1 : Generator(t).boost,
            (t, v, _) => { if (t.IsPrebuild) EditParams(t, 1, p => p[0] = v ? 1 : 0); else Generator(t).SetBoost(v); }, sandbox: true);
    }

    private static ref PowerGeneratorComponent Generator(BatchTarget t) => ref t.Factory.powerSystem.genPool[t.Entity.powerGenId];
    private static bool HasGenerator(BatchTarget t) =>
        InPool(t.Factory.powerSystem?.genPool, t.Entity.powerGenId) && Generator(t).id == t.Entity.powerGenId && Generator(t).entityId == t.Id;
    private static bool HasGamma(BatchTarget t) => t.Desc.powerProductId > 0 && (t.IsPrebuild
        ? t.Desc.isPowerGen && t.Desc.gammaRayReceiver : HasGenerator(t) && Generator(t).gamma);
    private static bool HasStar(BatchTarget t) => t.IsPrebuild ? t.Desc.isPowerGen && t.Desc.fuelMask == 4 && !t.Desc.gammaRayReceiver
        : HasGenerator(t) && Generator(t).fuelMask == 4 && !Generator(t).gamma;
    private static string CheckGammaMode(BatchTarget t, int value, BatchContext _)
    {
        if (value != 0 && (value != t.Desc.powerProductId || LDB.items.Select(value) == null || t.Factory.gameData?.history?.ItemUnlocked(value) != true))
            return L("未解锁此接收站的光子产物", "This receiver's photon product is not unlocked");
        return Range(t.IsPrebuild || Generator(t).productId == value || Generator(t).productCount == 0f,
            "光子缓存非空，不会取出库存或清除进度", "Photon buffer is nonempty; cargo and progress were left alone");
    }

    private static ref PowerExchangerComponent Exchanger(BatchTarget t) => ref t.Factory.powerSystem.excPool[t.Entity.powerExcId];
    private static bool HasExchanger(BatchTarget t) => t.IsPrebuild ? t.Desc.isPowerExchanger :
        InPool(t.Factory.powerSystem?.excPool, t.Entity.powerExcId) && Exchanger(t).id == t.Entity.powerExcId && Exchanger(t).entityId == t.Id;
    private static ref EjectorComponent Ejector(BatchTarget t) => ref t.Factory.factorySystem.ejectorPool[t.Entity.ejectorId];
    private static bool HasEjector(BatchTarget t) => t.IsPrebuild ? t.Desc.isEjector :
        InPool(t.Factory.factorySystem?.ejectorPool, t.Entity.ejectorId) && Ejector(t).id == t.Entity.ejectorId && Ejector(t).entityId == t.Id;
    private static ref SiloComponent Silo(BatchTarget t) => ref t.Factory.factorySystem.siloPool[t.Entity.siloId];
    private static bool HasSilo(BatchTarget t) => t.IsPrebuild ? t.Desc.isSilo :
        InPool(t.Factory.factorySystem?.siloPool, t.Entity.siloId) && Silo(t).id == t.Entity.siloId && Silo(t).entityId == t.Id;

    private static bool OrbitEnabled(DysonSwarm swarm, int id) => swarm != null && id > 0 && id < swarm.orbitCursor &&
        InPool(swarm.orbits, id) && swarm.orbits[id].id == id && swarm.orbits[id].enabled;

    private static IReadOnlyList<BatchChoice> OrbitChoices(BatchTarget t)
    {
        var choices = new List<BatchChoice> { Pick(0, "不指定", "Unassigned") };
        var swarm = t.Factory.dysonSphere?.swarm;
        if (swarm != null)
            for (int id = 1; id < Math.Min(swarm.orbitCursor, swarm.orbits?.Length ?? 0); id++)
                if (OrbitEnabled(swarm, id)) choices.Add(Pick(id, $"轨道 {id}", $"Orbit {id}"));
        return choices;
    }

    private static void RegisterMonitoring(List<BatchField> fields)
    {
        Field(fields, MonitorGroup, MonitorPeriodKey, "采样周期（秒）", "Sample period (s)", BatchKind.Number, HasMonitor,
            ReadMonitorPeriod, (t, v, _) =>
            {
                int ticks = Pack(v, 60);
                if (t.IsPrebuild) EditMonitor(t, 3, ticks);
                else Monitor(t).SetPeriodTickCount(ticks);
            }, CheckMonitorPeriod, unit: "monitor-flow", impact: MonitorFlowImpact);
        Field(fields, MonitorGroup, MonitorTargetKey, "周期内目标件数", "Target items per period", BatchKind.Number, HasMonitor,
            ReadMonitorTarget, (t, v, _) =>
            {
                int target = Pack(v, 10);
                if (t.IsPrebuild) EditMonitor(t, 2, target);
                else Monitor(t).SetTargetCargoBytes(target);
            }, CheckMonitorTarget, order: 1, unit: "monitor-flow", impact: MonitorFlowImpact);
        MonitorInt(fields, MonitorFilterKey, "货物筛选", "Item filter", 14, m => m.cargoFilter,
            (ref MonitorComponent m, int v) => m.SetCargoFilter(v), BatchKind.Item, CheckItem,
            order: 2, unit: "monitor-flow", impact: MonitorFlowImpact);
        MonitorInt(fields, MonitorSpawnKey, "沙盒货物模式", "Sandbox cargo mode", 20, m => m.spawnItemOperator,
            (ref MonitorComponent m, int v) => m.SetSpawnOperator((byte)v), BatchKind.Choice, CheckSpawn,
            order: 3, unit: "monitor-flow", sandbox: true, impact: (_, v, _) => SpawnImpact(v),
            choices: _ => new[] { Pick(0, "关闭", "Off"), Pick(1, "生成货物", "Generate items"), Pick(2, "移除货物", "Remove items") });
        MonitorInt(fields, "monitor.operator", "通过条件", "Pass comparison", 4, m => m.passOperator,
            (ref MonitorComponent m, int v) => m.SetPassOperator((byte)v), BatchKind.Choice,
            (_, v, _) => Range(v >= 0 && v <= 5, "无效比较条件", "Invalid comparison"), choices: _ => new[]
            {
                Pick(0, "等于", "Equal"), Pick(1, "不等于", "Not equal"), Pick(2, "大于等于", "At least"),
                Pick(3, "大于", "Greater than"), Pick(4, "小于等于", "At most"), Pick(5, "小于", "Less than"),
            });
        MonitorInt(fields, "monitor.passColor", "通过颜色编号", "Pass color ID", 5, m => m.passColorId,
            (ref MonitorComponent m, int v) => m.SetPassColorId((byte)v), BatchKind.Integer, CheckColor, format: FormatColor);
        MonitorInt(fields, "monitor.failColor", "未通过颜色编号", "Fail color ID", 6, m => m.failColorId,
            (ref MonitorComponent m, int v) => m.SetFailColorId((byte)v), BatchKind.Integer, CheckColor, format: FormatColor);
        MonitorInt(fields, "monitor.systemWarning", "系统警报条件", "System warning condition", 10, m => m.systemWarningMode,
            (ref MonitorComponent m, int v) => m.SetSystemWarningMode(v), BatchKind.Choice, CheckWarning, choices: WarningChoices);
        MonitorInt(fields, "monitor.soundWarning", "声音警报条件", "Sound warning condition", 12, m => m.alarmMode,
            (ref MonitorComponent m, int v) => m.SetMonitorMode((byte)v), BatchKind.Choice, CheckWarning, choices: WarningChoices);
        MonitorInt(fields, "monitor.warningIcon", "系统警报图标", "System warning icon", 17, m => m.systemWarningSignalId,
            (ref MonitorComponent m, int v) => m.SetSystemWarningSignalId(v), BatchKind.Signal, CheckSignal);
        MonitorInt(fields, "monitor.signal", "数字信号频道", "Digital signal channel", 21, m => m.digitalSignalId,
            (ref MonitorComponent m, int v) => m.SetDigitalSignalId(v), BatchKind.Integer, CheckChannel);

        Field(fields, SpeakerGroup, SpeakerToneKey, "音色", "Tone", BatchKind.Choice, HasSpeaker,
            t => ReadSpeakerTone(t), (t, v, _) => WriteSpeakerTone(t, v), CheckTone,
            unit: "monitor-audio", choices: ToneChoices);
        SpeakerInt(fields, "monitor.volume", "音量（%）", "Volume (%)", 8, s => s.volume,
            (ref SpeakerComponent s, int v) => s.SetVolume(v), (_, v, _) => Range(v >= 0 && v <= 100, "音量范围为 0–100", "Volume must be 0–100"));
        SpeakerInt(fields, SpeakerPitchKey, "音高", "Pitch", 9, s => s.pitch,
            (ref SpeakerComponent s, int v) => s.SetPitch(v), CheckPitch, order: 1, unit: "monitor-audio");
        Field(fields, SpeakerGroup, SpeakerRepeatKey, "循环播放", "Repeat", BatchKind.Toggle, HasSpeaker,
            t => t.IsPrebuild ? ReadMonitorParam(t, 11) == 1 : Speaker(t).repeat,
            (t, v, _) => { if (t.IsPrebuild) EditMonitor(t, 11, v ? 1 : 0); else Speaker(t).SetRepeat(v); },
            (t, _, _) => CheckMonitorCarrier(t), order: 2, unit: "monitor-audio");
        Field(fields, SpeakerGroup, "monitor.soundLength", "声音长度（秒）", "Sound length (s)", BatchKind.Number, HasSpeaker,
            t => t.IsPrebuild ? ReadMonitorParam(t, 13) / 10000d : HumanFloat(Speaker(t).length),
            (t, v, _) => { if (t.IsPrebuild) EditMonitor(t, 13, Pack(v, 10000)); else Speaker(t).SetLength((float)v); }, CheckLength,
            order: 3, unit: "monitor-audio");
        RegisterFalloff(fields, SpeakerNearKey, "音量开始衰减（米）", "Falloff start (m)", true);
        RegisterFalloff(fields, SpeakerFarKey, "声音最远距离（米）", "Falloff end (m)", false);
    }

    private delegate void WriteMonitorInt(ref MonitorComponent component, int value);
    private delegate void WriteSpeakerInt(ref SpeakerComponent component, int value);

    private static void MonitorInt(List<BatchField> fields, string key, string zh, string en, int index,
        Func<MonitorComponent, int> read, WriteMonitorInt write, BatchKind kind,
        Func<BatchTarget, int, BatchContext, string> check, int order = 0, string unit = null, bool sandbox = false,
        Func<BatchTarget, IReadOnlyList<BatchChoice>> choices = null, Func<object, string> format = null,
        Func<BatchTarget, int, BatchContext, string> impact = null) =>
        Field(fields, MonitorGroup, key, zh, en, kind, HasMonitor,
            t => t.IsPrebuild ? ReadMonitorParam(t, index) : read(Monitor(t)),
            (t, v, _) => { if (t.IsPrebuild) EditMonitor(t, index, v); else write(ref Monitor(t), v); },
            (t, v, c) => CheckMonitorCarrier(t) ?? check?.Invoke(t, v, c), order, unit, sandbox, choices, impact, format);

    private static void SpeakerInt(List<BatchField> fields, string key, string zh, string en, int index,
        Func<SpeakerComponent, int> read, WriteSpeakerInt write, Func<BatchTarget, int, BatchContext, string> check,
        int order = 0, string unit = null) =>
        Field(fields, SpeakerGroup, key, zh, en, BatchKind.Integer, HasSpeaker,
            t => t.IsPrebuild ? ReadMonitorParam(t, index) : read(Speaker(t)),
            (t, v, _) => { if (t.IsPrebuild) EditMonitor(t, index, v); else write(ref Speaker(t), v); },
            (t, v, c) => CheckMonitorCarrier(t) ?? check?.Invoke(t, v, c), order, unit);

    private static ref MonitorComponent Monitor(BatchTarget t) => ref t.Factory.cargoTraffic.monitorPool[t.Entity.monitorId];
    private static bool HasMonitor(BatchTarget t) => t.IsPrebuild ? t.Desc.isMonitor :
        InPool(t.Factory.cargoTraffic?.monitorPool, t.Entity.monitorId) && Monitor(t).id == t.Entity.monitorId && Monitor(t).entityId == t.Id;
    private static ref SpeakerComponent Speaker(BatchTarget t) => ref t.Factory.digitalSystem.speakerPool[t.Entity.speakerId];
    private static bool HasSpeaker(BatchTarget t) => HasMonitor(t) && (t.IsPrebuild ? t.Desc.isSpeaker :
        InPool(t.Factory.digitalSystem?.speakerPool, t.Entity.speakerId) && Speaker(t).id == t.Entity.speakerId && Speaker(t).entityId == t.Id);

    private static string CheckMonitorCarrier(BatchTarget t) => t.IsPrebuild && t.Prebuild.paramCount > 0 &&
        (t.Prebuild.parameters?.Length ?? 0) < MonitorSize ? L("监测器预建参数不完整", "Incomplete prebuild monitor parameters") : null;

    private static int MonitorDefault(PrefabDesc d, int index) => index switch
    {
        // Defaults of the native addon placement path. Do not write the belt ID or offset.
        2 => d.monitorTargetCargoBytes,
        3 => d.monitorPeriodTickCount,
        4 => d.monitorPassOperator,
        5 => d.monitorPassColorId,
        6 => d.monitorFailColorId,
        7 => d.speakerTone,
        8 => d.speakerVolume,
        9 => Math.Max(1, d.speakerPitch),
        10 => d.monitorSystemWarningMode,
        11 => d.speakerRepeat ? 1 : 0,
        12 => d.monitorMode,
        13 => Mathf.RoundToInt(d.speakerLength * 10000f),
        14 => d.monitorCargoFilter,
        17 => d.monitorSignalId,
        18 => Mathf.RoundToInt(d.audioRadius0 * 10f),
        19 => Mathf.RoundToInt(d.audioRadius1 * 10f),
        20 => d.monitorSpawnOperator,
        _ => 0,
    };

    private static int ReadMonitorParam(BatchTarget t, int index) => (t.Prebuild.parameters?.Length ?? 0) >= MonitorSize
        ? ReadParam(t, index) : MonitorDefault(t.Desc, index);
    private static void EditMonitor(BatchTarget t, int index, int value) => EditParams(t, MonitorSize, p => p[index] = value,
        p => InitializeMonitor(t, p));

    private static void InitializeMonitor(BatchTarget t, int[] values)
    {
        for (int i = Math.Max(2, t.Prebuild.parameters?.Length ?? 0); i <= 21; i++) values[i] = MonitorDefault(t.Desc, i);
    }

    private static int Pack(double value, int scale) => (int)Math.Round(value * scale);
    private static bool FitsScale(double value, int scale) => Math.Abs(value * scale - Math.Round(value * scale)) <= 1e-7;
    private static double ReadMonitorPeriod(BatchTarget t) => (t.IsPrebuild ? ReadMonitorParam(t, 3) : Monitor(t).curPeriodTickCount) / 60d;
    private static double ReadMonitorTarget(BatchTarget t) => (t.IsPrebuild ? ReadMonitorParam(t, 2) : Monitor(t).targetCargoBytes) / 10d;

    private static string CheckMonitorPeriod(BatchTarget t, double value, BatchContext c) => CheckMonitorCarrier(t) ??
        Range(value >= 1 && value <= 60 && FitsScale(value, 60), "周期须为 1–60 秒，以 1 帧为单位", "Period must be 1–60 s, in whole ticks") ??
        Range(Next(c, MonitorTargetKey, ReadMonitorTarget(t)) * 10 <= Pack(value, 60) * 20 + 1e-7,
            "周期缩短后阈值越界，请同时调低阈值", "Shorter period needs a lower threshold in the same batch");

    private static string CheckMonitorTarget(BatchTarget t, double value, BatchContext c)
    {
        double period = Next(c, MonitorPeriodKey, ReadMonitorPeriod(t));
        return CheckMonitorCarrier(t) ?? Range(value >= 0 && value <= 7200 && FitsScale(value, 10) && value * 10 <= Pack(period, 60) * 20 + 1e-7,
            "阈值须为 0.1 件的倍数，且不超过每秒 120 件", "Threshold must use 0.1 items and not exceed 120 items/s");
    }

    private static string CheckSpawn(BatchTarget t, int mode, BatchContext c)
    {
        if (mode < 0 || mode > 2) return L("无效的沙盒货物模式", "Invalid sandbox cargo mode");
        if (mode != 1) return null;
        int filter = Next(c, MonitorFilterKey, t.IsPrebuild ? ReadMonitorParam(t, 14) : Monitor(t).cargoFilter);
        return filter > 0 && CheckItem(t, filter, c) == null ? null : L("生成货物须指定有效货筛", "Generation requires a valid item filter");
    }

    private static string MonitorFlowImpact<T>(BatchTarget t, T _, BatchContext c)
    {
        if (!GameMain.sandboxToolsEnabled) return null;
        int current = t.IsPrebuild ? ReadMonitorParam(t, 20) : Monitor(t).spawnItemOperator;
        int next = Next(c, MonitorSpawnKey, current);
        return next == 0 && current == 0 ? null : SpawnImpact(next);
    }

    private static string SpawnImpact(int mode) => mode switch
    {
        1 => L("生效后按配置生成物资；不立即改带上货物", "Generates items during operation; no immediate belt edit"),
        2 => L("生效后按配置移除物资；撤销不返还已移除物资", "Removes items during operation; undo does not restore those items"),
        _ => L("关闭生成或移除；不回滚已变化的物资", "Disables generation/removal; past cargo changes are not undone"),
    };

    private static string CheckWarning(BatchTarget _, int value, BatchContext __) => Range(value >= 0 && value <= 6,
        "无效警报条件", "Invalid warning condition");
    private static IReadOnlyList<BatchChoice> WarningChoices(BatchTarget _) => new[]
    {
        Pick(0, "关闭", "Off"), Pick(1, "未通过", "Fail"), Pick(2, "通过", "Pass"), Pick(3, "检测点有货", "Cargo at sensor"),
        Pick(4, "检测点无货", "No cargo at sensor"), Pick(5, "有货且未通过", "Cargo and fail"),
        Pick(6, "附近不满且未通过", "Nearby belt not full and fail"),
    };

    private static string CheckColor(BatchTarget _, int value, BatchContext __) => Range(value >= 0 && value <= byte.MaxValue &&
        value < (Configs.builtin?.colorPalette256?.Length ?? 0), "颜色编号不在原版色板内", "Color ID is outside the native palette");
    private static string FormatColor(object value)
    {
        int color = (int)value;
        var palette = Configs.builtin?.colorPalette256;
        return color >= 0 && color < (palette?.Length ?? 0) ? $"{color} · #{ColorUtility.ToHtmlStringRGB(palette[color])}" : color.ToString(CultureInfo.InvariantCulture);
    }

    private static string CheckChannel(BatchTarget _, int value, BatchContext __) => Range(value >= 0 && value < 1000,
        "信号频道须为 0–999（0 关闭）", "Signal channel must be 0–999 (0 means off)");

    private static int ReadSpeakerTone(BatchTarget t) => t.IsPrebuild ? ReadMonitorParam(t, 7) : Speaker(t).tone;
    private static int ReadSpeakerPitch(BatchTarget t) => t.IsPrebuild ? ReadMonitorParam(t, 9) : Speaker(t).pitch;

    private static IReadOnlyList<BatchChoice> ToneChoices(BatchTarget _)
    {
        var choices = new List<BatchChoice> { Pick(0, "静音", "No tone") };
        foreach (MIDIProto tone in LDB.MIDIs.dataArray)
            if (tone != null && ValidTone(tone.ID))
                choices.Add(new BatchChoice(tone.ID, string.IsNullOrEmpty(tone.name) ? tone.Name : tone.name));
        return choices;
    }

    private static string CheckTone(BatchTarget t, int value, BatchContext c) => CheckMonitorCarrier(t) ??
        Range(value == 0 || ValidTone(value),
            "找不到原版音色", "Native tone is unavailable") ??
        CheckTonePitch(value, Next(c, SpeakerPitchKey, ReadSpeakerPitch(t)));

    private static bool ValidTone(int id)
    {
        if (id <= 0 || id > byte.MaxValue) return false;
        var tone = LDB.MIDIs.Select(id);
        return tone?.PitchRange?.Length >= 2 && tone.Key?.Length > 0 && tone.KeyRange?.Length == tone.Key.Length;
    }

    private static string CheckPitch(BatchTarget t, int value, BatchContext c)
    {
        int tone = Next(c, SpeakerToneKey, ReadSpeakerTone(t));
        return Range(tone == 0 || ValidTone(tone), "找不到原版音色", "Native tone is unavailable") ?? CheckTonePitch(tone, value);
    }

    private static string CheckTonePitch(int tone, int pitch)
    {
        int[] range = tone > 0 ? LDB.MIDIs.Select(tone)?.PitchRange : null;
        return Range(pitch >= SpeakerComponent.kPitchMin && pitch <= SpeakerComponent.kPitchMax &&
            (range == null || (range.Length >= 2 && pitch >= range[0] && pitch <= range[1])),
            "音高不适配目标音色，请同时设置有效音高", "Set a pitch within the selected tone's range");
    }

    private static void WriteSpeakerTone(BatchTarget t, int value)
    {
        if (t.IsPrebuild) { EditMonitor(t, 7, value); return; }
        ref var s = ref Speaker(t);
        // SetTone normally replaces several other settings. Restore those explicit values;
        // its native tone-derived fade and audio state are intentionally allowed to update.
        var next = s;
        next.SetTone(value);
        next.volume = s.volume;
        if (s.pitch >= SpeakerComponent.kPitchMin && s.pitch <= SpeakerComponent.kPitchMax) next.SetPitch(s.pitch);
        else next.pitch = s.pitch; // A separately selected valid pitch follows in the same unit.
        next.length = s.length;
        next.repeat = s.repeat;
        s = next;
    }

    private static string CheckLength(BatchTarget t, double value, BatchContext c)
    {
        string reason = CheckMonitorCarrier(t);
        if (reason != null) return reason;
        bool repeat = Next(c, SpeakerRepeatKey, t.IsPrebuild ? ReadMonitorParam(t, 11) == 1 : Speaker(t).repeat);
        int tone = Next(c, SpeakerToneKey, ReadSpeakerTone(t));
        if (value != 0 && (tone == 0 || (LDB.MIDIs.Select(tone)?.Instrument == true && !repeat)))
            return L("当前音色不能设置长度；乐器须开启循环", "This tone has no length setting; instruments require repeat");
        return Range(value >= 0 && value <= 20 && (value == 0 || (float)value > 0.0001f) &&
            (t.IsPrebuild ? FitsScale(value, 10000) : BatchField.Equal(value, HumanFloat((float)value))),
            "声音长度须为 0–20 秒，且符合原版精度", "Sound length must be 0–20 s at native precision");
    }

    private static double ReadFalloff(BatchTarget t, bool near) => t.IsPrebuild ? ReadMonitorParam(t, near ? 18 : 19) / 10d :
        HumanFloat(near ? Speaker(t).falloffRadius0 : Speaker(t).falloffRadius1);

    private static void RegisterFalloff(List<BatchField> fields, string key, string zh, string en, bool near)
    {
        Field(fields, SpeakerGroup, key, zh, en, BatchKind.Number, HasSpeaker, t => ReadFalloff(t, near),
            (t, v, c) =>
            {
                double other = ReadFalloff(t, !near);
                bool expandFirst = near && v > other;
                // On an increasing pair, raise the selected far distance before setting near so the native
                // setter cannot clamp the selected near value. Group history records the genuine old pair.
                if (expandFirst) other = Next(c, SpeakerFarKey, other);
                if (t.IsPrebuild)
                {
                    EditParams(t, MonitorSize, p =>
                    {
                        p[near ? 18 : 19] = Pack(v, 10);
                        if (expandFirst) p[19] = Pack(other, 10);
                    }, p => InitializeMonitor(t, p));
                    return;
                }
                ref var s = ref Speaker(t);
                s.SetFalloffRadius(near ? (float)v : (float)other, near ? (float)other : (float)v);
                // The registered native audio record caches the distances separately from the speaker.
                if (t.Entity.audioId > 0 && t.Factory.planet?.audio != null)
                    t.Factory.planet.audio.ChangeAudioDataFalloff(t.Entity.audioId, s.falloffRadius0, s.falloffRadius1);
            }, (t, v, c) => CheckMonitorCarrier(t) ?? Range(v >= 0 && v <= SpeakerComponent.kMaxFalloffEnd &&
                (t.IsPrebuild ? FitsScale(v, 10) : BatchField.Equal(v, HumanFloat((float)v))),
                "衰减距离须为 0–400 米，且符合原版精度", "Falloff must be 0–400 m at native precision") ??
                Range(near ? v <= Next(c, SpeakerFarKey, ReadFalloff(t, false)) : v >= Next(c, SpeakerNearKey, ReadFalloff(t, true)),
                    "开始距离不能超过最远距离；请同时调整另一项", "Start must not exceed end; adjust both values if needed"),
            order: near ? 4 : 5, unit: "monitor-falloff", related: near ? new[] { SpeakerFarKey } : null);
    }

    private static void RegisterMarkers(List<BatchField> fields)
    {
        MarkerInt(fields, "marker.color", "基础颜色编号", "Primary color ID", 0, m => m.color,
            (_, m, v) => m.color = (byte)v, BatchKind.Integer, CheckColor, format: FormatColor);
        MarkerDimension(fields, "marker.height", "显示高度（米）", "Marker height (m)", 1, m => m.height,
            (t, m, v) => m.SetHeight(t.Factory.entityPool, v), MarkerComponent.MIN_HEIGHT, MarkerComponent.MAX_HEIGHT);
        MarkerDimension(fields, "marker.radius", "标记半径（米）", "Marker radius (m)", 2, m => m.radius,
            (_, m, v) => m.SetRadius(v), 0f, MarkerComponent.MAX_RADIUS);
        MarkerInt(fields, "marker.visibility", "可见范围", "Visibility", 3, m => (int)m.visibility,
            (t, m, v) =>
            {
                m.visibility = (EMarkerVisibility)v;
                m.offline = m.visibility == EMarkerVisibility.None;
                if (t.Factory.planet?.factoryLoaded == true) t.Factory.planet.factoryModel?.RefreshPowerConsumers();
            }, BatchKind.Choice, (_, v, _) => Range(v >= 0 && v <= (int)EMarkerVisibility.EntireCluster, "无效可见范围", "Invalid visibility"),
            choices: _ => new[]
            {
                Pick(0, "关闭", "Off"), Pick(1, "视线内", "In sight"), Pick(2, "本行星", "Local planet"),
                Pick(3, "本恒星系", "Local system"), Pick(4, "全星区", "Entire cluster"),
            });
        MarkerInt(fields, "marker.details", "信息详略", "Detail level", 4, m => (int)m.detailLevel,
            (_, m, v) => m.detailLevel = (EMarkerDetailLevel)v, BatchKind.Choice,
            (_, v, _) => Range(v >= 0 && v <= (int)EMarkerDetailLevel.DetailedInfo, "无效信息详略", "Invalid detail level"),
            choices: _ => new[] { Pick(0, "无", "None"), Pick(1, "简要信息", "Brief"), Pick(2, "标题", "Title"), Pick(3, "详细信息", "Detailed") });
        MarkerInt(fields, MarkerIconKey, "标记图标", "Marker icon", 5, m => m.icon,
            (_, m, v) => m.icon = v, BatchKind.Signal, CheckSignal, unit: "marker-brief");
        MarkerInt(fields, "marker.signal", "数字信号频道", "Digital signal channel", 6, m => m.digitalSignalId,
            (_, m, v) => m.SetDigitalSignalId(v), BatchKind.Integer, CheckChannel);

        MarkerText(fields, MarkerWordKey, "简写", "Short label", 0, unit: "marker-brief");
        MarkerText(fields, "marker.tags", "标签", "Tags", 1);
        MarkerText(fields, "marker.name", "名称", "Name", 2);
        MarkerText(fields, "marker.comment", "纯文本备注", "Plain-text notes", 3);
        // The DF beacon/attraction field is deliberately not registered: it controls combat behavior.
    }

    private static MarkerComponent Marker(BatchTarget t)
    {
        var pool = t.Factory.digitalSystem?.markers;
        int id = t.Entity.markerId;
        if (pool == null || id >= pool.cursor || !InPool(pool.buffer, id)) return null;
        var marker = pool.buffer[id];
        return marker?.id == id && marker.entityId == t.Id ? marker : null;
    }
    private static bool HasMarker(BatchTarget t) => t.IsPrebuild ? t.Desc.isMarker : Marker(t) != null;

    private static int MarkerDefault(PrefabDesc d, int index) => index switch
    {
        0 => MarkerComponent.DEFAULT_MARKER_COLOR,
        1 => Mathf.RoundToInt(Mathf.Clamp(d.markerPointDefaultHeight, MarkerComponent.MIN_HEIGHT, MarkerComponent.MAX_HEIGHT) * 100f),
        2 => Mathf.RoundToInt(Mathf.Clamp(d.markerPointDefaultRadius, 0f, MarkerComponent.MAX_RADIUS) * 100f),
        3 => (int)EMarkerVisibility.LocalPlanet,
        4 => (int)EMarkerDetailLevel.Header,
        _ => 0,
    };

    private static bool FullMarkerCarrier(BatchTarget t) => (t.Prebuild.parameters?.Length ?? 0) >= MarkerSize;
    private static int ReadMarkerParam(BatchTarget t, int index) => FullMarkerCarrier(t) ? ReadParam(t, index) : MarkerDefault(t.Desc, index);
    private static void EditMarker(BatchTarget t, Action<int[]> edit) => EditParams(t, MarkerSize, edit,
        p => { for (int i = 0; i <= 6; i++) p[i] = MarkerDefault(t.Desc, i); });

    private static string[] MarkerParts(BatchTarget t) => string.IsNullOrEmpty(t.Prebuild.content)
        ? new[] { "", "", "", "" } : t.Prebuild.content.Split(new[] { '\n' }, 4);

    private static string CheckMarkerCarrier(BatchTarget t)
    {
        if (!t.IsPrebuild) return null;
        if (!FullMarkerCarrier(t) && t.Prebuild.paramCount > 0)
            return L("标记预建参数不完整", "Incomplete prebuild marker parameters");
        if (!FullMarkerCarrier(t) && !string.IsNullOrEmpty(t.Prebuild.content))
            return L("扩展预建会激活未验证的旧标记文本", "Expanding this prebuild would activate unverified marker text");
        var parts = MarkerParts(t);
        if (parts.Length != 4) return L("标记文本结构异常", "Invalid native marker text structure");
        int colors = ReadMarkerParam(t, MarkerColorLength);
        if (colors < 0 || colors > MarkerSize - MarkerColorStart)
            return L("标记备注颜色长度异常", "Invalid marker note color length");
        return null;
    }

    private static void MarkerInt(List<BatchField> fields, string key, string zh, string en, int index,
        Func<MarkerComponent, int> read, Action<BatchTarget, MarkerComponent, int> write, BatchKind kind,
        Func<BatchTarget, int, BatchContext, string> check, string unit = null,
        Func<BatchTarget, IReadOnlyList<BatchChoice>> choices = null, Func<object, string> format = null) =>
        Field(fields, MarkerGroup, key, zh, en, kind, HasMarker,
            t => t.IsPrebuild ? ReadMarkerParam(t, index) : read(Marker(t)),
            (t, v, _) => { if (t.IsPrebuild) EditMarker(t, p => p[index] = v); else write(t, Marker(t), v); },
            (t, v, c) => CheckMarkerCarrier(t) ?? check?.Invoke(t, v, c), unit: unit, choices: choices, format: format);

    private static void MarkerDimension(List<BatchField> fields, string key, string zh, string en, int index,
        Func<MarkerComponent, float> read, Action<BatchTarget, MarkerComponent, float> write, float min, float max) =>
        Field(fields, MarkerGroup, key, zh, en, BatchKind.Number, HasMarker,
            t => t.IsPrebuild ? ReadMarkerParam(t, index) / 100d : HumanFloat(read(Marker(t))),
            (t, v, _) => { if (t.IsPrebuild) EditMarker(t, p => p[index] = Pack(v, 100)); else write(t, Marker(t), (float)v); },
            (t, v, _) => CheckMarkerCarrier(t) ?? Range(v >= min && v <= max &&
                (t.IsPrebuild ? FitsScale(v, 100) : BatchField.Equal(v, HumanFloat((float)v))),
                "尺寸超出原版范围或精度", "Outside the native dimension range or precision"));

    private static void MarkerText(List<BatchField> fields, string key, string zh, string en, int index, string unit = null) =>
        Field(fields, MarkerTextGroup, key, zh, en, BatchKind.Text, HasMarker,
            t => ReadMarkerText(t, index), (t, v, _) => WriteMarkerText(t, index, v),
            (t, v, c) => CheckMarkerText(t, index, v, c), order: index + 1, unit: unit);

    private static string ReadMarkerText(BatchTarget t, int index)
    {
        if (t.IsPrebuild)
        {
            var parts = MarkerParts(t);
            return parts.Length == 4 && FullMarkerCarrier(t) ? BuildingParameters.ContentUnescape(parts[index]) : "";
        }
        int id = t.Entity.markerId;
        return index switch
        {
            0 => t.Factory.ReadMarkerWord(id),
            1 => t.Factory.ReadMarkerTags(id),
            2 => t.Factory.ReadMarkerName(id),
            _ => t.Factory.ReadMarkerComment(id),
        };
    }

    private static string CheckMarkerText(BatchTarget t, int index, string value, BatchContext c)
    {
        string reason = CheckMarkerCarrier(t);
        if (reason != null) return reason;
        if (value.Length > MarkerSize - MarkerColorStart || value.IndexOf('\0') >= 0)
            return L("标记文字过长或含空字符", "Marker text is too long or contains NUL");
        if (index != 3 && (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0 || value != value.Trim()))
            return L("请输入去掉首尾空白的单行文本", "Use a single line without leading or trailing whitespace");
        if (index == 0 && value.Length > 0 && Next(c, MarkerIconKey, t.IsPrebuild ? ReadMarkerParam(t, 5) : Marker(t).icon) != 0)
            return L("简写仅在没有标记图标时显示；请同时清除图标", "Short labels are shown only without an icon; clear the icon in the same batch");
        if (index == 1 && value.Length > 0 && !ValidTags(value))
            return L("用英文分号分隔标签，不能有空格、空标签或重复", "Separate tags by semicolons; no spaces, empty tags, or duplicates");
        if (index == 3 && HasStyledComment(t))
            return L("备注含逐字颜色，批设不能无损且不改原备注", "Per-character note colors cannot be preserved by a plain-text edit");
        return null;
    }

    private static bool ValidTags(string value)
    {
        if (value.IndexOf('；') >= 0 || value.IndexOf(' ') >= 0) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string tag in value.Split(';'))
            if (tag.Length == 0 || !seen.Add(tag)) return false;
        return true;
    }

    private static bool IsPlainColor(int color)
    {
        var palette = Configs.builtin?.colorPaletteText;
        return color < 0 || (color >= 0 && color < (palette?.Length ?? 0) && palette[color] == Color.clear);
    }

    private static bool HasStyledComment(BatchTarget t)
    {
        if (t.IsPrebuild)
        {
            int count = ReadMarkerParam(t, MarkerColorLength);
            for (int i = 0; i < count; i++)
                if (!IsPlainColor(ReadParam(t, MarkerColorStart + i))) return true;
            return false;
        }
        var todo = Marker(t).todo;
        if (todo?.contentColorIndex == null) return false;
        int used = Math.Min(todo.contentColorIndex.Length, todo.content?.Length ?? 0);
        for (int i = 0; i < used; i++) if (!IsPlainColor(todo.contentColorIndex[i])) return true;
        return false;
    }

    private static void WriteMarkerText(BatchTarget t, int index, string value)
    {
        if (t.IsPrebuild)
        {
            var parts = MarkerParts(t);
            parts[index] = BuildingParameters.ContentEscape(value);
            EditMarker(t, p =>
            {
                if (index != 3) return;
                int old = p[MarkerColorLength];
                for (int i = 0; i < Math.Max(old, value.Length); i++) p[MarkerColorStart + i] = -1;
                p[MarkerColorLength] = value.Length;
            });
            t.Prebuild.content = string.Join("\n", parts);
            return;
        }
        int id = t.Entity.markerId;
        switch (index)
        {
            case 0: t.Factory.WriteMarkerWord(id, value); break;
            case 1: t.Factory.WriteMarkerTags(id, value); break;
            case 2: t.Factory.WriteMarkerName(id, value); break;
            default:
                t.Factory.WriteMarkerComment(id, value);
                var colors = new short[Math.Max(64, value.Length + 1)];
                for (int i = 0; i < colors.Length; i++) colors[i] = -1;
                Marker(t).todo.contentColorIndex = colors;
                break;
        }
    }
}

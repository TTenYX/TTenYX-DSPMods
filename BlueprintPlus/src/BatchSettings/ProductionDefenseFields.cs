using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using static BlueprintPlus.UI.Loc;

namespace BlueprintPlus.BatchSettings;

internal static class ProductionDefenseFields
{
    private const string AssemblyRecipe = "assembler.recipe", LabFunction = "lab.function";
    internal const string AssemblerProliferation = "assembler.proliferation", LabProliferation = "lab.proliferation";
    private const int Research = -1;
    private const int TurretParameterCount = 128;
    private const int BaseParameterCount = 110, BaseCompactOffset = 10, BaseFilteredOffset = 70;
    private const int BaseFilterCount = BaseFilteredOffset - BaseCompactOffset;
    private const int BaseFighterOffset = 7, BaseFighterCount = BaseParameterCount - BaseFilteredOffset - BaseFighterOffset;

    internal static void Register(List<BatchField> fields)
    {
        RegisterProduction(fields, false);
        RegisterProduction(fields, true);
        Alarm(fields, "miner.alarm", BatchCategory.Production, "采集设备", "Extraction", IsMiner);
        RegisterTurrets(fields);
        Alarm(fields, "shield.alarm", BatchCategory.Defense, "护盾发生器", "Shield generator", IsShield);
        RegisterBattleBase(fields);
    }

    private static void RegisterProduction(List<BatchField> fields, bool lab)
    {
        string key = lab ? LabFunction : AssemblyRecipe;
        string zh = lab ? "矩阵研究站" : "制造设施", en = lab ? "Matrix lab" : "Manufacturing";
        // Lab building parameters have one mutually exclusive function: idle, one matrix recipe, or current research.
        // A single value retains the full native configuration when switching mode and when undoing that switch.
        fields.Add(new BatchField(key, BatchCategory.Production, lab ? "模式／矩阵配方" : "配方",
            lab ? "Mode / matrix recipe" : "Recipe", lab ? BatchKind.Choice : BatchKind.Recipe,
            t => ReadFunction(t, lab),
            (t, v, c) => CheckFunction(t, v, c.Inventory, lab, out _),
            (t, v, c) => WriteFunction(t, v, c, lab))
        {
            GroupZh = zh, GroupEn = en, Unit = key, Order = 0, Stack = lab,
            Choices = t => RecipeChoices(t, lab), Format = FormatFunction,
            Impact = (t, v, _) => RefundImpact(t, v, lab),
            Evidence = (t, v, _) => RefundEvidence(t, v, lab),
        });
        fields.Add(new BatchField(lab ? LabProliferation : AssemblerProliferation, BatchCategory.Production,
            "增产类型", "Proliferator mode", BatchKind.Choice, t => ReadProliferation(t, lab),
            (t, v, c) => CheckProliferation(t, v, c, lab, c.Next(key) is int recipe ? recipe : null),
            (t, v, c) => WriteProliferation(t, v, c, lab))
        {
            GroupZh = zh, GroupEn = en, Unit = key, Order = 1, Stack = lab,
            Choices = _ => new[] { new BatchChoice(0, L("额外产出", "Extra products")), new BatchChoice(1, L("生产加速", "Production speedup")) },
        });
        Alarm(fields, lab ? "lab.alarm" : "assembler.alarm", BatchCategory.Production, zh, en,
            lab ? IsLab : IsAssembler);
    }

    private static bool InPool<T>(T[] pool, int id) => id > 0 && id < (pool?.Length ?? 0);

    private static int AssemblerId(BatchTarget t)
    {
        var pool = t.Factory.factorySystem?.assemblerPool;
        int id = t.Entity.assemblerId;
        return InPool(pool, id) && pool[id].id == id && pool[id].entityId == t.Id ? id : 0;
    }

    private static int LabId(BatchTarget t)
    {
        var pool = t.Factory.factorySystem?.labPool;
        int id = t.Entity.labId;
        return InPool(pool, id) && pool[id].id == id && pool[id].entityId == t.Id ? id : 0;
    }

    private static bool IsAssembler(BatchTarget t) => t.IsPrebuild ? t.Desc.isAssembler : AssemblerId(t) > 0;
    private static bool IsLab(BatchTarget t) => t.IsPrebuild ? t.Desc.isLab : LabId(t) > 0;

    private static ERecipeType RecipeType(BatchTarget t, bool lab) => lab ? ERecipeType.Research :
        (LDB.items.Select(t.ItemId)?.prefabDesc ?? t.Desc).assemblerRecipeType;

    private static bool TryRecipe(int id, out RecipeExecuteData data)
    {
        data = null;
        return id > 0 && RecipeProto.recipeExecuteData != null && RecipeProto.recipeExecuteData.TryGetValue(id, out data) && data != null;
    }

    private static IReadOnlyList<BatchChoice> RecipeChoices(BatchTarget t, bool lab)
    {
        var result = new List<BatchChoice> { new(0, L("清除配方", "Clear recipe")) };
        if (lab) result.Add(new BatchChoice(Research, L("科技研究", "Research current technology")));
        var history = t.Factory.gameData?.history;
        if (history == null) return result;
        ERecipeType type = RecipeType(t, lab);
        foreach (RecipeProto r in LDB.recipes.dataArray)
            if (r != null && r.Type == type && history.RecipeUnlocked(r.ID) && TryRecipe(r.ID, out _))
                result.Add(new BatchChoice(r.ID, r.name, r.iconSprite));
        return result;
    }

    private static string FormatFunction(object value)
    {
        if (value is not int id) return string.Empty;
        if (id == Research) return L("科技研究", "Research current technology");
        if (id == 0) return L("未设置", "Not configured");
        return LDB.recipes.Select(id)?.name ?? id.ToString(CultureInfo.InvariantCulture);
    }

    private static object ReadFunction(BatchTarget t, bool lab)
    {
        if (lab ? !IsLab(t) : !IsAssembler(t)) return null;
        if (t.IsPrebuild)
        {
            int recipe = Math.Max(0, t.Prebuild.recipeId);
            if (!lab) return recipe;
            int mode = t.Prebuild.paramCount < 2 ? (recipe > 0 ? 1 : 0) : t.Param(0);
            return mode == 2 ? Research : mode == 1 ? recipe : 0;
        }
        if (!lab) return t.Factory.factorySystem.assemblerPool[AssemblerId(t)].recipeId;
        ref var component = ref t.Factory.factorySystem.labPool[LabId(t)];
        return component.researchMode ? Research : component.recipeId;
    }

    private static object ReadProliferation(BatchTarget t, bool lab)
    {
        if (lab ? !IsLab(t) : !IsAssembler(t)) return null;
        if (t.IsPrebuild) return lab ? (t.Param(1) == 1 ? 1 : 0) : (t.Param(0) > 0 ? 1 : 0);
        bool speed = lab ? t.Factory.factorySystem.labPool[LabId(t)].forceAccMode :
            t.Factory.factorySystem.assemblerPool[AssemblerId(t)].forceAccMode;
        return speed ? 1 : 0;
    }

    private static string Missing() => L("原版组件已失效", "Native component is no longer available");
    private static string Invalid() => L("超出原版可设范围", "Outside the native setting range");
    private static string Layout() => L("预建参数布局不受支持", "Unsupported prebuild parameter layout");
    private static string NoRoom() => L("背包无法无损收回本层物品", "The backpack cannot safely hold this layer’s refund");
    private static string BrokenBuffers() => L("生产缓冲状态异常，未退料", "Inconsistent production buffers; no refund applied");

    // Native completion reads the array's Length; saves serialize paramCount. Do not promote a stale
    // allocated tail to active values. Turrets/bases also require the complete native layout when present.
    private static bool ParameterShape(BatchTarget t, int min, bool allowShort = false)
    {
        ref var p = ref t.Prebuild;
        int length = p.parameters?.Length ?? 0;
        return length <= 65536 && p.paramCount >= 0 && p.paramCount <= length &&
            (p.paramCount >= min || (length < min && (allowShort || length == 0)));
    }

    private static string CheckFunction(BatchTarget t, object value, BatchInventory inventory, bool lab, out List<Refund> refunds)
    {
        refunds = null;
        if (ReadFunction(t, lab) is not int old) return Missing();
        if (value is not int next || next < (lab ? Research : 0)) return Invalid();
        if (t.IsPrebuild && !ParameterShape(t, lab ? 2 : 1, true)) return Layout();
        if (next == old) return null;
        var history = t.Factory.gameData?.history;
        if (next == Research && history == null) return Missing();
        if (next > 0)
        {
            if (LDB.recipes.Select(next)?.Type != RecipeType(t, lab) || !TryRecipe(next, out _))
                return L("配方不适用于该设施", "Recipe not supported by this building");
            if (history?.RecipeUnlocked(next) != true) return L("配方尚未解锁", "Recipe is not unlocked");
        }
        if (t.IsPrebuild) return null;
        if (!InPool(t.Factory.entitySignPool, t.Id)) return Missing();
        refunds = new List<Refund>();
        if (!CollectRefunds(t, lab, refunds)) return BrokenBuffers();
        return ReserveRefunds(refunds, inventory) ? null : NoRoom();
    }

    /// <summary>Stage this layer against the caller's shared refund model. No world state is changed.</summary>
    internal static string StageLab(BatchTarget t, IReadOnlyDictionary<string, object> changes, BatchContext context, out Action commit)
    {
        commit = null;
        if (ReadFunction(t, true) is not int current) return Missing();
        bool function = changes.TryGetValue(LabFunction, out object desired) && !Equals(current, desired);
        bool proliferation = changes.TryGetValue(LabProliferation, out object mode) && !Equals(ReadProliferation(t, true), mode);
        if (!function && !proliferation) return null;
        if (function && desired is not int) return Invalid();
        int next = function ? (int)desired : current;
        if (proliferation)
        {
            string error = CheckProliferation(t, mode, context, true, next);
            if (error != null) return error;
        }
        if (function)
        {
            string error = CheckFunction(t, next, context.Inventory, true, out _);
            if (error != null) return error;
        }
        if (t.IsPrebuild)
        {
            var pool = t.Factory.prebuildPool;
            int id = -t.Id;
            ref var live = ref pool[id];
            int count = Math.Max(2, live.paramCount);
            var parameters = new int[Math.Max(count, live.parameters?.Length ?? 0)];
            if (live.parameters != null) Array.Copy(live.parameters, parameters, live.parameters.Length);
            parameters[0] = function ? LabMode(next) : live.paramCount >= 2 ? t.Param(0) : live.recipeId > 0 ? 1 : 0;
            parameters[1] = proliferation ? (int)mode : t.Param(1);
            int recipe = function ? Math.Max(0, next) : live.recipeId;
            commit = () =>
            {
                ref var destination = ref pool[id];
                destination.parameters = parameters;
                destination.paramCount = count;
                if (function) destination.recipeId = recipe;
            };
            return null;
        }

        int labId = LabId(t), entityId = t.Id;
        var labs = t.Factory.factorySystem.labPool;
        bool speed = proliferation ? (int)mode == 1 : labs[labId].forceAccMode;
        if (function)
        {
            var signPool = t.Factory.entitySignPool;
            LabComponent prepared = PrepareNativeLab(t, labs[labId], next, out var sign);
            prepared.forceAccMode = speed;
            commit = () =>
            {
                labs[labId] = prepared;
                signPool[entityId].iconType = sign.iconType;
                signPool[entityId].iconId0 = sign.iconId0;
            };
        }
        else commit = () => labs[labId].forceAccMode = speed;
        return null;
    }

    private static int LabMode(int function) => function == Research ? 2 : function > 0 ? 1 : 0;

    private static LabComponent PrepareNativeLab(BatchTarget t, LabComponent current, int next, out SignData icon)
    {
        // SetFunction can reuse and clear arrays. Supply detached buffers and a private sign slot.
        var signs = new SignData[1];
        current.entityId = 0;
        current.served = current.incServed = current.produced = current.needs = null;
        current.matrixServed = current.matrixIncServed = null;
        current.SetFunction(next == Research, Math.Max(0, next),
            next == Research ? t.Factory.gameData.history.currentTech : 0, signs);
        current.entityId = t.Id;
        icon = signs[0];
        return current;
    }

    private static string WriteFunction(BatchTarget t, object value, BatchContext context, bool lab)
    {
        // Recompute real inputs and capacity at commit, independently of the across-target preview model.
        using var inventory = new BatchInventory(t.Player, false);
        string error = CheckFunction(t, value, inventory, lab, out var refunds);
        if (error != null || Equals(ReadFunction(t, lab), value)) return error;
        int next = (int)value;
        if (t.IsPrebuild)
        {
            if (lab)
            {
                t.SetParam(1, t.Param(1));
                t.Prebuild.parameters[0] = LabMode(next);
            }
            t.Prebuild.recipeId = Math.Max(0, next);
            return null;
        }

        // Prepare the native setter against a detached struct and one private sign slot. SetFunction
        // reuses and clears arrays, so detach them as well. No inventory is copied before preparation succeeds.
        // The two fields below are the only sign members those native setters update.
        SignData icon;
        var system = t.Factory.factorySystem;
        bool hasRefund = refunds.Count != 0;
        if (lab)
        {
            int id = LabId(t);
            ref var live = ref system.labPool[id];
            LabComponent prepared = PrepareNativeLab(t, live, next, out icon);
            // Do not silently change an unchecked setting. It stays dormant in idle/research modes.
            prepared.forceAccMode = live.forceAccMode;
            if (hasRefund && !inventory.CommitReserved()) return NoRoom();
            live = prepared;
        }
        else
        {
            int id = AssemblerId(t);
            ref var live = ref system.assemblerPool[id];
            AssemblerComponent prepared = live;
            var signs = new SignData[1];
            prepared.entityId = 0;
            prepared.SetRecipe(next, signs);
            prepared.entityId = t.Id;
            prepared.forceAccMode = live.forceAccMode;
            icon = signs[0];
            if (hasRefund && !inventory.CommitReserved()) return NoRoom();
            live = prepared;
        }
        ref var sign = ref t.Factory.entitySignPool[t.Id];
        sign.iconType = icon.iconType;
        sign.iconId0 = icon.iconId0;
        if (hasRefund)
        {
            var bag = t.Player.package;
            context.OnCommit(bag, bag.NotifyStorageChange);
        }
        return null;
    }

    private static string CheckProliferation(BatchTarget t, object value, BatchContext context, bool lab, int? draft)
    {
        if (ReadFunction(t, lab) is not int active) return Missing();
        if (value is not int option || option < 0 || option > 1) return Invalid();
        if (t.IsPrebuild && !ParameterShape(t, lab ? 2 : 1, true)) return Layout();
        if (!context.History)
        {
            if (t.Factory.gameData?.history?.TechUnlocked(1151) != true)
                return L("增产技术尚未解锁", "Proliferator technology is not unlocked");
            if (!TryRecipe(draft ?? active, out var execute) || !execute.productive)
                return L("所选配方不支持额外产出", "The selected recipe does not support extra products");
        }
        return null;
    }

    private static string WriteProliferation(BatchTarget t, object value, BatchContext context, bool lab)
    {
        string error = CheckProliferation(t, value, context, lab, null);
        if (error != null) return error;
        bool speed = (int)value == 1;
        if (t.IsPrebuild)
        {
            int mode = t.Prebuild.paramCount >= 2 ? t.Param(0) : t.Prebuild.recipeId > 0 ? 1 : 0;
            t.SetParam(lab ? 1 : 0, speed ? 1 : 0);
            if (lab) t.Prebuild.parameters[0] = mode;
        }
        else if (lab) t.Factory.factorySystem.labPool[LabId(t)].forceAccMode = speed;
        else t.Factory.factorySystem.assemblerPool[AssemblerId(t)].forceAccMode = speed;
        return null;
    }

    private readonly struct Refund
    {
        internal readonly int Item, Count, Inc;
        internal Refund(int item, int count, int inc) => (Item, Count, Inc) = (item, count, inc);
    }

    private static bool PutRefund(List<Refund> refunds, int item, long count, int inc)
    {
        if (count < 0 || count > int.MaxValue || inc < 0) return false;
        if (count == 0) return inc == 0;
        if (item <= 0 || item == 1099 || LDB.items.Select(item) == null) return false;
        refunds.Add(new Refund(item, (int)count, inc));
        return true;
    }

    private static bool CollectRefunds(BatchTarget t, bool lab, List<Refund> refunds)
    {
        // FactorySystem.TakeBackItems_Assembler / _Lab formulas, without TryAddItemToPackage's
        // implicit delivery/ground fallback and without calling SetFunction on any other lab layer.
        if (!lab)
        {
            ref var a = ref t.Factory.factorySystem.assemblerPool[AssemblerId(t)];
            return a.recipeId > 0
                ? RecipeRefunds(a.recipeExecuteData, a.produced, a.served, a.incServed, a.time > 0, true, refunds)
                : Empty(a.produced) && Empty(a.served) && Empty(a.incServed);
        }
        ref var l = ref t.Factory.factorySystem.labPool[LabId(t)];
        if (l.recipeId > 0)
        {
            if (l.researchMode || !RecipeRefunds(l.recipeExecuteData, l.produced, l.served, l.incServed, l.time > 0, false, refunds)) return false;
        }
        else if (!Empty(l.produced) || !Empty(l.served) || !Empty(l.incServed)) return false;
        if (!l.researchMode) return Empty(l.matrixServed) && Empty(l.matrixIncServed);
        var ids = LabComponent.matrixIds;
        if (l.matrixServed == null || l.matrixIncServed == null || ids == null ||
            l.matrixServed.Length != l.matrixIncServed.Length || l.matrixServed.Length > ids.Length) return false;
        for (int i = 0; i < l.matrixServed.Length; i++)
        {
            if (l.matrixServed[i] < 0 || l.matrixIncServed[i] < 0) return false;
            int whole = l.matrixServed[i] / 3600; // Native refunds whole matrices only; fractional research is not a physical item.
            if (whole > 0 && !PutRefund(refunds, ids[i], whole, l.matrixIncServed[i] / 3600)) return false;
        }
        return true;
    }

    private static bool Empty(int[] buffer)
    {
        if (buffer == null) return true;
        foreach (int amount in buffer) if (amount != 0) return false;
        return true;
    }

    private static bool RecipeRefunds(RecipeExecuteData data, int[] produced, int[] served, int[] inc, bool started,
        bool capInc, List<Refund> refunds)
    {
        if (data?.products == null || data.requires == null || data.requireCounts == null || produced == null || served == null || inc == null ||
            data.products.Length != produced.Length || data.requires.Length != data.requireCounts.Length ||
            data.requires.Length != served.Length || data.requires.Length != inc.Length) return false;
        for (int i = 0; i < produced.Length; i++)
            if (!PutRefund(refunds, data.products[i], produced[i], 0)) return false;
        for (int i = 0; i < served.Length; i++)
        {
            if (served[i] < 0 || inc[i] < 0 || data.requireCounts[i] < 0) return false;
            int points = capInc ? (int)Math.Min(inc[i], (long)served[i] * 10) : inc[i];
            long count = (long)served[i] + (started ? data.requireCounts[i] : 0);
            if (!PutRefund(refunds, data.requires[i], count, points)) return false;
        }
        return true;
    }

    private static bool ReserveRefunds(List<Refund> refunds, BatchInventory inventory)
    {
        foreach (var r in refunds)
            if (inventory == null || !inventory.Reserve(r.Item, r.Count, r.Inc)) return false;
        return true;
    }

    private static string RefundImpact(BatchTarget t, object value, bool lab)
    {
        if (t.IsPrebuild || ReadFunction(t, lab) is not int old || old == 0 || Equals(old, value)) return null;
        var refunds = new List<Refund>();
        if (!CollectRefunds(t, lab, refunds)) return null;
        string reset = L("重置本层进度", "Resets this layer’s progress");
        if (refunds.Count == 0) return reset;
        var totals = new SortedDictionary<int, long>();
        foreach (Refund r in refunds) totals[r.Item] = (totals.TryGetValue(r.Item, out long sum) ? sum : 0) + r.Count;
        var parts = new List<string>(totals.Count);
        foreach (var pair in totals) parts.Add($"{LDB.items.Select(pair.Key)?.name} ×{pair.Value}");
        return L("退回背包：", "Returns to backpack: ") + string.Join(L("、", ", "), parts) + L("；", "; ") + reset;
    }

    private static string RefundEvidence(BatchTarget t, object value, bool lab)
    {
        if (t.IsPrebuild || ReadFunction(t, lab) is not int old || Equals(old, value)) return null;
        var refunds = new List<Refund>();
        if (!CollectRefunds(t, lab, refunds)) return null;
        var result = new StringBuilder();
        // Display aggregates keep the preview short; the fingerprint also binds per-entry proliferation points.
        foreach (var r in refunds) result.Append(r.Item).Append(':').Append(r.Count).Append(':').Append(r.Inc).Append(';');
        return result.ToString();
    }

    private static bool IsMiner(BatchTarget t)
    {
        // The big vein collector uses UIStationWindow, not the ordinary UIMinerWindow switch.
        if (t.Desc.isVeinCollector || t.Desc.minerType == EMinerType.None) return false;
        if (t.IsPrebuild) return true;
        var pool = t.Factory.factorySystem?.minerPool;
        int id = t.Entity.minerId;
        return InPool(pool, id) && pool[id].id == id && pool[id].entityId == t.Id;
    }

    private static bool IsShield(BatchTarget t)
    {
        if (t.IsPrebuild) return t.Desc.isFieldGenerator;
        var pool = t.Factory.defenseSystem?.fieldGenerators?.buffer;
        int id = t.Entity.fieldGenId;
        return InPool(pool, id) && pool[id].id == id && pool[id].entityId == t.Id;
    }

    private static void Alarm(List<BatchField> fields, string key, BatchCategory category, string zh, string en,
        Func<BatchTarget, bool> applicable)
    {
        string Check(BatchTarget t, object v, BatchContext _) => !applicable(t) ||
            (!t.IsPrebuild && t.Factory.gameData?.warningSystem == null) ? Missing() : v is bool ? null : Invalid();
        fields.Add(new BatchField(key, category, "设施警报", "Building alert", BatchKind.Toggle,
            t => applicable(t) ? t.IsPrebuild ? t.Prebuild.isWarningSetted : t.Entity.warningId > 0 : null,
            Check, (t, v, c) =>
            {
                string error = Check(t, v, c);
                if (error != null) return error;
                bool on = (bool)v;
                if (t.IsPrebuild) t.Prebuild.isWarningSetted = on; // Never the separate construction/damage warningId.
                else if (on && t.Entity.warningId == 0) t.Factory.EnableEntityWarning(t.Id);
                else if (!on && t.Entity.warningId > 0) t.Factory.DisableEntityWarning(t.Id);
                return null;
            }) { GroupZh = zh, GroupEn = en, Order = 10 });
    }

    private static int TurretId(BatchTarget t)
    {
        var pool = t.Factory.defenseSystem?.turrets?.buffer;
        int id = t.Entity.turretId;
        return InPool(pool, id) && pool[id].id == id && pool[id].entityId == t.Id ? id : 0;
    }

    private static ref TurretComponent Turret(BatchTarget t) => ref t.Factory.defenseSystem.turrets.buffer[TurretId(t)];
    private static bool IsTurret(BatchTarget t) => t.IsPrebuild ? t.Desc.isTurret : TurretId(t) > 0;
    private static bool IsDisturber(BatchTarget t) => IsTurret(t) &&
        (t.IsPrebuild ? t.Desc.turretType : Turret(t).type) == ETurretType.Disturb;

    private static int DefaultTurretMask(PrefabDesc desc)
    {
        VSLayerMask mask = desc.turretVSCaps;
        // DefenseSystem.NewTurretComponent, not an all-zero vector which would disable every layer.
        if ((mask & VSLayerMask.OrbitAndSpace) == VSLayerMask.OrbitAndSpace) mask &= VSLayerMask.GroundAndAirAndSpace;
        else if (desc.turretType == ETurretType.Cannon || desc.turretType == ETurretType.LocalPlasma) mask &= VSLayerMask.CannonDefaultSetting;
        return (int)mask;
    }

    private static int TurretMask(BatchTarget t) => t.IsPrebuild ? t.Param(2, DefaultTurretMask(t.Desc)) : (int)Turret(t).vsSettings;
    private static string CheckTurret(BatchTarget t) => !IsTurret(t) ? Missing() :
        t.IsPrebuild && (!ParameterShape(t, TurretParameterCount) || (uint)TurretMask(t) > byte.MaxValue) ? Layout() : null;

    private static void PutTurretParam(BatchTarget t, int index, int value)
    {
        if (t.Prebuild.paramCount == 0)
        {
            t.SetParam(TurretParameterCount - 1, 0);
            t.Prebuild.parameters[2] = DefaultTurretMask(t.Desc);
        }
        t.SetParam(index, value);
    }

    private static void RegisterTurrets(List<BatchField> fields)
    {
        const string zh = "防御塔", en = "Turret";
        string CheckGroup(BatchTarget t, object v, BatchContext _) => CheckTurret(t) ??
            (v is int n && n >= 0 && n <= 5 ? null : Invalid()); // level0 UITurretWindow: groups 1–5 and native ungrouped 0.
        fields.Add(new BatchField("turret.group", BatchCategory.Defense, "编组", "Group", BatchKind.Choice,
            t => IsTurret(t) ? t.IsPrebuild ? t.Param(1) : (int)Turret(t).group : null, CheckGroup,
            (t, v, c) =>
            {
                string error = CheckGroup(t, v, c);
                if (error != null) return error;
                if (t.IsPrebuild) PutTurretParam(t, 1, (int)v);
                else Turret(t).SetGroup((int)v);
                return null;
            })
        {
            GroupZh = zh, GroupEn = en,
            Choices = _ => new[] { new BatchChoice(0, L("未编组", "Ungrouped")), new BatchChoice(1, "1"),
                new BatchChoice(2, "2"), new BatchChoice(3, "3"), new BatchChoice(4, "4"), new BatchChoice(5, "5") },
        });

        string[] layerZh = { "地面优先级", "低空优先级", "高空优先级", "太空优先级" };
        string[] layerEn = { "Ground priority", "Air priority", "Orbit priority", "Space priority" };
        string[] layerKey = { "ground", "air", "orbit", "space" };
        for (int i = 0; i < layerKey.Length; i++)
        {
            int shift = i * 2, mask = 3 << shift;
            bool Applicable(BatchTarget t) => IsTurret(t) &&
                (((int)(t.IsPrebuild ? t.Desc.turretVSCaps : Turret(t).vsCaps) & mask) != 0);
            string Check(BatchTarget t, object v, BatchContext _) => CheckTurret(t) ?? (!Applicable(t) ? Missing() :
                (v is int n && n >= 0 && n <= 3 && (!IsDisturber(t) || n == 0 || n == 3) ? null : Invalid()));
            fields.Add(new BatchField("turret.priority." + layerKey[i], BatchCategory.Defense, layerZh[i], layerEn[i], BatchKind.Choice,
                t => Applicable(t) ? (TurretMask(t) & mask) >> shift : null, Check, (t, v, c) =>
                {
                    string error = Check(t, v, c);
                    if (error != null) return error;
                    int updated = (TurretMask(t) & ~mask) | ((int)v << shift);
                    if (t.IsPrebuild) PutTurretParam(t, 2, updated);
                    else Turret(t).vsSettings = (VSLayerMask)updated; // Settings only; do not force a combat search.
                    return null;
                }) { GroupZh = zh, GroupEn = en, Order = 1, Choices = PriorityChoices });
        }

        fields.Add(new BatchField("turret.phase", BatchCategory.Defense, "干扰相位（秒）", "Disruption phase (s)", BatchKind.Number,
            t => IsDisturber(t) ? (t.IsPrebuild ? t.Param(3) : Turret(t).phasePos) / 60d : null,
            (t, v, c) => CheckPhase(t, v, c.History, out _), (t, v, c) =>
            {
                string error = CheckPhase(t, v, c.History, out int ticks);
                if (error != null) return error;
                if (t.IsPrebuild) PutTurretParam(t, 3, ticks);
                else Turret(t).phasePos = ticks;
                return null;
            }) { GroupZh = zh, GroupEn = en, Order = 2, Format = FormatNumber });
        Alarm(fields, "turret.alarm", BatchCategory.Defense, zh, en, IsTurret);
    }

    private static IReadOnlyList<BatchChoice> PriorityChoices(BatchTarget t)
    {
        var values = new List<BatchChoice> { new(0, L("不攻击", "Do not attack")) };
        if (!IsDisturber(t))
        {
            values.Add(new BatchChoice(1, L("低优先级", "Low priority")));
            values.Add(new BatchChoice(2, L("普通优先级", "Normal priority")));
        }
        values.Add(new BatchChoice(3, L("高优先级", "High priority")));
        return values;
    }

    private static string CheckPhase(BatchTarget t, object value, bool history, out int ticks)
    {
        ticks = 0;
        string error = CheckTurret(t);
        if (error != null) return error;
        if (!IsDisturber(t)) return Missing();
        int period = t.Desc.turretROF > 0 ? t.Desc.turretRoundInterval / t.Desc.turretROF : 0;
        if (period <= 0 || value is not double seconds || !TryRound(seconds * 60, 0, Math.Min(period, 300), out ticks) ||
            (!history && ticks % 6 != 0))
            return L("相位须在原版范围内，按 0.1 秒设置", "Use 0.1 s phase steps within the native range");
        return null;
    }

    private static bool TryRound(double value, long min, long max, out int result)
    {
        result = 0;
        double rounded = Math.Round(value);
        if (double.IsNaN(value) || double.IsInfinity(value) || rounded < min || rounded > max || rounded > int.MaxValue ||
            Math.Abs(value - rounded) > 0.00001) return false;
        result = (int)rounded;
        return true;
    }

    private static string FormatNumber(object value) => value is double number ? number.ToString("0.########", CultureInfo.InvariantCulture) : string.Empty;

    private static BattleBaseComponent BattleBase(BatchTarget t)
    {
        if (t.IsPrebuild) return null;
        var pool = t.Factory.defenseSystem?.battleBases?.buffer;
        int id = t.Entity.battleBaseId;
        var component = InPool(pool, id) ? pool[id] : null;
        return component != null && component.id == id && component.entityId == t.Id ? component : null;
    }

    private static bool IsBattleBase(BatchTarget t) => t.IsPrebuild ? t.Desc.isBattleBase : BattleBase(t) != null;

    private static int StorageSize(BatchTarget t)
    {
        if (!t.IsPrebuild)
        {
            var storage = BattleBase(t)?.storage;
            return storage != null && storage.id > 0 && storage.id == t.Entity.storageId && storage.entityId == t.Id &&
                storage.size <= (storage.grids?.Length ?? 0) ? storage.size : 0;
        }
        long slots = (long)t.Desc.storageCol * t.Desc.storageRow;
        return slots > 0 && slots <= int.MaxValue ? (int)slots : 0;
    }

    private static ModuleFighter[] Fighters(BatchTarget t)
    {
        var fleets = BattleBase(t)?.combatModule?.moduleFleets;
        return fleets != null && fleets.Length != 0 ? fleets[0].fighters : null;
    }

    private static int FighterCount(BatchTarget t) => !t.IsPrebuild ? Fighters(t)?.Length ?? 0 :
        LDB.fleets.Select(t.Desc.combatModuleFleetProtoId)?.prefabDesc?.fleetPorts?.Length ?? 0;

    private static int ConsumerId(BatchTarget t)
    {
        var pool = t.Factory.powerSystem?.consumerPool;
        int id = BattleBase(t)?.pcId ?? 0;
        return InPool(pool, id) && pool[id].id == id && pool[id].entityId == t.Id ? id : 0;
    }

    private static int BaseOffset(BatchTarget t) => t.Param(1) == 0 ? BaseCompactOffset : BaseFilteredOffset;

    private static string CheckBase(BatchTarget t)
    {
        if (!IsBattleBase(t)) return Missing();
        if (!t.IsPrebuild) return null;
        if (!ParameterShape(t, BaseParameterCount) || !t.Desc.isConstructionModule || !t.Desc.isCombatModule || !t.Desc.isPowerConsumer ||
            t.Desc.workEnergyPerTick <= 0 || t.Desc.workEnergyPerTick > int.MaxValue ||
            StorageSize(t) <= 0 || StorageSize(t) > BaseFilterCount || FighterCount(t) <= 0 || FighterCount(t) > BaseFighterCount ||
            ItemProto.kFighterGroundIds == null || ItemProto.kFighterGroundIds.Length == 0) return Layout();
        if (BaseOffset(t) == BaseFilteredOffset)
        {
            int limit = StorageComponent.itemStackCount?.Length ?? 0;
            for (int i = 0; i < StorageSize(t); i++)
                if ((uint)t.Param(BaseCompactOffset + i) >= (uint)limit) return Layout();
        }
        return null;
    }

    private static void EnsureBaseParams(BatchTarget t)
    {
        if (t.Prebuild.paramCount != 0) return;
        t.SetParam(BaseParameterCount - 1, 0);
        int[] p = t.Prebuild.parameters;
        // Defaults from CreateEntityLogicComponents, BattleBase.Init and Setup of the two modules.
        p[0] = Math.Min(10, StorageSize(t));
        p[BaseCompactOffset] = (int)t.Desc.workEnergyPerTick;
        for (int i = 1; i <= 5; i++) p[BaseCompactOffset + i] = 1;
        for (int i = 0; i < FighterCount(t); i++) p[BaseCompactOffset + BaseFighterOffset + i] = ItemProto.kFighterGroundIds[0];
    }

    private static void BaseToggle(List<BatchField> fields, string key, string zh, string en, int offset,
        Func<BattleBaseComponent, bool?> read, Action<BattleBaseComponent, bool> write)
    {
        string Check(BatchTarget t, object v, BatchContext _) => CheckBase(t) ??
            (!t.IsPrebuild && !read(BattleBase(t)).HasValue ? Missing() : v is bool ? null : Invalid());
        fields.Add(new BatchField("battle." + key, BatchCategory.Defense, zh, en, BatchKind.Toggle,
            t => !IsBattleBase(t) ? null : t.IsPrebuild ? t.Param(BaseOffset(t) + offset, 1) == 1 : read(BattleBase(t)),
            Check, (t, v, c) =>
            {
                string error = Check(t, v, c);
                if (error != null) return error;
                bool enabled = (bool)v;
                if (t.IsPrebuild)
                {
                    EnsureBaseParams(t);
                    t.SetParam(BaseOffset(t) + offset, enabled ? 1 : 0);
                }
                else write(BattleBase(t), enabled);
                return null;
            }) { GroupZh = "战场分析基站", GroupEn = "Battlefield analysis base" });
    }

    private static void RegisterBattleBase(List<BatchField> fields)
    {
        const string zh = "战场分析基站", en = "Battlefield analysis base";
        BaseToggle(fields, "auto-pick", "自动拾取", "Auto-pickup", 1, b => b.autoPickEnabled, (b, v) => b.autoPickEnabled = v);
        BaseToggle(fields, "auto-replenish", "自动补充战斗机", "Auto-replenish fighters", 2,
            b => b.combatModule?.autoReplenishFleet, (b, v) => b.combatModule.autoReplenishFleet = v);
        BaseToggle(fields, "fleet", "启用战斗编队", "Enable fleet", 3, b => b.combatModule?.moduleEnabled, (b, v) => b.combatModule.moduleEnabled = v);
        // Passive configuration only: unlike the UI click paths, do not force target scans or dispatch jobs.
        BaseToggle(fields, "auto-reconstruct", "自动重建", "Auto-reconstruct", 4,
            b => b.constructionModule?.autoReconstruct, (b, v) => b.constructionModule.autoReconstruct = v);
        BaseToggle(fields, "drones", "启用建设机", "Enable construction drones", 5,
            b => b.constructionModule?.droneEnabled, (b, v) => b.constructionModule.droneEnabled = v);
        fields.Add(new BatchField("battle.charge", BatchCategory.Defense, "充电功率（MW）", "Charge power (MW)", BatchKind.Number,
            ReadCharge, (t, v, c) => CheckCharge(t, v, c.History, out _), (t, v, c) =>
            {
                string error = CheckCharge(t, v, c.History, out int joules);
                if (error != null) return error;
                if (t.IsPrebuild)
                {
                    EnsureBaseParams(t);
                    t.SetParam(BaseOffset(t), joules);
                }
                else t.Factory.powerSystem.consumerPool[ConsumerId(t)].workEnergyPerTick = joules;
                return null;
            }) { GroupZh = zh, GroupEn = en, Format = FormatNumber });
        fields.Add(new BatchField("battle.drone-priority", BatchCategory.Defense, "建设机优先级", "Construction drone priority", BatchKind.Choice,
            t => !IsBattleBase(t) ? null : t.IsPrebuild ? t.Param(BaseOffset(t) + 6) : BattleBase(t).constructionModule?.dronePriority,
            (t, v, _) => CheckDronePriority(t, v), (t, v, _) =>
            {
                string error = CheckDronePriority(t, v);
                if (error != null) return error;
                if (t.IsPrebuild)
                {
                    EnsureBaseParams(t);
                    t.SetParam(BaseOffset(t) + 6, (int)v);
                }
                else BattleBase(t).constructionModule.ChangeDronesPriority(t.Factory, (int)v);
                return null;
            })
        {
            GroupZh = zh, GroupEn = en,
            Choices = _ => new[] { new BatchChoice(0, L("均衡", "Balanced")), new BatchChoice(1, L("建造优先", "Build first")),
                new BatchChoice(2, L("修理优先", "Repair first")) },
        });
        string CheckSlots(BatchTarget t, object v, BatchContext _) => CheckBase(t) ??
            (StorageSize(t) <= 0 ? Missing() : v is int n && n >= 0 && n <= StorageSize(t) ? null : Invalid());
        fields.Add(new BatchField("battle.storage-open", BatchCategory.Defense, "自动化可用箱格", "Automation storage slots", BatchKind.Integer,
            t => IsBattleBase(t) && StorageSize(t) > 0 ? StorageSize(t) -
                (t.IsPrebuild ? t.Param(0, Math.Min(10, StorageSize(t))) : BattleBase(t).storage.bans) : null,
            CheckSlots, (t, v, c) =>
            {
                string error = CheckSlots(t, v, c);
                if (error != null) return error;
                int bans = StorageSize(t) - (int)v;
                if (t.IsPrebuild) { EnsureBaseParams(t); t.SetParam(0, bans); }
                else BattleBase(t).storage.SetBans(bans);
                return null;
            }) { GroupZh = zh, GroupEn = en });

        for (int i = 0; i < BaseFilterCount; i++)
        {
            int slot = i, first = i / 10 * 10 + 1;
            fields.Add(new BatchField("battle.filter." + slot, BatchCategory.Defense, $"箱格 {slot + 1}", $"Slot {slot + 1}", BatchKind.Item,
                t => ReadFilter(t, slot), (t, v, _) => CheckFilter(t, v, slot), (t, v, _) => WriteFilter(t, v, slot))
            { GroupZh = $"基站箱格 {first}–{first + 9}", GroupEn = $"Base storage {first}–{first + 9}", Order = 10 + i });
        }
        for (int i = 0; i < BaseFighterCount; i++)
        {
            int slot = i;
            fields.Add(new BatchField("battle.fighter." + slot, BatchCategory.Defense, $"机位 {slot + 1}", $"Fighter port {slot + 1}", BatchKind.Choice,
                t => ReadFighter(t, slot), (t, v, c) => CheckFighter(t, v, c.History, slot), (t, v, c) =>
                {
                    string error = CheckFighter(t, v, c.History, slot);
                    if (error != null) return error;
                    if (t.IsPrebuild)
                    {
                        EnsureBaseParams(t);
                        t.SetParam(BaseOffset(t) + BaseFighterOffset + slot, (int)v);
                    }
                    else Fighters(t)[slot].itemId = (int)v; // Empty, unlaunched port only, never fleet commands or replenishment.
                    return null;
                })
            { GroupZh = "基站战斗机位", GroupEn = "Base fighter ports", Order = 10 + i, Choices = _ => FighterChoices() });
        }
    }

    private static object ReadCharge(BatchTarget t)
    {
        if (!IsBattleBase(t)) return null;
        if (t.IsPrebuild)
        {
            long raw = t.Prebuild.paramCount == 0 ? t.Desc.workEnergyPerTick : t.Param(BaseOffset(t));
            return raw * 0.00006d;
        }
        int id = ConsumerId(t);
        return id > 0 ? t.Factory.powerSystem.consumerPool[id].workEnergyPerTick * 0.00006d : null;
    }

    private static string CheckCharge(BatchTarget t, object value, bool history, out int joules)
    {
        joules = 0;
        string error = CheckBase(t);
        if (error != null) return error;
        if (!t.IsPrebuild && ConsumerId(t) == 0) return Missing();
        long standard = t.Desc.workEnergyPerTick;
        if (standard <= 0 || standard > int.MaxValue) return Invalid();
        // UIBattleBaseWindow bounds use integer J/tick division, and its level0 slider has whole-number steps.
        long min = standard / 2 / 5000 * 5000, max = standard * 5 / 5000 * 5000;
        if (value is not double mw || !TryRound(mw / 0.00006d, min, max, out joules) || (!history && joules % 5000 != 0))
            return L("充电功率须为原版范围内的 0.3 MW 档位", "Use 0.3 MW steps within the native charge range");
        return null;
    }

    private static string CheckDronePriority(BatchTarget t, object value)
    {
        string error = CheckBase(t);
        if (error != null) return error;
        if (value is not int priority || priority < 0 || priority > 2) return Invalid();
        if (t.IsPrebuild) return null;
        var module = BattleBase(t).constructionModule;
        var drones = t.Factory.constructionSystem?.drones;
        if (module == null || drones?.buffer == null || drones.cursor > drones.buffer.Length) return Missing();
        if (module.dronePriority == priority) return null;
        // ConstructionSystem.OnDronePriorityChange cancels existing jobs in precisely these cases.
        // Refuse rather than turning a settings edit into a recall command.
        for (int id = 1; id < drones.cursor; id++)
        {
            ref var d = ref drones.buffer[id];
            if (d.id != id || d.owner != module.id || d.priority == priority || (d.stage != 2 && d.stage != 3)) continue;
            if ((priority == 1 && d.targetObjectId > 0) || (priority == 2 &&
                (d.targetObjectId < 0 || d.nextTarget1ObjectId < 0 || d.nextTarget2ObjectId < 0 || d.nextTarget3ObjectId < 0)))
                return L("优先级会中断在途施工或修理任务", "Changing priority would interrupt an active build or repair job");
        }
        return null;
    }

    private static object ReadFilter(BatchTarget t, int slot)
    {
        if (!IsBattleBase(t) || slot >= StorageSize(t)) return null;
        if (t.IsPrebuild) return BaseOffset(t) == BaseFilteredOffset ? t.Param(BaseCompactOffset + slot) : 0;
        var storage = BattleBase(t).storage;
        return slot < (storage.grids?.Length ?? 0) ? storage.grids[slot].filter : null;
    }

    private static string CheckFilter(BatchTarget t, object value, int slot)
    {
        string error = CheckBase(t);
        if (error != null) return error;
        if (ReadFilter(t, slot) == null) return Missing();
        if (value is not int item || item < 0 || (item != 0 &&
            (!InPool(StorageComponent.itemStackCount, item) || StorageComponent.itemStackCount[item] <= 0 || LDB.items.Select(item) == null)))
            return Invalid();
        if (!t.IsPrebuild)
        {
            var storage = BattleBase(t).storage;
            if (storage.type != EStorageType.Default && storage.type != EStorageType.Filtered) return Missing();
            ref var grid = ref storage.grids[slot];
            if (item != 0 && grid.count > 0 && grid.itemId != item)
                return L("箱格内有不同物品", "The slot contains a different item");
        }
        else if (item != 0 && BaseOffset(t) == BaseCompactOffset)
        {
            int used = BaseFighterOffset + FighterCount(t);
            for (int i = used; i < StorageSize(t); i++)
                if (t.Param(BaseCompactOffset + i) != 0) return Layout(); // Don't activate or erase unexplained dormant values.
        }
        return null;
    }

    private static string WriteFilter(BatchTarget t, object value, int slot)
    {
        string error = CheckFilter(t, value, slot);
        if (error != null || Equals(ReadFilter(t, slot), value)) return error;
        int item = (int)value;
        if (t.IsPrebuild)
        {
            EnsureBaseParams(t);
            int count = BaseFighterOffset + FighterCount(t);
            int size = StorageSize(t);
            if (BaseOffset(t) == BaseCompactOffset)
            {
                // The base's wire format relocates all other settings when any filter is active.
                // Move their exact values (and only the known ranges) before exposing a filter value.
                t.SetParam(1, 9);
                int[] p = t.Prebuild.parameters;
                Array.Copy(p, BaseCompactOffset, p, BaseFilteredOffset, count);
                Array.Clear(p, BaseCompactOffset, size);
                p[BaseCompactOffset + slot] = item;
            }
            else
            {
                t.SetParam(BaseCompactOffset + slot, item);
                int[] p = t.Prebuild.parameters;
                for (int i = 0; i < size; i++) if (p[BaseCompactOffset + i] != 0) return null;
                Array.Copy(p, BaseFilteredOffset, p, BaseCompactOffset, count);
                p[1] = 0;
            }
        }
        else
        {
            var storage = BattleBase(t).storage;
            if (item > 0) storage.type = EStorageType.Filtered;
            storage.SetFilter(slot, item);
            if (item == 0)
            {
                bool any = false;
                for (int i = 0; i < storage.size; i++) any |= storage.grids[i].filter != 0;
                if (!any) storage.type = EStorageType.Default;
            }
            storage.NotifyStorageChange();
        }
        return null;
    }

    private static object ReadFighter(BatchTarget t, int slot)
    {
        if (!IsBattleBase(t) || slot >= FighterCount(t) || slot >= (t.Factory.gameData?.history?.groundFleetPortCount ?? 0)) return null;
        return t.IsPrebuild ? t.Param(BaseOffset(t) + BaseFighterOffset + slot, DefaultFighter()) : Fighters(t)[slot].itemId;
    }

    private static int DefaultFighter() => ItemProto.kFighterGroundIds?.Length > 0 ? ItemProto.kFighterGroundIds[0] : 0;

    private static IReadOnlyList<BatchChoice> FighterChoices()
    {
        var choices = new List<BatchChoice>();
        foreach (int id in ItemProto.kFighterGroundIds ?? Array.Empty<int>())
        {
            ItemProto p = LDB.items.Select(id);
            if (p != null) choices.Add(new BatchChoice(id, p.name, p.iconSprite));
        }
        return choices;
    }

    private static string CheckFighter(BatchTarget t, object value, bool history, int slot)
    {
        string error = CheckBase(t);
        if (error != null) return error;
        if (ReadFighter(t, slot) == null) return L("战斗机位不存在或未解锁", "Fighter port unavailable or locked");
        if (value is not int item || (!(history && item == 0) &&
            (ItemProto.kFighterGroundIds == null || Array.IndexOf(ItemProto.kFighterGroundIds, item) < 0 || LDB.items.Select(item) == null)))
            return Invalid();
        if (!t.IsPrebuild)
        {
            var fleet = BattleBase(t).combatModule.moduleFleets[0];
            ref var port = ref fleet.fighters[slot];
            if (port.count != 0 || port.craftId != 0 || fleet.fleetId != 0 || fleet.inCommand)
                return L("机位已有战斗机或编队正在执行任务", "Port occupied or fleet on a mission");
        }
        return null;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BlueprintPlus.Core;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.BatchSettings;

/// <summary>Ephemeral identity of an observed object. Id may move only on its native completion event.</summary>
internal sealed class BatchTarget
{
    internal readonly PlanetFactory Factory;
    internal readonly Player Player;
    internal readonly int ItemId, ModelIndex;
    internal readonly PrefabDesc Desc;
    private readonly Vector3 _pos;
    private readonly Quaternion _rot;
    internal int Id { get; private set; }
    private bool _retired;

    private BatchTarget(PlanetFactory f, Player player, int id, int proto, int model, Vector3 pos, Quaternion rot, PrefabDesc desc)
    {
        Factory = f; Player = player; Id = id; ItemId = proto; ModelIndex = model; _pos = pos; _rot = rot; Desc = desc;
    }

    internal bool IsPrebuild => Id < 0;
    internal ref EntityData Entity => ref Factory.entityPool[Id];
    internal ref PrebuildData Prebuild => ref Factory.prebuildPool[-Id];
    internal BatchState State => !IsPrebuild ? BatchState.Built : Prebuild.itemRequired > 0 ? BatchState.White : BatchState.Green;

    internal bool IsLive
    {
        get
        {
            if (_retired || !TryRead(Factory, Id, out int proto, out int model, out Vector3 pos, out Quaternion rot)) return false;
            return ItemId == proto && ModelIndex == model && (_pos - pos).sqrMagnitude < 0.0001f &&
                Mathf.Abs(Quaternion.Dot(_rot, rot)) > 0.9999f;
        }
    }

    internal int Param(int index, int fallback = 0)
    {
        ref var p = ref Prebuild;
        return index >= 0 && p.parameters != null && index < p.paramCount && index < p.parameters.Length ? p.parameters[index] : fallback;
    }

    internal void SetParam(int index, int value)
    {
        if (index < 0 || index >= 65536) throw new ArgumentOutOfRangeException(nameof(index));
        ref var p = ref Prebuild;
        int length = Math.Max(index + 1, Math.Max(p.paramCount, p.parameters?.Length ?? 0));
        if (length > 65536) throw new InvalidOperationException("invalid prebuild parameter length");
        var copy = new int[length];
        if (p.parameters != null) Array.Copy(p.parameters, copy, p.parameters.Length);
        copy[index] = value;
        p.parameters = copy;
        p.paramCount = Math.Max(p.paramCount, index + 1);
    }

    private static bool TryRead(PlanetFactory f, int id, out int proto, out int model, out Vector3 pos, out Quaternion rot)
    {
        proto = model = 0; pos = default; rot = default;
        if (f == null || id == 0 || id == int.MinValue) return false;
        if (id > 0)
        {
            if (id >= f.entityCursor || id >= (f.entityPool?.Length ?? 0)) return false;
            ref var e = ref f.entityPool[id];
            if (e.id != id) return false;
            proto = e.protoId; model = e.modelIndex; pos = e.pos; rot = e.rot;
        }
        else
        {
            int index = -id;
            if (index >= f.prebuildCursor || index >= (f.prebuildPool?.Length ?? 0)) return false;
            ref var p = ref f.prebuildPool[index];
            if (p.id != index || p.isDestroyed || p.itemRequired < 0) return false;
            proto = p.protoId; model = p.modelIndex; pos = p.pos; rot = p.rot;
        }
        return proto > 0 && !float.IsNaN(pos.sqrMagnitude) && !float.IsInfinity(pos.sqrMagnitude);
    }

    private sealed class Observed
    {
        internal readonly Dictionary<int, WeakReference<BatchTarget>> Targets = new();
        internal int SweepAt = 256;
    }

    private static ConditionalWeakTable<PlanetFactory, Observed> _observed = new();
    internal static bool Installed { get; private set; }

    internal static BatchTarget Capture(PlanetFactory f, Player player, int id)
    {
        if (!Installed || !TryRead(f, id, out int proto, out int model, out Vector3 pos, out Quaternion rot)) return null;
        PrefabDesc desc = LDB.models.Select(model)?.prefabDesc ?? LDB.items.Select(proto)?.prefabDesc;
        if (desc == null) return null;
        Observed state = _observed.GetValue(f, _ => new Observed());
        lock (state)
        {
            if (state.Targets.Count >= state.SweepAt)
            {
                foreach (int key in state.Targets.Where(pair => !pair.Value.TryGetTarget(out _)).Select(pair => pair.Key).ToArray())
                    state.Targets.Remove(key);
                state.SweepAt = Math.Max(256, state.Targets.Count * 2);
            }
            if (state.Targets.TryGetValue(id, out var weak) && weak.TryGetTarget(out BatchTarget current))
            {
                if (current.IsLive && current.Player == player) return current;
                current._retired = true; // Once replaced, an older observation must not become live again.
            }
            var next = new BatchTarget(f, player, id, proto, model, pos, rot, desc);
            state.Targets[id] = new WeakReference<BatchTarget>(next);
            return next;
        }
    }

    private static void Retire(PlanetFactory factory, int id)
    {
        if (!_observed.TryGetValue(factory, out Observed state)) return;
        lock (state)
        {
            if (state.Targets.TryGetValue(id, out var weak) && weak.TryGetTarget(out BatchTarget target)) target._retired = true;
            state.Targets.Remove(id);
        }
    }

    private static void EntityAdded(PlanetFactory __instance, int __result) => Retire(__instance, __result);
    private static void PrebuildAdded(PlanetFactory __instance, int __result) => Retire(__instance, -__result);
    private static void EntityRemoved(PlanetFactory __instance, int __0) => Retire(__instance, __0);
    private static void PrebuildRemoved(PlanetFactory __instance, int __0) => Retire(__instance, -__0);
    private static void EntityUpgraded(PlanetFactory __instance, int __0) => Retire(__instance, __0);

    private static void FollowBuild(PlayerAction_Build __instance, int __0, int __1)
    {
        PlanetFactory f = __instance?.factory;
        if (f == null || __0 >= 0 || __1 <= 0 || !_observed.TryGetValue(f, out Observed state)) return;
        lock (state)
        {
            if (!state.Targets.TryGetValue(__0, out var weak) || !weak.TryGetTarget(out BatchTarget target) || !target.IsLive) return;
            if (!TryRead(f, __1, out int proto, out int model, out Vector3 pos, out Quaternion rot) || proto != target.ItemId ||
                model != target.ModelIndex || (pos - target._pos).sqrMagnitude >= 0.0001f || Mathf.Abs(Quaternion.Dot(rot, target._rot)) <= 0.9999f) return;
            state.Targets.Remove(__0);
            if (state.Targets.TryGetValue(__1, out var old) && old.TryGetTarget(out BatchTarget replaced) && replaced != target)
                replaced._retired = true;
            target.Id = __1;
            state.Targets[__1] = weak;
        }
    }

    internal static void Install(Harmony harmony)
    {
        if (!RuntimeState.WorldEditsAllowed) return;
        try
        {
            void Add(Type type, string original, string patch, bool before = false)
            {
                var method = AccessTools.Method(type, original) ?? throw new MissingMethodException(type.Name, original);
                var entry = new HarmonyMethod(AccessTools.Method(typeof(BatchTarget), patch));
                if (before) harmony.Patch(method, prefix: entry);
                else harmony.Patch(method, postfix: entry);
            }
            Add(typeof(PlanetFactory), "AddEntityData", nameof(EntityAdded));
            Add(typeof(PlanetFactory), "AddPrebuildData", nameof(PrebuildAdded));
            Add(typeof(PlanetFactory), nameof(PlanetFactory.RemoveEntityWithComponents), nameof(EntityRemoved), true);
            Add(typeof(PlanetFactory), nameof(PlanetFactory.RemovePrebuildWithComponents), nameof(PrebuildRemoved), true);
            Add(typeof(PlanetFactory), nameof(PlanetFactory.UpgradeEntityWithComponents), nameof(EntityUpgraded), true);
            Add(typeof(PlayerAction_Build), nameof(PlayerAction_Build.NotifyBuilt), nameof(FollowBuild));
            Installed = true;
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Batch settings disabled: building lifecycle hook failed: " + e);
            Installed = false;
        }
    }

    internal static void Reset()
    {
        Installed = false;
        _observed = new ConditionalWeakTable<PlanetFactory, Observed>();
    }
}

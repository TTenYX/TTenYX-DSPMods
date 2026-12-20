using System;
using System.Collections.Generic;
using System.IO;

namespace ItemExchanger;

/// <summary>
/// Per-save shared point pool and the set of monitor entities that have opted in.
/// DSPModSave calls Export/Import on the plugin; IntoOtherSave resets this state.
/// </summary>
internal static class ExchangeSaveData
{
    private const ushort DataVersion = 1;
    private const int MaxSavedMonitors = 1_000_000;
    // MonitorComponent.InternalUpdate runs on worker threads in the normal
    // multithreaded front-end. All pool reads/updates are serialized here.
    private static readonly object Gate = new object();

    private static long _balance;
    public static long Balance
    {
        get
        {
            lock (Gate)
            {
                return _balance;
            }
        }
        private set
        {
            _balance = value;
        }
    }
    private static readonly HashSet<long> EnabledMonitors = new HashSet<long>();

    public static long MakeKey(int planetId, int entityId)
    {
        return ((long)(uint)planetId << 32) | (uint)entityId;
    }

    public static int EnabledCount
    {
        get
        {
            lock (Gate)
            {
                return EnabledMonitors.Count;
            }
        }
    }

    public static bool IsEnabled(int planetId, int entityId)
    {
        lock (Gate)
        {
            return EnabledMonitors.Contains(MakeKey(planetId, entityId));
        }
    }

    public static bool SetEnabled(int planetId, int entityId, bool enabled)
    {
        long key = MakeKey(planetId, entityId);
        lock (Gate)
        {
            return enabled ? EnabledMonitors.Add(key) : EnabledMonitors.Remove(key);
        }
    }

    public static void Forget(int planetId, int entityId)
    {
        lock (Gate)
        {
            EnabledMonitors.Remove(MakeKey(planetId, entityId));
        }
    }

    public static void AddBalance(long delta)
    {
        if (delta > 0L)
        {
            lock (Gate)
            {
                Balance = PointRules.AddBalanceSaturating(Balance, delta);
            }
        }
    }

    public static bool TrySpend(long cost)
    {
        if (cost <= 0L)
        {
            return false;
        }
        lock (Gate)
        {
            if (Balance < cost)
            {
                return false;
            }
            Balance -= cost;
            return true;
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            Balance = 0L;
            EnabledMonitors.Clear();
        }
    }

    public static void Export(BinaryWriter w)
    {
        lock (Gate)
        {
            w.Write(DataVersion);
            w.Write(Balance);
            List<long> keys = new List<long>(EnabledMonitors);
            keys.Sort();
            w.Write(keys.Count);
            foreach (long key in keys)
            {
                w.Write(key);
            }
        }
    }

    public static void Import(BinaryReader r)
    {
        Reset();
        ushort version = r.ReadUInt16();
        if (version != DataVersion)
        {
            ItemExchangerPlugin.Log?.LogWarning($"ItemExchanger: unknown save data version {version}; reset to defaults.");
            return;
        }

        long balance = r.ReadInt64();
        int count = r.ReadInt32();
        if (count < 0 || count > MaxSavedMonitors)
        {
            ItemExchangerPlugin.Log?.LogWarning($"ItemExchanger: invalid saved monitor count {count}; reset to defaults.");
            return;
        }

        HashSet<long> loaded = new HashSet<long>();
        for (int i = 0; i < count; i++)
        {
            loaded.Add(r.ReadInt64());
        }

        lock (Gate)
        {
            Balance = balance < 0L ? 0L : balance;
            EnabledMonitors.Clear();
            EnabledMonitors.UnionWith(loaded);
        }
    }
}

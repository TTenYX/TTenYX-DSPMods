using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace DarkFogWorkshop
{
    public static partial class DarkFogWorkshopPatch
    {
        // 只有主线程管理这份列表。工作线程在结算矩阵时只读本塔的授权。
        private static readonly List<Refill> refills = new List<Refill>();

        private sealed class Refill
        {
            internal PlanetTransport Owner;
            internal StationComponent Station;
            internal StationStore[] Storage;
            internal int Id, Entity, Item;
            internal long LastTick;
            internal int Remainder;
            internal bool Unavailable;

            internal bool Matches()
            {
                var factory = Owner.factory;
                var data = Owner.gameData;
                var pool = Owner.stationPool;
                return Station.storage == Storage && Station.id == Id && Station.entityId == Entity
                    && Storage[0].itemId == Item && IsMetadataExchangeEligible(Station)
                    && pool != null && Id < Owner.stationCursor && Id < pool.Length && pool[Id] == Station
                    && factory != null && factory.transport == Owner && data?.factories != null
                    && (uint)factory.index < (uint)data.factories.Length && factory.index < data.factoryCount
                    && data.factories[factory.index] == factory;
            }
        }

        internal static bool IsMetadataExchangeEligible(StationComponent station)
        {
            var slots = station?.storage;
            return slots != null && slots.Length != 0 && !station.isCollector && !station.isVeinCollector
                && slots[0].localLogic == ELogisticStorage.None && IsScienceMatrix(slots[0].itemId);
        }

        internal static bool IsMetadataExchangeEnabled(StationComponent station) => station != null
            && states.TryGetValue(station, out var state) && state.Authorization?.Matches() == true;

        internal static bool MetadataUnavailable(StationComponent station) => station != null
            && states.TryGetValue(station, out var state) && state.Authorization?.Unavailable == true;

        internal static void SetMetadataExchangeEnabled(StationComponent station, bool enabled, PlanetTransport owner = null)
            => SetRefill(station, enabled, owner, GameMain.data, enabled ? GameMain.gameTick : 0L);

        internal static void SetRefill(StationComponent station, bool enabled, PlanetTransport owner, GameData data, long tick)
        {
            if (station == null) return;
            if (states.TryGetValue(station, out var previous) && previous.Authorization != null)
            {
                refills.Remove(previous.Authorization);
                previous.Authorization = null;
            }
            if (!enabled || owner == null || station.id <= 0 || station.entityId <= 0
                || owner.gameData == null || owner.gameData != data || !IsMetadataExchangeEligible(station)) return;
            var grant = new Refill
            {
                Owner = owner, Station = station, Storage = station.storage, Item = station.storage[0].itemId,
                Id = station.id, Entity = station.entityId, LastTick = tick
            };
            if (!grant.Matches()) return;
            states.GetValue(station, NewState).Authorization = grant;
            refills.Add(grant);
        }

        // 改物品、清槽后又选回同一物品也不能恢复之前的授权。即使同一暂停帧内操作也生效。
        [HarmonyPostfix, HarmonyPatch(typeof(PlanetTransport), nameof(PlanetTransport.SetStationStorage))]
        internal static void StorageChanged(PlanetTransport __instance, int stationId, int storageIdx)
        {
            var pool = __instance.stationPool;
            if (pool == null || stationId <= 0 || stationId >= pool.Length || storageIdx < 0) return;
            var station = pool[stationId];
            if (station == null || !states.TryGetValue(station, out var state)) return;
            var slots = station.storage;
            if (slots == null || storageIdx >= slots.Length) return;
            if (storageIdx == 0 && state.Authorization != null && !state.Authorization.Matches())
                SetMetadataExchangeEnabled(station, false);
            if (state.Outputs == null) return;
            if (slots != state.Storage || state.MatrixId != slots[0].itemId)
            {
                state.Outputs = null;
                state.Storage = null;
                state.Fraction = 0;
            }
            else if (storageIdx > 0 && storageIdx <= state.LastOutput && state.Outputs[storageIdx].Item != slots[storageIdx].itemId)
            {
                state.Outputs[storageIdx] = default;
            }
        }

        [HarmonyPrefix, HarmonyPatch(typeof(PlanetTransport), nameof(PlanetTransport.RemoveStationComponent))]
        internal static void ForgetStation(PlanetTransport __instance, int id)
        {
            var pool = __instance.stationPool;
            if (pool == null || id <= 0 || id >= pool.Length || pool[id] == null) return;
            var station = pool[id];
            SetMetadataExchangeEnabled(station, false);
            states.Remove(station);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(GameMain), nameof(GameMain.Begin))]
        private static void OnGameBegin() => ResetSession();

        [HarmonyPrefix, HarmonyPatch(typeof(GameMain), nameof(GameMain.End))]
        private static void OnGameEnd() => ResetSession();

        internal static void ResetSession()
        {
            refills.Clear();
            states = new ConditionalWeakTable<StationComponent, State>();
        }

        // 由 GameMain.FixedUpdate 在每次逻辑帧调用，等待物流工作线程全部完成后再进入。
        // 一次只记当前帧，跳帧、暂停、读档、先关闭后重开均不补扣。整数余数避免 600/3600 漂移。
        [HarmonyPostfix, HarmonyPatch(typeof(GameLogic), nameof(GameLogic.LogicFrame))]
        internal static void RefillAfterLogicFrame()
        {
            if (refills.Count == 0 || !GameMain.isRunning || GameMain.isPaused || DSPGame.IsMenuDemo
                || GameMain.gameScenario?.propertyLogic == null) return;
            var data = GameMain.data;
            var properties = DSPGame.propertySystem;
            if (data?.gameDesc == null || data.history?.propertyData == null || properties == null) return;
            AdvanceRefills(data, properties, GameMain.gameTick, ModConfig.MetadataMatrixPerMinute.Value);
        }

        internal static void AdvanceRefills(GameData data, PropertySystem properties, long tick, int rate)
        {
            if (tick <= 0 || rate <= 0) return;
            long seed = data.GetClusterSeedKey();
            for (int i = refills.Count - 1; i >= 0; --i)
            {
                var grant = refills[i];
                try
                {
                    if (grant.Owner.gameData != data || !grant.Matches())
                    {
                        SetMetadataExchangeEnabled(grant.Station, false);
                        continue;
                    }
                    long elapsed = tick - grant.LastTick;
                    grant.LastTick = tick;
                    if (elapsed <= 0) continue;
                    lock (grant.Storage)
                    {
                        if (!grant.Matches())
                        {
                            SetMetadataExchangeEnabled(grant.Station, false);
                            continue;
                        }
                        ref var matrix = ref grant.Storage[0];
                        int space = FreeSpace(in matrix);
                        if (space == 0)
                        {
                            grant.Remainder = 0;
                            grant.Unavailable = false;
                            continue;
                        }
                        int points = grant.Remainder + rate;
                        int due = points / TicksPerMinute;
                        grant.Remainder = points % TicksPerMinute;
                        if (due == 0) continue; // 不足一颗时不遍历账号星区账本。
                        // 每塔实际支付前重新读取原版可用额，上一塔已付的部分不能再用。
                        long available = properties.GetItemAvaliableProperty(seed, grant.Item);
                        int take = (int)Math.Min(available, Math.Min(due, space));
                        grant.Unavailable = available <= take;
                        if (take < due) grant.Remainder = 0;
                        if (take <= 0) continue;
                        if (properties.GetItemConsumption(seed, grant.Item) > int.MaxValue - take
                            || data.history.propertyData.GetItemConsumption(grant.Item) > int.MaxValue - take)
                            throw new InvalidOperationException("Metadata consumption counter is full");
                        properties.AddItemConsumption(seed, grant.Item, take);
                        data.history.AddPropertyItemConsumption(grant.Item, take, banAchievement: true);
                        matrix.count += take;
                        if (take == space) grant.Remainder = 0;
                    }
                }
                catch (Exception e)
                {
                    // 任何记账异常都撤销本塔授权，避免下一帧重复提交不确定的扣款。
                    SetMetadataExchangeEnabled(grant.Station, false);
                    DarkFogWorkshop.Log.LogError($"[元数据] 塔{grant.Id} 已停止补仓：{e}");
                }
            }
        }
    }
}

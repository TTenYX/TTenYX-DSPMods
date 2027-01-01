using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using BepInEx.Configuration;
using DarkFogWorkshop;
using static DarkFogWorkshop.DarkFogWorkshopPatch;

// 不启动 Unity。使用真实程序集的纯数据类，账号、星区、配置全部为临时夹具。
internal static class Checks
{
    private static int passed;
    private static readonly int[] products = new int[12000], consumed = new int[12000];
    private static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        Console.WriteLine("PASS " + message);
        passed++;
    }

    private static StationComponent Tower(int matrixId, int stock, params int[] outputs)
    {
        var tower = Blank<StationComponent>();
        tower.id = 1;
        tower.entityId = 88;
        var slots = tower.storage = new StationStore[1 + outputs.Length];
        slots[0] = new StationStore { itemId = matrixId, count = stock, max = 100000, localLogic = ELogisticStorage.Demand };
        for (int i=0; i<outputs.Length; ++i)
            slots[i+1] = new StationStore { itemId = outputs[i], max = 100000 };
        return tower;
    }

    private static void Run(StationComponent tower, int frames, double rate)
    {
        for (int i = 0; i < frames; ++i)
            Settle(tower, tower.storage, rate, products, consumed, i, false);
    }

    private static void Accounting()
    {
        var t = Tower(6001, 5000, 5206, 5205);
        Run(t, 3600, 108000);
        Check(t.storage[0].count == 680 && consumed[6001] == 4320, "15x: 4320 matrices charged and registered");
        Check(t.storage[1].count == 2160 && t.storage[2].count == 360 && products[5206] == 2160 && products[5205] == 360,
            "15x: 2160 fragments, 360 cores and matching statistics");
        t = Tower(6001, 5000, 5206, 5205, 5201);
        t.storage[3].max = 0;
        Run(t, 3600, 7200);
        Check(t.storage[0].count == 4712 && t.storage[1].count == 144 && t.storage[2].count == 24 && t.storage[3].count == 0,
            "default preview: two open slots, 288 in, 144 + 24 out");
        t.storage[1].max = 144;
        t.storage[2].max = 24;
        Run(t, 3600, 7200);
        Check(t.storage[0].count == 4712, "full slots charge nothing");
        t.storage[1].max = 1000;
        Run(t, 24, 7200);
        Check(t.storage[0].count == 4712, "no backfill after full slots");
        t.storage[0].count = 0;
        Run(t, 3000, 7200);
        t.storage[0].count = 1;
        Run(t, 1, 7200);
        Check(t.storage[1].count == 145 && t.storage[0].count == 0, "starvation freezes existing progress");
        t = Tower(6001, 0, 5206);
        Run(t, 2000, 7200);
        t.storage[0].count = 10;
        Run(t, 24, 7200);
        Check(t.storage[0].count == 10 && t.storage[1].count == 0, "no free credit on resupply");
        t = Tower(6001, 100, 5206, 5205);
        ModConfig.AccumulatePartialPoints.Value = false;
        Run(t, 10, 108000);
        Check(t.storage[0].count == 90 && t.storage[1].count == 0 && t.storage[2].count == 0, "strict mode keeps neither matrix nor output fractions");
        ModConfig.AccumulatePartialPoints.Value = true;
        t = Tower(6001, 100, 5205);
        Run(t, 125, 7200);
        t.storage[1].itemId = 5206;
        Run(t, 1, 7200);
        Check(t.storage[1].count == 0, "changing output type clears paid slot credit");
        t = Tower(6001, 100, 5205);
        Run(t, 149, 7200);
        t.storage[0].itemId = 6002;
        Run(t, 50, 7200);
        Check(t.storage[1].count == 0 && t.storage[0].count == 94, "changing matrix clears all progress");
        t = Tower(6001, 100, 5206, 5202, 5204);
        Run(t, 3600, 7200);
        Check(t.storage[1].count == 33 && t.storage[2].count == 16 && t.storage[3].count == 16, "three equal shares, no first-slot bias");
        t = Tower(6001, 10000, 5206);
        Run(t, 1, 18000000);
        Check(t.storage[1].count == 100 && t.storage[0].count == 9900, "per-frame output not clipped to 64 units");
        t = Tower(6001, 100, 5206);
        Run(t, 24, 7200);
        ModConfig.ElectromagneticMatrixPoints.Value = 1;
        Run(t, 1, 7200);
        Check(t.storage[0].count == 98, "lowering price does not turn old time into a sudden batch");
        ModConfig.ElectromagneticMatrixPoints.Value = 50;
        t = Tower(6001, 10, 5206);
        for (int i=0;i<10;i++)
        {
            t.storage[0].count = 1;
            Run(t,1,108000);
        }
        Check(t.storage[1].count == 6, "trickle supply retains sub-matrix time after exact last payment");
        t = Tower(6001, 200, 5206);
        t.storage[1].max = 2;
        Run(t,1,1e20);
        Check(t.storage[0].count == 198 && t.storage[1].count == 2, "extreme rates bounded before conversion to integer");
        t = Tower(6001, 100, 0,0,0,0,0,0,0,0,5206);
        Run(t, 25, 7200);
        Check(t.storage[0].count == 100, "default limit ignores slot 10");
        ModConfig.OutputSlotLimit.Value = 20;
        Run(t, 25, 7200);
        Check(t.storage[9].count == 1, "expanded output follows both configured and real length");
        ModConfig.OutputSlotLimit.Value = 6;
        t = Tower(6001, 100, 5206);
        t.storage[0].inc = 400;
        Run(t, 100, 7200);
        Check(t.storage[1].count == 5 && t.storage[0].count == 96 && t.storage[0].inc == 384, "level 4 yields 25% more, input inc retained");
        for (int n=1; n<=60; n++) for (int inc=0; inc<=n*10; inc++) for (int take=1; take<=n; take++)
        {
            var store = new StationStore { count=n, inc=inc };
            ConsumeMatrixWithInc(ref store, take);
            int expected = inc - inc/n * take - Math.Max(0, inc%n - (n-take));
            if (store.count != n-take || store.inc != expected) throw new Exception("split_inc_level");
        }
        Check(true, "split_inc_level: all legal inputs up to 60 matrices");
    }

    private static void BatchCases()
    {
        const double oneWhite = 3000 * 3600;
        var t = Tower(6006, 500, 5206);
        var s = t.storage;
        s[1].max = 5000;
        s[1].count = 4999;
        int paid = consumed[6006], delivered = products[5206];
        Run(t, 20, 1e9);
        Check(s[0].count == 500 && s[1].count == 4999 && consumed[6006] == paid && products[5206] == delivered,
            "one space does not consume a full high-speed batch");
        s[1].count = 4940;
        s[1].remoteOrder = 1;
        Run(t, 1, oneWhite);
        Check(s[0].count == 500 && s[1].count == 4940, "one inbound item leaves only 59 of 60 required spaces");
        s[1].remoteOrder = 0;
        Run(t, 1, oneWhite);
        Check(s[0].count == 499 && s[1].count == 5000 && consumed[6006] == paid+1 && products[5206] == delivered+60,
            "exact fit after cancellation: one universe matrix pays for 60 fragments");

        t = Tower(6006, 1, 5206);
        s = t.storage;
        s[1].max = 500;
        ModConfig.ExchangeFactor.Value = 0.1;
        Run(t, 3, oneWhite);
        Check(s[0].count == 1 && s[1].count == 0, "600 per batch exceeds total capacity 500: no partial payment");
        s[1].max = 600;
        Run(t, 1, oneWhite);
        Check(s[0].count == 0 && s[1].count == 600, "raising capacity to 600 unblocks the exact batch");
        ModConfig.ExchangeFactor.Value = 1;

        t = Tower(6006, 10, 5206, 5205);
        s = t.storage;
        s[1].max = 1;
        Run(t, 1, oneWhite);
        Check(s[0].count == 9 && s[1].count == 0 && s[2].count == 10,
            "oversized fragment slot does not stop or tax the core slot");

        t = Tower(6001, 100, 5205);
        s = t.storage;
        s[1].max = 1;
        Run(t, 1, 550*3600);
        Check(s[0].count == 94 && s[1].count == 1,
            "last core costs six matrices, not eleven including unusable spare credit");

        t = Tower(6001, 100, 5206, 5201);
        s = t.storage;
        s[1].max = 1;
        Run(t, 1, 500*3600);
        Check(s[0].count == 89 && s[1].count == 1 && s[2].count == 3,
            "one slot fills mid-tick: second keeps its 500-point budget, not the full combined budget");
        Run(t, 1, 100*3600);
        Check(s[0].count == 87 && s[2].count == 4, "mid-tick fill keeps the second slot's remaining 50 points");

        t = Tower(6001, 100, 5206, 5205);
        s = t.storage;
        s[1].max = 100;
        s[1].localOrder = 60;
        s[1].remoteOrder = 40;
        Run(t, 150, 7200);
        Check(s[1].count == 0 && s[2].count == 1 && s[0].count == 94,
            "fully reserved output takes no share of production or matrix cost");
        s[2].max = s[2].count;
        s[1].localOrder = s[1].remoteOrder = int.MaxValue;
        Run(t, 25, 7200);
        Check(s[0].count == 94 && s[1].count == 0, "large inbound orders never wrap into spare capacity");
        s[1].count = 80;
        s[1].localOrder = 17;
        s[1].remoteOrder = -21;
        Run(t, 1, 18000000);
        Check(s[0].count == 91 && s[1].count == 83 && s[1].localOrder == 17 && s[1].remoteOrder == -21,
            "pending outbound shipment cannot cancel inbound reservations or create space");

        // 旧尾单不再制造整件余款。改用合法的已付零头 + 热降价，验证满仓时保留、腾位后兑现。
        t = Tower(6001, 5, 5205);
        s = t.storage;
        s[1].max = 10;
        paid = consumed[6001];
        delivered = products[5205];
        Run(t, 125, 7200);
        Check(s[0].count == 0 && s[1].count == 0 && consumed[6001] == paid+5, "250 paid points held below the 300-point core price");
        s[1].localOrder = 10;
        ModConfig.CoreElementPoints.Value = 250;
        Run(t, 25, 7200);
        Check(s[1].count == 0 && products[5205] == delivered, "repriced paid credit cannot occupy inbound space");
        s[1].localOrder = 0;
        Run(t, 25, 7200);
        Check(s[0].count == 0 && s[1].count == 1 && consumed[6001] == paid+5 && products[5205] == delivered+1,
            "prepaid excess is delivered without double charging");
        ModConfig.CoreElementPoints.Value = 300;
    }

    private static void MixedIncCases()
    {
        // 每次送来两颗、共 1 点：一颗 0 级，一颗 1 级。每次都清空，避免库存混合顺序影响对照。
        var singles = Tower(6001, 0, 5206);
        var pairs = Tower(6001, 0, 5206);
        int paid = consumed[6001], delivered = products[5206];
        for (int i=0; i<40; ++i)
        {
            singles.AddItem(6001, 2, 1);
            pairs.AddItem(6001, 2, 1);
            Run(singles, 2, 50*3600);
            Run(pairs, 1, 100*3600);
        }
        Check(singles.storage[1].count == 85 && pairs.storage[1].count == 85 && consumed[6001] == paid+160 &&
            products[5206] == delivered+170 && singles.storage[0].count == 0 && singles.storage[0].inc == 0 &&
            pairs.storage[0].count == 0 && pairs.storage[0].inc == 0, "mixed inc: same 85 fragments for 80 single or 40 paired payments");

        var t = Tower(6006, 1, 5206);
        var s = t.storage;
        s[0].inc = 4;
        s[1].max = 75;
        s[1].count = 1;
        Run(t, 1, 3000*3600);
        Check(s[0].count == 1 && s[0].inc == 4 && s[1].count == 1, "level 4 requires 75 spaces before charging any items or inc");
        s[1].count = 0;
        Run(t, 1, 3000*3600);
        Check(s[0].count == 0 && s[0].inc == 0 && s[1].count == 75, "exact fit includes the level 4 bonus");

        t = Tower(6006, 2, 5206);
        s = t.storage;
        s[0].inc = 1;
        s[1].max = 127;
        Run(t, 1, 6000*3600);
        Check(s[0].count == 0 && s[0].inc == 0 && s[1].count == 127, "mixed batch fits 127 whole items and retains the paid half");
        s[1].max = 195;
        t.AddItem(6006, 1, 1);
        Run(t, 1, 3000*3600);
        Check(s[0].count == 0 && s[1].count == 195, "paid half plus next 67.5 bonus output yields 68, not 67");
    }

    // Same sequence of orders and mixed stock in both the UI preview and settlement.
    // Track the independent point/space/stock invariants, not just agreement between callers.
    private static void PreviewAndSettlementCases()
    {
        var rng = new Random(1229);
        var plan = new SlotPreview[7];
        var previous = new double[7];
        ModConfig.OutputSlotLimit.Value = 7;
        ModConfig.UseGameTechSpeed.Value = false;
        ModConfig.TechSpeedPercent.Value = 100;
        for (int round = 0; round < 100; round++)
        {
            var t = Tower(6001 + round % 6, 0, 5206, 5201, 5202, 5203, 5204, 5205);
            Array.Clear(previous);
            var slots = t.storage;
            for (int k=0; k<60; k++)
            {
                ModConfig.SpeedMultiplier.Value = k % 10 == 0 ? 1 : rng.Next(2, 80000);
                ref var matrix = ref slots[0];
                matrix.count = rng.Next(0, 450);
                matrix.inc = rng.Next(0, 10*matrix.count + 1);
                for (int i=1; i<slots.Length; i++)
                {
                    slots[i].max = rng.Next(1, 260);
                    slots[i].count = rng.Next(0, slots[i].max + 1);
                    slots[i].localOrder = rng.Next(-30, 55);
                    slots[i].remoteOrder = rng.Next(-30, 55);
                }
                var before = (StationStore[])slots.Clone();
                int take, repeat;
                lock (slots)
                {
                    take = PreviewSlots(t, slots, plan);
                    repeat = PreviewSlots(t, slots, plan);
                }
                if (take != repeat || take < 0 || take > before[0].count || matrix.count != before[0].count)
                    throw new Exception($"preview changed matrix state: {round}:{k}");
                double expectedPoints = 0, actualPoints = 0;
                int inc = before[0].inc, left = before[0].count;
                for (int n=0; n<take; ++n)
                {
                    int level = inc / left;
                    expectedPoints += MatrixPointsOf(matrix.itemId) * (1 + Cargo.incTableMilli[level]);
                    inc -= level;
                    left--;
                }
                int used = consumed[matrix.itemId];
                Run(t, 1, CreditPerMinute());
                if (matrix.count != left || matrix.inc != inc || consumed[matrix.itemId] - used != take)
                    throw new Exception($"matrix mismatch: {round}:{k}");
                for (int i=1; i<slots.Length; i++)
                {
                    var old = before[i];
                    var r = plan[i];
                    int delivered = slots[i].count - old.count;
                    int room = Math.Max(0, old.max-old.count-Math.Max(0,old.localOrder)-Math.Max(0,old.remoteOrder));
                    if (delivered != r.Produced || delivered < 0 || delivered > room || r.Paid < 0 ||
                        (r.Reason != Block.Open && r.Paid != 0) || r.Balance < 0 || r.Balance >= r.Cost ||
                        Math.Abs(previous[i]+r.Paid-delivered*r.Cost-r.Balance) > 1e-7)
                        throw new Exception($"output mismatch: {round}:{k} slot={i} room={room} actual={delivered} plan={r.Produced} balance={r.Balance} paid={r.Paid}");
                    previous[i] = r.Balance;
                    actualPoints += r.Paid;
                }
                if (Math.Abs(expectedPoints-actualPoints) > 1e-7)
                    throw new Exception($"point mismatch: {round}:{k} {expectedPoints} vs {actualPoints}");
            }
        }
        Check(true,"6000 mixed-order batches: preview, stock, actual inc, point conservation and capacity");
        ModConfig.SpeedMultiplier.Value = 1;
        ModConfig.OutputSlotLimit.Value = 6;
        ModConfig.UseGameTechSpeed.Value = true;
        ResetSession();
    }

    private static PlanetTransport Transport(params StationComponent[] towers)
    {
        var p = Blank<PlanetTransport>();
        p.gameData = GameMain.data;
        p.factory = Blank<PlanetFactory>();
        p.factory.transport = p;
        p.gameData.factories = new[] { p.factory };
        p.gameData.factoryCount = 1;
        p.stationPool = new StationComponent[towers.Length + 1];
        p.stationCursor = towers.Length + 1;
        for (int i=0; i<towers.Length; i++)
        {
            towers[i].id = i + 1;
            p.stationPool[i+1] = towers[i];
        }
        return p;
    }

    private static void RefillCases()
    {
        var data = GameMain.data;
        data.gameDesc = Blank<GameDesc>();
        data.gameDesc.isPeaceMode = true;
        data.history.propertyData = new ClusterPropertyData();
        long seed = data.GetClusterSeedKey();
        data.history.propertyData.Init(seed);
        var account = new PropertySystem { propertyDatas = new List<ClusterPropertyData>() };
        account.SetItemProduction(seed+1, 6001, 603);
        var a = Tower(6001, 0, 5206);
        var b = Tower(6001, 0, 0);
        a.storage[0].localLogic = b.storage[0].localLogic = ELogisticStorage.None;
        var owner = Transport(a,b);
        void Enable(StationComponent t, long at) => SetRefill(t, true, owner, data, at);
        void Tick(int n, int rate=600) => AdvanceRefills(data, account, n, rate);
        Enable(a, 300);
        Tick(300);
        Tick(301);
        Tick(301);
        Check(a.storage[0].count == 0, "no retroactive, paused or duplicate-tick spending");
        SetMetadataExchangeEnabled(a, false);
        Enable(b, 550);
        for (int n=551; n<=4150; n++) Tick(n);
        Check(b.storage[0].count == 600 && a.storage[0].count == 0, "independent refill: 600/min with no output, stopped tower idle");
        Enable(a, 4150);
        a.storage[1].max = 0;
        for (int i=4151; i<=4162; ++i) Tick(i);
        Check(a.storage[0].count > 0 && a.storage[0].count+b.storage[0].count == 603, "two towers: full output does not block refill; shared balance never overdrawn");
        Check(account.GetItemConsumption(seed, 6001) == 603 && data.history.propertyData.GetItemConsumption(6001) == 603
            && data.history.hasUsedPropertyBanAchievement, "both vanilla consumption records match deposits; achievement flag preserved");
        Tick(4163, 3600);
        Check(MetadataUnavailable(a) && MetadataUnavailable(b), "zero available metadata distinguished from disabled");
        account.SetItemProduction(seed+1, 6002, 900);
        a.storage[0].itemId = 6002;
        Tick(4164, 3600);
        Check(!IsMetadataExchangeEnabled(a) && account.GetItemConsumption(seed,6002) == 0, "direct matrix change revokes old grant");
        Enable(a, 4164);
        a.storage[0].itemId = 0;
        StorageChanged(owner, 1, 0);
        a.storage[0].itemId = 6002;
        Tick(4165, 3600);
        Check(!IsMetadataExchangeEnabled(a), "clear and reselect in one frame cannot restore permission");
        Enable(a, 4165);
        a.storage[0].max = a.storage[0].count + 1;
        Tick(4166, 1000000);
        a.storage[0].max += 100;
        Tick(4167);
        Check(account.GetItemConsumption(seed, 6002) == 1, "capacity clamp discards demand that did not fit");
        a.storage = (StationStore[])a.storage.Clone();
        Tick(4168, 3600);
        Check(!IsMetadataExchangeEnabled(a) && account.GetItemConsumption(seed, 6002)==1, "reused station with new storage is not authorized");
        Enable(a, 4168);
        ForgetStation(owner, 1);
        Check(!IsMetadataExchangeEnabled(a), "removal detaches grant");
        Enable(a, 4169);
        owner.stationPool[1] = b;
        Tick(4170, 3600);
        owner.stationPool[1] = a;
        Check(!IsMetadataExchangeEnabled(a), "detached station not charged");
        Enable(a, 4170);
        data.factoryCount = 0;
        Tick(4171, 3600);
        data.factoryCount = 1;
        Check(!IsMetadataExchangeEnabled(a), "retired factory cannot keep a valid-looking local grant");
        Enable(a, 4170);
        ResetSession();
        Tick(4171, 3600);
        Check(!IsMetadataExchangeEnabled(a) && !IsMetadataExchangeEnabled(b) && account.GetItemConsumption(seed, 6002)==1, "session switch releases both towers");
    }

    private static void InboundRefillCases()
    {
        var data = GameMain.data;
        long seed = data.GetClusterSeedKey();
        data.history.propertyData = new ClusterPropertyData();
        data.history.propertyData.Init(seed);
        data.history.hasUsedPropertyBanAchievement = false;
        var account = new PropertySystem { propertyDatas = new List<ClusterPropertyData>() };
        account.SetItemProduction(seed+1, 6001, 10000);
        var a = Tower(6001, 4000, 0);
        var b = Tower(6001, 0, 0);
        var off = Tower(6001, 0, 0);
        a.isStellar = true;
        ref var input = ref a.storage[0];
        input.localLogic = b.storage[0].localLogic = off.storage[0].localLogic = ELogisticStorage.None;
        input.remoteLogic = ELogisticStorage.Demand;
        input.max = 5000;
        input.remoteOrder = 1000;
        var owner = Transport(a,b,off);
        int tick = 0;
        void Advance(int frames)
        {
            for (int i=0; i<frames; ++i) AdvanceRefills(data, account, ++tick, ModConfig.MetadataMatrixPerMinute.Value);
        }
        bool BothLedgers(int expected) => account.GetItemConsumption(seed,6001) == expected &&
            data.history.propertyData.GetItemConsumption(6001) == expected;

        SetRefill(a, true, owner, data, tick);
        Advance(3600);
        Check(input.count == 4000 && input.remoteOrder == 1000 && BothLedgers(0) && !data.history.hasUsedPropertyBanAchievement &&
            IsMetadataExchangeEnabled(a) && !MetadataUnavailable(a), "4000 in station plus 1000 inbound: no spending or achievement flag");
        input.count -= 100;
        Advance(3600);
        Check(input.count == 4000 && BothLedgers(100) && data.history.hasUsedPropertyBanAchievement,
            "only 100 matrices consumed while waiting can be replenished");
        input.remoteOrder = 0;
        Advance(5);
        Check(input.count == 4000 && BothLedgers(100), "cancelling an inbound order does not backfill blocked time");
        Advance(1);
        Check(input.count == 4001 && BothLedgers(101), "refill resumes at 600 per minute after cancellation");
        input.localOrder = 996;
        input.remoteOrder = -100;
        ModConfig.MetadataMatrixPerMinute.Value = 36000;
        Advance(1);
        Check(input.count == 4004 && BothLedgers(104), "partial refill reserves local arrivals, ignores undelivered exports");
        input.localOrder = 0;
        input.count = 5000;
        Advance(1);
        Check(input.count == 5000 && BothLedgers(104), "outbound order alone never opens full matrix capacity");

        input.remoteOrder = 0;
        input.count = 0;
        SetRefill(b, true, owner, data, tick);
        ModConfig.MetadataMatrixPerMinute.Value = 600;
        Advance(60);
        Check(input.count == 10 && b.storage[0].count == 10 && BothLedgers(124), "global refill rate applies per authorized tower");
        ModConfig.MetadataMatrixPerMinute.Value = 6000;
        Advance(60);
        Check(input.count == 110 && b.storage[0].count == 110 && off.storage[0].count == 0 && BothLedgers(324) &&
            IsMetadataExchangeEnabled(a) && IsMetadataExchangeEnabled(b) && !IsMetadataExchangeEnabled(off),
            "raising global rate affects both grants without granting a third tower");
        ModConfig.MetadataMatrixPerMinute.Value = 600;
        Advance(60);
        Check(input.count == 120 && b.storage[0].count == 120 && BothLedgers(344), "lowering global rate affects existing grants immediately");
        ResetSession();
    }

    private static void TransportCases()
    {
        var data = GameMain.data;
        data.statistics = Blank<GameStatData>();
        var stat = Blank<FactoryProductionStat>();
        stat.productRegister = products;
        stat.consumeRegister = consumed;
        data.statistics.production = Blank<ProductionStatistics>();
        data.statistics.production.factoryStatPool = new[] { stat };
        data.history.techSpeed = 15;
        var consumer = Tower(6001, 100, 5206, 5205);
        var supply = Tower(6001, 100, 5206);
        supply.storage[0].localLogic = ELogisticStorage.Supply;
        var collector = Tower(6001, 100, 5206);
        collector.isCollector = true;
        var p = Transport(consumer,supply,collector);
        p.stationCursor += 10; // safely bounded even if a resizing mod temporarily disagrees
        for (int i=1;i<=10;i++) PlanetTransport_GameTick_Postfix(p,i);
        Check(consumer.storage[0].count==88 && collector.storage[0].count==100 && supply.storage[0].count==100,
            "patched transport loop: real tech speed, ignores supply and collector");
        ModConfig.SpeedMultiplier.Value=0;
        PlanetTransport_GameTick_Postfix(p,11);
        Check(consumer.storage[0].count==88, "speed zero freezes production");
        ModConfig.SpeedMultiplier.Value=1;
        var ordinary = new StationComponent[10000];
        for (int i=0;i<ordinary.Length;i++) ordinary[i] = Tower(1001, 10, 1002);
        var mass = Transport(ordinary);
        var watch = new Stopwatch();
        long start = GC.GetAllocatedBytesForCurrentThread();
        watch.Start();
        for (int i=0;i<100;i++) PlanetTransport_GameTick_Postfix(mass,i);
        watch.Stop();
        long bytes = GC.GetAllocatedBytesForCurrentThread()-start;
        Console.WriteLine($"ordinary tower visits=1000000 elapsed_ms={watch.Elapsed.TotalMilliseconds:F2} allocated={bytes}");
        Check(bytes==0 && ordinary[0].storage[0].count==10, "ordinary towers: no per-station allocation, including first visit");
    }

    private static void ViewCases()
    {
        // 只注入名称和语言，不创建 Unity GameObject 或访问在线账号。
        var lang = new Localization.Language { lcId = 2052 };
        typeof(Localization).GetProperty(nameof(Localization.Languages)).SetValue(null, new[] { lang });
        GameMain.data.history.techSpeed = 1;
        var t = Tower(6001,2400,5206,5201,5205);
        var s = t.storage;
        s[2].count = s[2].max;
        s[0].localLogic = ELogisticStorage.None;
        var owner = Transport(t);
        var view = new WorkshopTip(id => "I" + id);
        view.Read(t,s);
        Check(view.Eligible && !view.Enabled && view.Status == "" && view.Body(false).Contains("未开启"), "storage requires opt-in");
        SetRefill(t,true,owner,GameMain.data,10);
        view.Read(t,s);
        string first = view.Body(false);
        Check(view.Status == "生产 2/3" && first.Contains("288/分钟") && first.Contains("144/分钟") && first.Contains("24/分钟")
            && first.Contains("已满，不扣矩阵") && first.Contains("600/分钟"), "Chinese production summary matches approved preview");
        s[1].count++;
        Check(!view.Read(t,s) && ReferenceEquals(first,view.Body(false)), "ordinary stock changes reuse hover text");
        string prices = view.Body(true);
        Check(!first.Contains("I6006") && prices.Contains("I6006") && prices.Contains("I5203") && prices.Contains("3,000") &&
            ReferenceEquals(prices,view.Body(true)) && ReferenceEquals(first,view.Body(false)), "Shift toggles distinct cached point list");
        ModConfig.ExchangeFactor.Value = 1.25;
        view.Read(t,s);
        Check(view.Body(true).Contains("62.5") && view.Body(false).Contains("115.2/分钟"), "fractional costs refresh without advancing time");
        ModConfig.ExchangeFactor.Value = 1;
        s[1].count = s[1].max;
        s[3].count = s[3].max;
        view.Read(t,s);
        Check(view.Status == "材料已满" && view.Body(false).Contains("补仓独立运行"), "refill independent of blocked production");
        s[3].count = 0;
        s[0].count = 0;
        view.Read(t,s);
        Check(view.Status == "缺矩阵" && !view.Body(false).Contains("24/分钟"), "empty input has zero current output");
        s[0].count = 100;
        s[1].count = 0;
        lang.lcId = 1033;
        view.Read(t,s);
        Check(view.Status == "Active 2/3" && view.Body(false).Contains("288/min") && !view.Body(true).Contains("科学矩阵"), "language change invalidates both caches");
        ModConfig.AccumulatePartialPoints.Value = false;
        view.Read(t,s);
        Check(view.Status == "Low credit" && view.Body(false).Contains("0/min"), "strict mode reports unpayable rates");
        ModConfig.AccumulatePartialPoints.Value = true;
        SetMetadataExchangeEnabled(t,false);
        s[0] = default;
        view.Read(t,s);
        Check(view.Status == "" && !view.Eligible && view.Body(false).Contains("Local Demand"), "empty station has setup help only");
        lang.lcId = 2052;
    }

    private static void ViewBoundaryCases()
    {
        // 不用物品数字 ID 做替代名称，免得 6006 被误判为容量提示中的 60 或 600。
        var view = new WorkshopTip(id => IsScienceMatrix(id) ? "矩阵" : "材料");
        var t = Tower(6006, 10, 5206);
        var s = t.storage;
        s[1].max = 5000;
        s[1].count = 4999;
        view.Read(t,s);
        Check(view.Status.Contains("待腾位") && view.Body(false).Contains("60"),
            "waiting for space identifies a 60-item batch");
        s[1].count = 4940;
        view.Read(t,s);
        Check(view.Status.Contains("生产 1/1"), "crossing the exact batch threshold invalidates a cached pause");
        s[1].count = 0;
        s[1].max = 500;
        ModConfig.ExchangeFactor.Value = 0.1;
        view.Read(t,s);
        Check(view.Status.Contains("容量不足") && view.Body(false).Contains("600") && view.Body(false).Contains("500"),
            "oversized batch explains both required and maximum capacity");
        ModConfig.ExchangeFactor.Value = 1;
        s[0].localLogic = ELogisticStorage.Supply;
        view.Read(t,s);
        Check(view.Status.Contains("待设置") && view.Body(false).Contains("本地需求"), "misconfigured supply input gives actionable status");

        var data = GameMain.data;
        t = Tower(6001, 100, 5206, 5205);
        t.isStellar = true;
        s = t.storage;
        s[0].localLogic = ELogisticStorage.None;
        s[0].remoteLogic = ELogisticStorage.Demand;
        s[0].remoteOrder = s[0].max - s[0].count;
        s[2].localLogic = ELogisticStorage.Demand;
        s[2].localOrder = s[2].max;
        var owner = Transport(t);
        SetRefill(t,true,owner,data,0);
        view.Read(t,s);
        string reserved = view.Body(false);
        Check(view.Status == "生产 1/2" && reserved.Contains("在途已足") && reserved.Contains("144/分钟") && !reserved.Contains("288/分钟"),
            "reserved slots excluded from estimated matrix use while production continues");
        s[2].localOrder = 0;
        view.Read(t,s);
        Check(view.Status == "生产 2/2" && view.Body(false).Contains("288/分钟") && !ReferenceEquals(reserved,view.Body(false)),
            "changing only inbound orders refreshes the production summary");
        s[0].remoteOrder = 0;
        s[2] = default;
        var empty = new PropertySystem { propertyDatas = new List<ClusterPropertyData>() };
        AdvanceRefills(data,empty,1,3600);
        view.Read(t,s);
        Run(t,25,7200);
        Check(view.Status == "生产 1/1" && view.Body(false).Contains("无可用元数据") && s[1].count == 1 && s[0].count == 99,
            "empty metadata pauses refill only, not production using existing stock");
        SetMetadataExchangeEnabled(t,false);

        t = Tower(6001, 100, 5206, 5205);
        ModConfig.AccumulatePartialPoints.Value = false;
        data.history.techSpeed = 15;
        view.Read(t,t.storage);
        Check(view.Status.Contains("只耗不产") && view.Body(false).Contains("3,600/分钟"),
            "strict mode warns when matrices are charged without yielding whole items");
        data.history.techSpeed = 1;
        view.Read(t,t.storage);
        Check(!view.Status.Contains("只耗不产") && !view.Body(false).Contains("3,600/分钟") && view.Body(false).Contains("0/分钟"),
            "strict mode distinguishes zero charge from paid waste");
        ModConfig.AccumulatePartialPoints.Value = true;
        ResetSession();
    }

    private static void AchievementWarnings()
    {
        var rows = new[] {
            new AchievementProto { ID = 1, name = "已获甲" },
            new AchievementProto { ID = 2, name = "未获乙" },
            new AchievementProto { ID = 3, name = "不受限丙", AllowUseProperty = true },
            new AchievementProto { ID = 4, name = "未获丁" }
        };
        var states = new Dictionary<int, AchievementState> {
            [1] = new AchievementState(1, 1, 1, true), [2] = new AchievementState(2, 1),
            [3] = new AchievementState(3, 1), [4] = new AchievementState(4, 1)
        };
        string info = RefillAchievements.Describe(rows, states, false);
        Check(info.Contains("实际扣费后") && info.Contains("2 项") && info.Contains("未获乙") && info.Contains("未获丁") &&
            !info.Contains("已获甲") && !info.Contains("不受限丙"), "warning lists only locked, metadata-restricted achievements");
        states[2] = new AchievementState(2, 1, 1, true);
        info = RefillAchievements.Describe(rows, states, true);
        Check(info.Contains("已受元数据限制") && !info.Contains("实际扣费后") && info.Contains("1 项") &&
            info.Contains("未获丁") && !info.Contains("未获乙"), "already restricted save and fresh unlock reflected on next open");
        states[4] = new AchievementState(4, 1, 1, true);
        info = RefillAchievements.Describe(rows, states, false);
        Check(!info.Contains('·') && info.Contains("没有尚未解锁"), "all earned: no achievement names or new restriction claim");
        states.Remove(4);
        info = RefillAchievements.Describe(rows, states, false);
        Check(!info.Contains("未获丁") && info.Contains("无法核对") && RefillAchievements.Describe(rows,null,false).Contains("无法核对"),
            "unknown achievement state is not treated as locked or unlocked");
        states[1] = new AchievementState(1, 1);
        info = RefillAchievements.Describe(rows, states, false);
        Check(info.Contains("1 项") && info.Contains("未列出") && !info.Contains("未获丁"), "partial status warns and omits missing names");
        Localization.Languages[0].lcId = 1033;
        info = RefillAchievements.Describe(rows, states, false);
        Check(info.Contains("Spending") && info.Contains("not listed") && !info.Contains("未获乙"), "achievement notice follows active language");
        Localization.Languages[0].lcId = 2052;
    }

    private static void Baseline(string path)
    {
        // 限定本次接手的未改动构建。两个插件共用同版本的真实游戏数据类，不给旧程序集安装 Harmony。
        byte[] dll = File.ReadAllBytes(path);
        if (Convert.ToHexString(SHA256.HashData(dll)) != "97248DA2A90CE4EBC7486AB3DEF792FDEAA48D4458595069A6CD8D10DA9870B2")
            throw new InvalidDataException("unrecognized comparison DLL");
        var baseline = new AssemblyLoadContext("DFW-before").LoadFromStream(new MemoryStream(dll));
        var cfg = new ConfigFile(Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".cfg"), false) { SaveOnConfigSet=false };
        baseline.GetType("DarkFogWorkshop.ModConfig").GetMethod("Bind", BindingFlags.NonPublic|BindingFlags.Static).Invoke(null, new object[]{cfg});
        var oldTick = baseline.GetType("DarkFogWorkshop.DarkFogWorkshopPatch").GetMethod("PlanetTransport_GameTick_Postfix")
            .CreateDelegate<Action<PlanetTransport>>();
        GameMain.data.history.techSpeed = 15;
        var old = Tower(6001, 5000, 5206, 5205);
        var current = Tower(6001, 5000, 5206, 5205);
        var before = Transport(old);
        var after = Transport(current);
        for (int i=1;i<=3600;i++)
        {
            oldTick(before);
            PlanetTransport_GameTick_Postfix(after, i);
        }
        Check(old.storage[0].count == 1400 && old.storage[1].count == 1800 && old.storage[2].count == 300 &&
              current.storage[0].count == 680 && current.storage[1].count == 2160 && current.storage[2].count == 360,
              "old/new DLL comparison at 15x: 3600/4320 in, 1800/2160 fragments, 300/360 cores");
        var cold = new StationComponent[10000];
        for (int i=0; i<cold.Length; i++) cold[i] = Tower(1001, 10, 1002);
        var mass = Transport(cold);
        void NewTick(PlanetTransport p) => PlanetTransport_GameTick_Postfix(p, 1);
        static long First(Action<PlanetTransport> tick, PlanetTransport p)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            tick(p);
            return GC.GetAllocatedBytesForCurrentThread()-bytes;
        }
        long oldBytes = First(oldTick, mass), newBytes = First(NewTick, mass);
        Check(oldBytes > newBytes && newBytes == 0, $"first visit, 10000 ordinary towers: {oldBytes} B -> {newBytes} B");
        static double Measure(Action<PlanetTransport> tick, PlanetTransport p)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i=0;i<100;i++) tick(p);
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        double[] a = new double[7], b = new double[7];
        for (int i=0;i<7;i++)
        {
            if ((i&1)==0) { a[i]=Measure(oldTick,mass); b[i]=Measure(NewTick,mass); }
            else { b[i]=Measure(NewTick,mass); a[i]=Measure(oldTick,mass); }
        }
        Array.Sort(a); Array.Sort(b);
        Console.WriteLine($"median of 7 x 1000000 ordinary visits, before_ms={a[3]:F2} after_ms={b[3]:F2}");
    }

    private static int Main(string[] args)
    {
        try
        {
            var cfg = new ConfigFile(Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".cfg"), false) { SaveOnConfigSet=false };
            ModConfig.Bind(cfg);
            Check(cfg.Count == 22, "22 settings");
            Console.WriteLine("build=" + typeof(DarkFogWorkshopPatch).Module.ModuleVersionId.ToString("N")[..8]);
            GameMain.data = Blank<GameData>();
            GameMain.data.history = Blank<GameHistoryData>();
            Accounting();
            BatchCases();
            MixedIncCases();
            PreviewAndSettlementCases();
            RefillCases();
            InboundRefillCases();
            TransportCases();
            ViewCases();
            ViewBoundaryCases();
            AchievementWarnings();
            if (args.Length == 1) Baseline(args[0]);
            Console.WriteLine($"SUMMARY PASS={passed} FAIL=0");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL {ex}\nSUMMARY PASS={passed} FAIL=1");
            return 1;
        }
    }
}

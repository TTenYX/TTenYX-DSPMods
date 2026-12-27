using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DarkFogTarget;

internal static class Program
{
    private static int passed;
    private static readonly List<PlanetData> Targets = new(4);
    // Real game types, no Unity native calls, file I/O, or simulated factory tick.
    private static T Blank<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static HatredTarget Hate(int id, int value) => new()
        { target = id | ((int)ETargetType.Astro << 26), value = value };

    private static void Check(string name, bool ok)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        passed++;
    }

    private static void Expect(string name, EnemyDFHiveSystem hive, Phase phase, params int[] ids)
    {
        var actual = TargetReader.Read(hive, Targets);
        Check(name, actual == phase && Targets.Select(p => p.astroId).SequenceEqual(ids));
    }

    private static PlanetData Planet(StarData star, int n, string name)
    {
        var p = Blank<PlanetData>();
        p.id = star.id * 100 + n;
        p.name = name;
        p.star = star;
        p.type = EPlanetType.Desert;
        star.planets[n-1] = p;
        return p;
    }

    private static PowerSystem Power(PlanetData planet, bool node)
    {
        var power = Blank<PowerSystem>();
        planet.factory = Blank<PlanetFactory>();
        planet.factory.powerSystem = power;
        power.nodePool = new PowerNodeComponent[6];
        power.consumerPool = new PowerConsumerComponent[6];
        power.nodeCursor = power.consumerCursor = 5;
        if (node) power.nodePool[3].id = 3;
        else power.consumerPool[4].id = 4;
        return power;
    }

    private static void Order(EnemyDFHiveSystem hive, int unitId, int target)
    {
        int enemyId = 9 + unitId;
        ref var enemy = ref hive.sector.enemyPool[enemyId];
        enemy.id = enemyId;
        enemy.unitId = unitId;
        enemy.originAstroId = hive.hiveAstroId;
        enemy.isAssaultingUnit = true;
        ref var unit = ref hive.units.buffer[unitId];
        unit.id = unitId;
        unit.enemyId = enemyId;
        unit.behavior = EEnemyBehavior.SeekTarget;
        unit.assaults.OrderTarget(default, target);
    }

    private static void Run()
    {
        var star = Blank<StarData>();
        star.id = 1;
        star.planets = new PlanetData[6];
        var a = Planet(star, 1, "Alpha I");
        var b = Planet(star, 2, "冶炼星");
        var c = Planet(star, 3, "无人星");
        var gas = Planet(star, 4, "气巨星");
        gas.type = EPlanetType.Gas;
        var empty = Planet(star, 5, "空电网");
        var pa = Power(a, false);
        var pb = Power(b, true);
        Power(gas, false);
        var pe = Power(empty, false);
        pe.consumerPool[4].id = 2;
        pe.consumerPool[5].id = 5;
        var hive = Blank<EnemyDFHiveSystem>();
        hive.hiveAstroId = 1000001;
        hive.starData = star;
        hive.realized = true;
        hive.pbuilders = new GrowthPattern_DFSpace.Builder[2];
        hive.pbuilders[1].instId = 1;
        hive.pbuilders[1].instBuilderId = 1;
        hive.builders = Blank<DataPool<EnemyBuilderComponent>>();
        hive.builders.buffer = new EnemyBuilderComponent[2];
        hive.builders.buffer[1].id = 1;
        hive.builders.buffer[1].state = 3;
        hive.gameData = Blank<GameData>();
        hive.gameData.history = hive.history = Blank<GameHistoryData>();
        hive.history.combatSettings.aggressiveness = 1;
        hive.evolve.maxThreat = 500;
        hive.evolve.threat = 10;
        hive.hatredAstros = new HatredList
        {
            max = Hate(104, 900), h1 = Hate(201, 800), h2 = Hate(103, 700), h3 = Hate(105, 600),
            h4 = Hate(106, 500), h5 = Hate(101, 100), h6 = Hate(102, 200), min = Hate(109, 400)
        };
        var before = hive.hatredAstros;
        Expect("unordered table: reject gas, foreign star, missing factory, recycled slots, missing planets", hive, Phase.Forecast, 102);
        Check("no sorting, threat or wave writes", hive.hatredAstros.Equals(before) && hive.evolve.threat == 10 && hive.evolve.waveTicks == 0);
        hive.hatredAstros.h5.value = 200;
        Expect("stable ties: earlier disconnected consumer beats node", hive, Phase.Forecast, 101);
        hive.hatredAstros.min = Hate(102, 201);
        Expect("last of eight slots can win", hive, Phase.Forecast, 102);
        hive.evolve.threat = 500;
        hive.evolve.waveAsmTicks = 9;
        Expect("full bar still forecast", hive, Phase.Forecast, 102);
        hive.hatredAstros.h5.value = 300;
        Expect("assembling can retarget", hive, Phase.Forecast, 101);
        pa.consumerPool[4].id = 0;
        Expect("dismantled power target", hive, Phase.Forecast, 102);
        pb.nodeCursor = 3;
        Expect("nothing valid and player in space", hive, Phase.NoTarget);
        var local = typeof(GameData).GetProperty(nameof(GameData.localPlanet));
        local.SetValue(hive.gameData, c);
        Expect("player fallback without factory", hive, Phase.Forecast, 103);
        local.SetValue(hive.gameData, gas);
        Expect("gas fallback denied", hive, Phase.NoTarget);
        var away = Blank<StarData>();
        away.id = 2;
        away.planets = new PlanetData[1];
        local.SetValue(hive.gameData, Planet(away, 1, "别处"));
        Expect("foreign fallback denied", hive, Phase.NoTarget);
        pa.consumerPool[4].id = 4;
        pb.nodeCursor = 5;
        hive.hatredAstros = new HatredList { max = Hate(101, 0) };
        Expect("zero hatred is empty", hive, Phase.NoTarget);
        CompareOrdering(star, a, b, c);
        hive.hatredAstros = new HatredList { max = Hate(101, 999) };
        hive.history.combatSettings.aggressiveness = 0;
        Expect("passive hides predictions", hive, Phase.Vanilla);
        hive.history.combatSettings.aggressiveness = -1;
        Expect("dummy hides predictions", hive, Phase.Vanilla);
        hive.history.combatSettings.aggressiveness = 1;
        hive.history.dfTruceTimer = 1;
        Expect("truce hides predictions", hive, Phase.Vanilla);
        hive.history.dfTruceTimer = 0;
        hive.pbuilders[1].instId = 0;
        Expect("destroyed core hides predictions", hive, Phase.Vanilla);
        hive.pbuilders[1].instId = 1;
        for (byte state = 0; state < 3; state++)
        {
            hive.builders.buffer[1].state = state;
            Expect($"core builder state {state} hides predictions", hive, Phase.Vanilla);
        }
        hive.builders.buffer[1].state = 3;
        Expect("ready core restores forecast", hive, Phase.Forecast, 101);
        hive.pbuilders[1].instBuilderId = 0;
        Expect("missing builder id hides predictions", hive, Phase.Vanilla);
        hive.pbuilders[1].instBuilderId = 1;
        hive.realized = false;
        Expect("unrealized hive", hive, Phase.Vanilla);
        hive.realized = true;
        hive.evolve.threat = 0;
        hive.evolve.waveTicks = 1;
        hive.sector = Blank<SpaceSector>();
        hive.sector.enemyPool = new EnemyData[20];
        hive.units = Blank<DataPool<EnemyUnitComponent>>();
        hive.units.buffer = new EnemyUnitComponent[8];
        hive.units.cursor = 8;
        Order(hive, 1, 102);
        Expect("fresh launch even before incoming count refresh and after core lost", hive, Phase.Incoming, 102);
        hive.pbuilders[1].instId = 1;
        hive.evolve.waveTicks = 3600;
        hive.currentIncomingAssaultingUnitCount = 2;
        Order(hive, 2, 102);
        Order(hive, 3, 101);
        Order(hive, 4, 201);
        Order(hive, 5, 103);
        hive.sector.enemyPool[14].originAstroId++;
        Order(hive, 6, 103);
        hive.sector.enemyPool[15].unitId = 2;
        Order(hive, 7, 103);
        hive.units.buffer[7].enemyId = int.MaxValue;
        Expect("existing orders on load; deduplicate, reject recycled enemies and group distinct targets", hive, Phase.Incoming, 102, 101);
        hive.units.buffer[3].assaults.ArriveTarget();
        Expect("actual commands outrank new hatred", hive, Phase.Incoming, 102);
        hive.sector.enemyPool[10].isAssaultingUnit = false;
        hive.units.buffer[2].behavior = EEnemyBehavior.SeekForm;
        Expect("no stale prediction during wave end", hive, Phase.Vanilla);
        hive.evolve.waveTicks = 0;
        hive.currentIncomingAssaultingUnitCount = 0;
        Expect("next forecast after stand-down", hive, Phase.Forecast, 101);
        Expect("world change clears labels", null, Phase.Vanilla);
        Check("local label", Caption.Detail(Phase.Forecast,true,new() {"母星"}, "") == "预计：母星");
        Check("remote rename and multiple destinations", Caption.Detail(Phase.Incoming,false,new() {"Alpha I", "Forge"}, "Alpha") == "Incoming: Alpha I\nForge · Alpha");
        Check("name is not rich text", Caption.Clean(" <i>\n北极 ") == "＜i＞ 北极");
        Check("no target", Caption.Detail(Phase.NoTarget,true,new(),"天琴") == "暂无目标 · 天琴");
        string text = Caption.Fit("预计：", "重氢🪐生产线与冶炼中心 III", " +2", s => s.Length <= 16);
        Check("short label preserves planet suffix, no surrogate split", text.Length <= 16 && text.Contains('…') && text.EndsWith("III +2") && !System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(text)).Contains('�'));
        Check("monitor hooks exist in installed assembly", new[]{"_OnUpdate", "_OnClose", "RefreshStarNameText"}.All(n =>
            typeof(UIDarkFogMonitorEntry).GetMethod(n, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) != null));
        for(int i=0;i<100;i++) TargetReader.Read(hive,Targets);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<10000;i++) TargetReader.Read(hive,Targets);
        Check("10k warmed-up forecast reads allocate zero bytes", GC.GetAllocatedBytesForCurrentThread() == start);
    }

    private static void CompareOrdering(StarData star, PlanetData a, PlanetData b, PlanetData fallback)
    {
        // Independent oracle: use the installed game's actual stable sort on a
        // detached value, then the fixture's known eligible set {101, 102}.
        var random = new Random(419);
        HatredTarget Sample() => Hate(random.Next(101, 109), random.Next(0, 5));
        for (int round = 0; round < 4096; round++)
        {
            var slots = new HatredList { max = Sample(), h1 = Sample(), h2 = Sample(), h3 = Sample(),
                h4 = Sample(), h5 = Sample(), h6 = Sample(), min = Sample() };
            var candidate = TargetReader.Forecast(star, slots, fallback);
            slots.Sort();
            var winning = new[] { slots.max, slots.h1, slots.h2, slots.h3, slots.h4, slots.h5, slots.h6, slots.min }
                .FirstOrDefault(s => !s.isNull && (s.objectId == 101 || s.objectId == 102));
            var expected = winning.isNull ? fallback : winning.objectId == 101 ? a : b;
            if (candidate != expected) throw new Exception("Hatred sort divergence at " + round);
        }
        Check("4096 tables match installed HatredList.Sort + eligibility", true);
    }

    private static int Main()
    {
        try
        {
            Console.WriteLine("build=" + typeof(TargetReader).Module.ModuleVersionId.ToString("N").Substring(0, 8));
            Run();
            Console.WriteLine($"SUMMARY PASS={passed} FAIL=0");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"FAIL {e}\nSUMMARY PASS={passed} FAIL=1");
            return 1;
        }
    }
}

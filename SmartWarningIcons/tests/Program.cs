using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class Program
{
    private static int failures;

    private static void Main()
    {
        try
        {
            var plugin = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "SmartWarningIcons.dll"));
            var type = plugin.GetType("SmartWarningIcons.OutputPileSign", throwOnError: true);
            var scan = type.GetMethod("ScanAssemblers", BindingFlags.Static | BindingFlags.NonPublic);
            var reassert = type.GetMethod("ReassertCached", BindingFlags.Static | BindingFlags.NonPublic);
            var clear = type.GetMethod("ClearAll", BindingFlags.Static | BindingFlags.NonPublic);
            var cursorField = type.GetField("_assemblerCursor", BindingFlags.Static | BindingFlags.NonPublic);
            Check(scan != null && reassert != null && clear != null && cursorField != null, "reflection entry points exist");

            var fs = (FactorySystem)RuntimeHelpers.GetUninitializedObject(typeof(FactorySystem));
            var factory = (PlanetFactory)RuntimeHelpers.GetUninitializedObject(typeof(PlanetFactory));
            const int count = 5000;
            factory.entitySignPool = new SignData[count + 8];
            fs.factory = factory;
            fs.assemblerPool = new AssemblerComponent[count + 8];
            fs.assemblerCursor = count;

            for (var i = 1; i < count; i++)
            {
                ref var machine = ref fs.assemblerPool[i];
                machine.id = i;
                machine.entityId = i;
                // A real entity gets SignData.Reset(...), which writes a positive sign size.
                fs.factory.entitySignPool[i].w = 0.6f;
                machine.recipeId = 1;
                machine.time = 30;
                machine.replicating = false;
                machine.served = new[] { 0 };
                machine.recipeExecuteData = new RecipeExecuteData(
                    new[] { 1 }, new[] { 1 }, new[] { 2 }, new[] { 1 }, 60, 0, false);
            }

            scan.Invoke(null, new object[] { fs, 0, true, true });
            Check(CountSigns(fs, 31) == 4096, "first slice processes exactly 4096 assemblers", CountSigns(fs, 31).ToString());
            Check((int)cursorField.GetValue(null) == 4097, "cursor advances after the first slice", cursorField.GetValue(null)?.ToString());

            scan.Invoke(null, new object[] { fs, 0, true, true });
            Check(CountSigns(fs, 31) == count - 1, "second slice covers the rest", CountSigns(fs, 31).ToString());
            Check((int)cursorField.GetValue(null) == 1, "cursor wraps after a full pass", cursorField.GetValue(null)?.ToString());

            // Vanilla overwrites custom 25/31 with 6 every logic tick.
            for (var i = 1; i < count; i++) fs.factory.entitySignPool[i].signType = 6;
            reassert.Invoke(null, new object[] { fs, true, true, true, true });
            Check(CountSigns(fs, 31) == count - 1, "cached custom signs are reasserted after native 6", CountSigns(fs, 31).ToString());

            // Power has priority and must remove the cache entry for that entity.
            fs.factory.entitySignPool[1].signType = 1;
            reassert.Invoke(null, new object[] { fs, true, true, true, true });
            Check(fs.factory.entitySignPool[1].signType == 1, "power sign 1 is not overwritten");
            Check(CountSigns(fs, 31) == count - 2, "power sign removes that cache entry", CountSigns(fs, 31).ToString());

            // Native 0 is tolerated for one pass (no custom/native flicker); discovery removes it later.
            fs.factory.entitySignPool[2].signType = 0;
            reassert.Invoke(null, new object[] { fs, true, true, true, true });
            Check(fs.factory.entitySignPool[2].signType == 31, "custom sign survives a native 0 write", fs.factory.entitySignPool[2].signType.ToString());

            // Demolished entity: SetEmpty clears signType and w. The stale cache entry must be
            // dropped instead of painting 25/31 onto whatever reuses the entity id.
            fs.factory.entitySignPool[3].signType = 0;
            fs.factory.entitySignPool[3].w = 0f;
            reassert.Invoke(null, new object[] { fs, true, true, true, true });
            Check(fs.factory.entitySignPool[3].signType == 0, "demolished entity keeps the empty sign", fs.factory.entitySignPool[3].signType.ToString());
            fs.factory.entitySignPool[3].signType = 6;
            reassert.Invoke(null, new object[] { fs, true, true, true, true });
            Check(fs.factory.entitySignPool[3].signType == 6, "stale cache no longer rewrites a reused entity id", fs.factory.entitySignPool[3].signType.ToString());

            clear.Invoke(null, null);
            Check((int)cursorField.GetValue(null) == 1, "clear resets the scan cursor");

            // Miner threshold suppression: native writes 7 every tick, muted entries must be re-cleared to 0.
            var setMiner = type.GetMethod("SetMinerSign", BindingFlags.Static | BindingFlags.NonPublic);
            Check(setMiner != null, "miner sign entry point exists");
            fs.factory.entitySignPool[10].signType = 7;
            setMiner.Invoke(null, new object[] { 10, 0u, fs.factory.entitySignPool });
            reassert.Invoke(null, new object[] { fs, false, false, true, false });
            Check(fs.factory.entitySignPool[10].signType == 0, "muted miner clears native 7", fs.factory.entitySignPool[10].signType.ToString());
            fs.factory.entitySignPool[10].signType = 7;
            reassert.Invoke(null, new object[] { fs, false, false, true, false });
            Check(fs.factory.entitySignPool[10].signType == 0, "muted miner clears 7 again on the next native write", fs.factory.entitySignPool[10].signType.ToString());

            fs.factory.entitySignPool[11].signType = 0;
            setMiner.Invoke(null, new object[] { 11, 7u, fs.factory.entitySignPool });
            fs.factory.entitySignPool[11].signType = 0;
            reassert.Invoke(null, new object[] { fs, false, false, true, false });
            Check(fs.factory.entitySignPool[11].signType == 7, "wanted miner sign is reasserted over native 0", fs.factory.entitySignPool[11].signType.ToString());

            fs.factory.entitySignPool[10].signType = 2;
            reassert.Invoke(null, new object[] { fs, false, false, true, false });
            Check(fs.factory.entitySignPool[10].signType == 2, "power sign cancels miner suppression", fs.factory.entitySignPool[10].signType.ToString());

            Console.WriteLine(failures == 0 ? "SUMMARY PASS" : $"SUMMARY FAIL={failures}");
            Environment.Exit(failures == 0 ? 0 : 1);
        }
        catch (Exception e)
        {
            Console.WriteLine("EXCEPTION " + e);
            Environment.Exit(1);
        }
    }

    private static int CountSigns(FactorySystem fs, uint sign)
    {
        var count = 0;
        for (var i = 1; i < fs.factory.entitySignPool.Length; i++)
            if (fs.factory.entitySignPool[i].signType == sign) count++;
        return count;
    }

    private static void Check(bool condition, string name, string detail = "")
    {
        if (condition)
        {
            Console.WriteLine("PASS " + name);
            return;
        }
        failures++;
        Console.WriteLine("FAIL " + name + (detail.Length == 0 ? "" : ": " + detail));
    }
}

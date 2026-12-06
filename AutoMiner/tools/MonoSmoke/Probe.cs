using System;
using System.Reflection;

public static class Probe
{
    public static int Run()
    {
        try
        {
            var game = Assembly.Load("Assembly-CSharp");
            var click = game.GetType("BuildTool_Click", true);
            var original = click.GetMethod("CheckBuildConditions", Type.EmptyTypes);
            var il = original.GetMethodBody().GetILAsByteArray();
            Console.WriteLine("Original method: " + il.Length + " bytes");
            var mod = Assembly.Load("AutoMiner");
            var reach = mod.GetType("AutoMiner.NativeReach", true);
            const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
            reach.GetMethod("Prepare", hidden).Invoke(null, null);
            var available = (bool)reach.GetProperty("Available", hidden).GetValue(null);
            Console.WriteLine("Mono private validator available: " + available);
            return available ? 0 : 1;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}

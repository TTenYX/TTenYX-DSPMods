using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using BepInEx;
using HarmonyLib;
using SorterReverser.Core;

[assembly: InternalsVisibleTo("SorterReverser.NativeChecks")]
[assembly: InternalsVisibleTo("SorterReverser.SelfTest")]

namespace SorterReverser;

[BepInPlugin(Guid, "SorterReverser", Version)]
[BepInProcess("DSPGAME.exe")]
public sealed class Plugin : BaseUnityPlugin
{
    public const string Guid = "com.ttenyx.sorterreverser";
    // 与 SorterReverser.csproj / manifest.json / thunderstore.toml 保持一致；
    // 以前这里写死 "0.1.0"，导致游戏日志与发布版本对不上。
    public const string Version = "1.0.0";
    internal const int VerifiedGameBuild = 29642;
    internal const string VerifiedAssemblySha256 = "4b7be590d837495f24e1fb15cc4be5363ba9d23bd2b2b396187cf42a47b2c099";

    internal ReversalSettings? Settings { get; private set; }

    private Harmony? harmony;
    private static ReversalController? controller;
    internal static bool LiveHooksInstalled => controller is not null;
    internal static bool WaitingForCargo => controller?.WaitingForCargo == true;
    internal static bool HasPendingReversal => controller?.HasPending == true;

    private void Awake()
    {
        try
        {
            var settings = new ReversalSettings(Config);
            Settings = settings;
            // Some BepInEx preloaders hand the game assembly to the runtime from a
            // byte array, so Assembly.Location is empty. Fall back to BepInEx's
            // managed folder and hash the installed file. Keep failing closed.
            string? path = GameAssemblyPath();
            if (path is null)
            {
                Logger.LogWarning("SorterReverser could not locate Assembly-CSharp.dll; hooks were not installed.");
                return;
            }
            using var sha = SHA256.Create();
            using var file = File.OpenRead(path);
            string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
            if (actual != VerifiedAssemblySha256)
            {
                Logger.LogWarning($"Unverified game assembly ({actual}) at {path}; SorterReverser did not install hooks.");
                return;
            }
            harmony = new Harmony(Guid);
            controller = new ReversalController(settings, Logger);
            Patch(typeof(UIInserterWindow), "_OnUpdate", nameof(WindowUpdate), after: true);
            Patch(typeof(UIInserterWindow), "_OnClose", nameof(WindowClose));
            Patch(typeof(UIInserterWindow), "_OnDestroy", nameof(WindowClose));
            Patch(typeof(UIInserterWindow), "set_inserterId", nameof(WindowSwitch), false, typeof(int));
            Patch(typeof(GameLogic), nameof(GameLogic.LogicFrame), nameof(Tick), after: true);
            Patch(typeof(PlanetFactory), nameof(PlanetFactory.RemoveEntityWithComponents), nameof(EntityChanged), false, typeof(int), typeof(bool));
            Patch(typeof(PlanetFactory), nameof(PlanetFactory.UpgradeEntityWithComponents), nameof(EntityChanged), false, typeof(int), typeof(ItemProto));
            Patch(typeof(PlanetFactory), nameof(PlanetFactory.AddEntityData), nameof(EntityAdded), true, typeof(EntityData));
            Patch(typeof(PlanetFactory), nameof(PlanetFactory.Free), nameof(FactoryFreed));
            Patch(typeof(FactorySystem), nameof(FactorySystem.RemoveInserterComponent), nameof(SorterRemoved), false, typeof(int));
            Patch(typeof(GameData), nameof(GameData.LeavePlanet), nameof(LeavePlanet));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameSave), nameof(GameSave.SaveCurrentGame), new[] { typeof(string) }),
                prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(Plugin), nameof(BeginSave))) { priority = Priority.First },
                finalizer: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(Plugin), nameof(EndSave))) { priority = Priority.Last });
            Logger.LogInfo($"SorterReverser hooks installed for build {VerifiedGameBuild}; local single-player edits only.");
        }
        catch (Exception e)
        {
            Logger.LogError(e);
            Stop();
        }
    }

    private static string? GameAssemblyPath()
    {
        try
        {
            return AssemblyPaths.Choose(typeof(PlanetFactory).Assembly.Location, Paths.ManagedPath);
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogWarning("SorterReverser could not resolve the managed folder: " + e.Message);
            return null;
        }
    }

    private void Patch(Type type, string method, string hook, bool after = false, params Type[] args)
    {
        MethodInfo game = AccessTools.DeclaredMethod(type, method, args) ?? throw new MissingMethodException(type.FullName, method);
        MethodInfo self = AccessTools.DeclaredMethod(typeof(Plugin), hook) ?? throw new MissingMethodException(nameof(Plugin), hook);
        var patch = new HarmonyMethod(self) { priority = after ? Priority.Last : Priority.First };
        if (after) harmony!.Patch(game, postfix: patch);
        else harmony!.Patch(game, prefix: patch);
    }

    private void LateUpdate() => Guard(() => controller?.LateUpdate());
    private void OnDestroy() => Stop();
    private void Stop()
    {
        var old = controller;
        controller = null;
        try { old?.Dispose(); }
        finally { harmony?.UnpatchSelf(); harmony = null; }
    }

    private static void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { UnityEngine.Debug.LogException(e); }
    }

    private static void WindowUpdate(UIInserterWindow __instance) => Guard(() => controller?.Refresh(__instance));
    private static void WindowClose(UIInserterWindow __instance) => Guard(() => controller?.Close(__instance));
    private static void WindowSwitch(UIInserterWindow __instance, int __0) => controller?.Switched(__instance, __0);
    private static void Tick(GameLogic __instance, bool __runOriginal)
    {
        if (__runOriginal && controller is { HasPending: true } c) Guard(() => c.Tick(__instance));
    }
    private static bool BeginSave(ref bool __result, out CommitGate? __state)
    {
        __state = controller?.EditGate;
        if (__state is null || __state.BeginSave(GameMain.data)) return true;
        __state = null;
        __result = false;
        return false;
    }
    private static void EndSave(CommitGate? __state) => __state?.EndSave();

    private static void EntityChanged(PlanetFactory __instance, int __0) => controller?.Invalidate(__instance, __0);
    private static void EntityAdded(PlanetFactory __instance, int __result) => controller?.Invalidate(__instance, __result);
    private static void FactoryFreed(PlanetFactory __instance) => controller?.Invalidate(__instance, 0);
    private static void SorterRemoved(FactorySystem __instance, int __0) => controller?.InvalidateSorter(__instance, __0);
    private static void LeavePlanet(GameData __instance) => controller?.InvalidateWorld(__instance);
}

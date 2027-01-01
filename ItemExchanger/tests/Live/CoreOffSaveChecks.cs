using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using Bridge = ItemExchanger.IcarusIIBridge;

public sealed partial class ReplicatorProbe
{
    private const string SaveDependency = "crecheng.DSPModSave";
    private const long RoundTripPoints = 314159;
    private bool _allowRoundTripWrite;
    private GameData _worldBeforeRoundTripLoad, _worldLoadedByRoundTrip;
    private string _roundTripLoadedName;
    private int _roundTripSeed;
    private long[] _roundTripEnabledKeys;
    private string RoundTripName => "iex-core-off-" + Env("RUN");
    private string NoSidecarName => RoundTripName + "-no-sidecar";
    private string PrivateSaveFolder => Path.Combine(_root, "documents/Dyson Sphere Program/Save");

    private void VerifyCoreOffPlugins(PluginInfo main)
    {
        string[] guids = Chainloader.PluginInfos.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        string[] expected = new[] { Info.Metadata.GUID, PluginId, SaveDependency }
            .OrderBy(x => x, StringComparer.Ordinal).ToArray();
        string[] coreAssemblies = AppDomain.CurrentDomain.GetAssemblies().Select(x => x.GetName().Name)
            .Where(name => name.IndexOf("DSPCore", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        string[] refs = main.Instance.GetType().Assembly.GetReferencedAssemblies().Select(x => x.Name).ToArray();
        string depHash = Chainloader.PluginInfos.TryGetValue(SaveDependency, out var dependency) && dependency.Instance != null
            ? Hash(dependency.Location) : "missing";
        bool ok = guids.SequenceEqual(expected) && coreAssemblies.Length == 0 &&
            refs.Contains("DSPModSave") && !refs.Any(name => name.IndexOf("DSPCore", StringComparison.OrdinalIgnoreCase) >= 0) &&
            depHash == Env("SAVEMOD");
        Log("dependency_sha256=" + depHash);
        Check(ok, "dspcore-not-loaded", $"plugin GUIDs={string.Join(",", guids)}; Core assemblies={coreAssemblies.Length}; " +
            $"save dependency={dependency?.Metadata.Version}; assembly refs={string.Join(",", refs)}");
        if (!ok) throw new InvalidOperationException("unexpected dependency set in private process");
    }

    private void InstallPrivateSaveGuards()
    {
        var harmony = new Harmony(Info.Metadata.GUID);
        harmony.Patch(AccessTools.Method(typeof(GameSave), nameof(GameSave.SaveCurrentGame)),
            prefix: new HarmonyMethod(typeof(ReplicatorProbe), nameof(OnlySavePrivateRoundTrip)));
        harmony.Patch(AccessTools.Method(typeof(GameSave), nameof(GameSave.LoadCurrentGame)),
            postfix: new HarmonyMethod(typeof(ReplicatorProbe), nameof(RecordPrivateLoad)));
        // Keep native save/export hooks intact without submitting the private fixture online.
        harmony.Patch(AccessTools.Method(typeof(MilkyWayWebClient), nameof(MilkyWayWebClient.SendUploadLoginRequest)),
            prefix: new HarmonyMethod(typeof(ReplicatorProbe), nameof(DoNotUploadDuringPrivateSave)));
        harmony.Patch(AccessTools.Method(typeof(STEAMX), nameof(STEAMX.UploadScoreToLeaderboard)),
            prefix: new HarmonyMethod(typeof(ReplicatorProbe), nameof(DoNotUploadDuringPrivateSave)));
    }

    private static bool OnlySavePrivateRoundTrip(string saveName) =>
        _instance != null && _instance._allowRoundTripWrite && saveName == _instance.RoundTripName &&
        Same(GameConfig.gameSaveFolder, _instance.PrivateSaveFolder);

    private static void RecordPrivateLoad(string saveName, bool __result)
    {
        var probe = _instance;
        if (!__result || probe == null || (saveName != probe.RoundTripName && saveName != probe.NoSidecarName) ||
            !Same(GameConfig.gameSaveFolder, probe.PrivateSaveFolder)) return;
        probe._roundTripLoadedName = saveName;
        probe._worldLoadedByRoundTrip = GameMain.data;
    }

    private static bool DoNotUploadDuringPrivateSave() => _instance == null || !_instance._allowRoundTripWrite;

    private static long[] EnabledMonitorKeys(bool stopOperators = false)
    {
        var keys = new List<long>();
        foreach (var factory in GameMain.data.factories)
        {
            var traffic = factory?.cargoTraffic;
            if (traffic == null) continue;
            for (int i = 1; i < traffic.monitorCursor; i++)
            {
                ref var monitor = ref traffic.monitorPool[i];
                if (monitor.id != i || monitor.entityId <= 0 || !Bridge.IsMonitorEnabled(factory.planetId, monitor.entityId))
                    continue;
                keys.Add(((long)(uint)factory.planetId << 32) | (uint)monitor.entityId);
                if (stopOperators) monitor.SetSpawnOperator(0);
            }
        }
        keys.Sort();
        return keys.ToArray();
    }

    private void WriteRoundTripSaves()
    {
        if (!Same(GameConfig.gameSaveFolder, PrivateSaveFolder))
            throw new InvalidOperationException("refusing save outside private folder");
        string native = Path.Combine(PrivateSaveFolder, RoundTripName + ".dsv");
        string sidecar = Path.Combine(PrivateSaveFolder, RoundTripName + ".moddsv");
        string blank = Path.Combine(PrivateSaveFolder, NoSidecarName + ".dsv");
        if (File.Exists(native) || File.Exists(sidecar) || File.Exists(blank) ||
            File.Exists(Path.Combine(PrivateSaveFolder, NoSidecarName + ".moddsv")))
            throw new InvalidOperationException("refusing to overwrite a private save");

        // Stop the belt ledger and persist a different key set than the legacy fixture.
        bool paused = GameMain.isPaused;
        GameMain.Pause();
        long removedKey;
        try
        {
            var keys = EnabledMonitorKeys(stopOperators: true);
            if (keys.Length < 2 || keys.Length != Bridge.EnabledMonitorCount())
                throw new InvalidOperationException("fixture must have at least two live enabled monitors");
            removedKey = keys[0];
            Bridge.SetMonitorEnabled((int)(removedKey >> 32), (int)(uint)removedKey, false);
            _roundTripEnabledKeys = keys.Skip(1).ToArray();
            SetCycleRoundTripSettings(_roundTripEnabledKeys);
            _roundTripSeed = GameMain.data.gameDesc.galaxySeed;
            Points(RoundTripPoints);
            _allowRoundTripWrite = true;
            if (!GameSave.SaveCurrentGame(RoundTripName))
                throw new IOException("native save failed in the private test directory");
        }
        finally
        {
            _allowRoundTripWrite = false;
            if (!paused) GameMain.Resume();
        }

        File.Copy(native, blank, overwrite: false);
        string nativeHash = Hash(native), sidecarHash = Hash(sidecar), blankHash = Hash(blank);
        Log($"roundtrip_native_sha256={nativeHash}\nroundtrip_sidecar_sha256={sidecarHash}\nroundtrip_no_sidecar_sha256={blankHash}\n" +
            $"roundtrip_enabled_keys={string.Join(",", _roundTripEnabledKeys)}");
        Check(nativeHash == blankHash && Bridge.Balance() == RoundTripPoints &&
            Bridge.EnabledMonitorCount() == _roundTripEnabledKeys.Length,
            "private-native-save", $"points={Bridge.Balance()}; enabled={Bridge.EnabledMonitorCount()}; removedKey={removedKey}");
    }

    private void LoadPrivateRoundTrip(string name)
    {
        if (!Same(GameConfig.gameSaveFolder, PrivateSaveFolder) || (name != RoundTripName && name != NoSidecarName))
            throw new InvalidOperationException("refusing to load outside this request");
        var desc = GameSave.LoadGameDesc(name) ?? throw new IOException("private native save has no description");
        _worldBeforeRoundTripLoad = GameMain.data;
        _worldLoadedByRoundTrip = null;
        _roundTripLoadedName = null;
        GameSave.dontSaveToLastExit = true;
        DSPGame.StartGame(name);
        GameSave.dontSaveToLastExit = true;
        DSPGame.WillEnableSandboxTools = false;
        DSPGame.LoadWithGoalLevel = desc.goalLevel;
    }

    private bool IsFreshPrivateWorld(string name) =>
        GameMain.data != null && ReferenceEquals(GameMain.data, _worldLoadedByRoundTrip) &&
        !ReferenceEquals(GameMain.data, _worldBeforeRoundTripLoad) && _roundTripLoadedName == name &&
        GameMain.data.gameDesc.galaxySeed == _roundTripSeed &&
        Same(GameConfig.gameSaveFolder, PrivateSaveFolder);

    private void AddPrivateSaveRoundTrip()
    {
        Do("write-private-roundtrip", WriteRoundTripSaves);
        Do("load-without-sidecar", () => LoadPrivateRoundTrip(NoSidecarName));
        WaitUntil("wait-private-save-without-sidecar", 40f, 1, () => IsFreshPrivateWorld(NoSidecarName));
        Do("check-no-sidecar", () =>
            Check(IsFreshPrivateWorld(NoSidecarName) && Bridge.Balance() == 0 && Bridge.EnabledMonitorCount() == 0,
                "private-save-no-cross-world-state", $"points={Bridge.Balance()}; enabled={Bridge.EnabledMonitorCount()}"));
        Do("check-native-cycle-without-sidecar", () => CheckCycleRoundTripSettings(false));
        Do("load-with-sidecar", () => LoadPrivateRoundTrip(RoundTripName));
        WaitUntil("wait-private-save-with-sidecar", 40f, 1, () => IsFreshPrivateWorld(RoundTripName));
        Do("check-roundtrip", () =>
        {
            var keys = EnabledMonitorKeys();
            Check(IsFreshPrivateWorld(RoundTripName) && Bridge.Balance() == RoundTripPoints && keys.SequenceEqual(_roundTripEnabledKeys) &&
                Bridge.EnabledMonitorCount() == keys.Length,
                "private-save-roundtrip", $"points={Bridge.Balance()}; enabled keys={string.Join(",", keys)}");
        });
        WaitUntil("wait-cycle-migration-after-load", 4f, 3, () => CycleSavedMonitor(_cycleLegacyKey).curPeriodTickCount == 3600);
        Do("check-native-cycle-with-sidecar", () => CheckCycleRoundTripSettings(true));
    }
}

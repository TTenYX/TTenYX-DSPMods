using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using crecheng.DSPModSave;
using HarmonyLib;

namespace ItemExchanger;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency(DSPModSavePlugin.MODGUID)]
public sealed class ItemExchangerPlugin : BaseUnityPlugin, IModCanSave
{
    public const string PluginGuid = "TTenYX.DSP.ItemExchanger";
    public const string PluginName = "ItemExchanger";
    public const string PluginVersion = "0.2.0";

    internal static ManualLogSource Log;
    internal static ConfigEntry<bool> ExchangeMode;
    private static readonly Harmony Harmony = new Harmony(PluginGuid);

    private void Awake()
    {
        Log = Logger;
        ExchangeMode = Config.Bind("Shop", "ExchangeMode", false,
            "开启合成器内兑换模式（默认关闭）。 / Enable exchange mode inside the replicator (default off).");
        string build = typeof(ItemExchangerPlugin).Assembly.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 8);

        SafePatch(typeof(ExchangeRuntimePatches), "runtime");
        SafePatch(typeof(ExchangeUiPatches), "ui");
        SafePatch(typeof(ReplicatorShopPatches), "replicator shop");

        Log.LogInfo($"{PluginName} v{PluginVersion} ready; build={build}; priceTable={ItemPriceTable.SourceVersion}; " +
                     $"priceCount={ItemPriceTable.Count}");
    }

    private static void SafePatch(Type patchType, string label)
    {
        try
        {
            Harmony.PatchAll(patchType);
            Log.LogInfo($"ItemExchanger: patched {label} hooks.");
        }
        catch (Exception e)
        {
            Log.LogWarning($"ItemExchanger: failed to patch {label}: {e.Message}");
        }
    }

    private void OnDestroy()
    {
        Harmony.UnpatchSelf();
        ExchangeUi.Dispose();
    }

    public void Export(BinaryWriter w)
    {
        ExchangeSaveData.Export(w);
    }

    public void Import(BinaryReader r)
    {
        ExchangeSaveData.Import(r);
    }

    public void IntoOtherSave()
    {
        ExchangeSaveData.Reset();
        // New GUID absent: adopt a pre-rename save entry once. The next save
        // writes it under the new GUID instead.
        LegacySaveMigration.TryImportLoadedLegacyEntry();
    }
}

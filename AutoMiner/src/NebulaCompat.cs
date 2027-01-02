using System.Collections.Generic;
using BepInEx.Configuration;

namespace AutoMiner;

// The nine features the user explicitly accepts as unverified in multiplayer:
// they are off for the current multiplayer session even when the saved single
// player setting is on. Enabling one requires the native confirmation dialog;
// the confirmation only affects this session, never the saved config value.
internal static class NebulaCompat
{
    internal const string ReplaceExisting = "ReplaceExistingMiners";
    internal const string PlanetReplace = "PlanetBatch.ReplaceExisting";
    internal const string ReuseLarge = "LargeMinerReuse";
    internal const string RestoreBuried = "RestoreBuriedVeins";
    internal const string MinerSpeed = "LargeMinerSpeed300";
    internal const string AutoSupply = "AutoSupplyPendingMiners";
    internal const string AllowOutside = "AllowOutsideBuildRange";
    internal const string DensePanel = "DensePanel";
    internal const string Oil = "Oil";
    internal const string Collectors = "Collectors";

    private static readonly HashSet<string> optedIn = new();

    internal static void Reset() => optedIn.Clear();

    // Settings: in single player the saved value decides; in multiplayer the
    // session-only opt-in decides, regardless of the saved value.
    internal static bool Effective(bool active, bool optedIn, bool saved) => !active ? saved : optedIn;

    internal static bool Enabled(string key, ConfigEntry<bool> setting) =>
        Effective(NebulaPlacement.Active, optedIn.Contains(key), setting?.Value == true);

    // One-off actions (oil, collectors, dense placement): allowed without a
    // prompt outside multiplayer, or after the explicit confirmation in it.
    internal static bool Allowed(bool active, bool optedIn) => !active || optedIn;

    internal static bool Allowed(string key) => Allowed(NebulaPlacement.Active, optedIn.Contains(key));

    internal static void Enable(string key)
    {
        if (NebulaPlacement.Active) optedIn.Add(key);
    }

    internal static void Disable(string key) => optedIn.Remove(key);

    // Used by the settings checkboxes and the main-panel auto-supply switch.
    // Returns true when the feature ended up enabled.
    internal static bool ToggleSetting(string key, string featureZh, string featureEn, ConfigEntry<bool> setting)
    {
        if (!NebulaPlacement.Active)
        {
            setting.Value = !setting.Value;
            return setting.Value;
        }
        if (optedIn.Contains(key))
        {
            optedIn.Remove(key);
            return false;
        }
        AutoMinerPlugin.ConfirmNebulaFeature(key, featureZh, featureEn, () => { });
        return false;
    }

    internal static void ToggleAction(string key, string featureZh, string featureEn, System.Action run)
    {
        if (Allowed(key))
        {
            run();
            return;
        }
        AutoMinerPlugin.ConfirmNebulaFeature(key, featureZh, featureEn, () =>
        {
            NebulaCompat.Enable(key);
            run();
        });
    }
}

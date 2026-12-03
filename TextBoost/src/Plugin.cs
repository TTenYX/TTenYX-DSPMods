using System;
using System.Globalization;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace TextBoost
{
    [BepInPlugin(Guid, "TextBoost", Version)]
    [BepInProcess("DSPGAME.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "TTenYX.TextBoost";
        internal const string Version = "0.0.1";
        internal static ManualLogSource LogSource;
        private static Plugin instance;
        private static string store;
        private static int boost;
        private Harmony patches;

        private void Awake()
        {
            LogSource = Logger; instance = this;
            Language.IsChinese = () => (Localization.CurrentLanguageLCID & 1023) == 4;
            var catalog = LoadCatalog();
            Display.Initialize(catalog);
            store = Path.Combine(BepInEx.Paths.ConfigPath, Guid + ".txt");
            boost = ReadStored();
            Display.SetBoost(boost);
            try
            {
                patches = new Harmony(Guid);
                Display.Install(patches);
                GameOptionRow.Install(patches);
            }
            catch (Exception e)
            {
                Logger.LogError("TextBoost could not install its patches: " + e);
            }
            Logger.LogInfo("TextBoost ready | v" + Version + " | boost=" + boost + "px | sections=" + catalog.Sections.Count + " | state=" + store);
        }

        // Called by the in-game row. One integer is the mod's whole state; there is no config entry,
        // so nothing from this mod appears in the configuration manager.
        internal static void ApplyBoost(int pixels)
        {
            pixels = Math.Max(0, Math.Min(BoostPolicy.MaxPixels, pixels));
            if (pixels == boost) return;
            boost = pixels;
            Display.SetBoost(boost);
            try { File.WriteAllText(store, boost.ToString(CultureInfo.InvariantCulture)); }
            catch (Exception e) { LogSource?.LogWarning("Could not save the text size boost: " + e.Message); }
        }

        private static int ReadStored()
        {
            try
            {
                if (!File.Exists(store)) return 0;
                var text = File.ReadAllText(store).Trim();
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                    return Math.Max(0, Math.Min(BoostPolicy.MaxPixels, value));
            }
            catch (Exception e) { LogSource?.LogWarning("Could not read the saved text size boost: " + e.Message); }
            return 0;
        }

        private static Catalog LoadCatalog()
        {
            using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("TextBoost.Controls")
                ?? throw new InvalidOperationException("Embedded control catalog is missing.");
            using var reader = new StreamReader(stream);
            return Catalog.Read(reader);
        }

        private void OnDestroy()
        {
            try { Display.SetBoost(0); } catch (Exception e) { Logger.LogWarning(e.Message); }
            try { patches?.UnpatchSelf(); } finally { Display.Dispose(); LogSource = null; instance = null; }
        }
    }
}

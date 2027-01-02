using System;
using System.Reflection;
using BepInEx.Configuration;

namespace AutoMiner;

// Soft compatibility with CheatEnabler's instant build. CE only finishes the
// prebuilds that exist when the player arrives on a planet, so equipment
// queued afterwards waits for drones. Read its config and finalize our own
// prebuilds with the same native call.
//
// The config moved between CE versions (CheatEnabler.Patches.FactoryPatch vs
// CheatEnabler.Patches.Factory.FactoryPatch), so find the field by scanning
// the CheatEnabler assembly instead of trusting one type name.
internal static class CheatEnablerCompat
{
    private static FieldInfo immediate, architect;
    private static long lastProbe = long.MinValue;
    private static bool reported;

    internal static bool InstantBuild => Read(ref immediate, "ImmediateEnabled");

    internal static bool ArchitectMode => Read(ref architect, "ArchitectModeEnabled");

    // Test-only bridge helper: toggle the two CE switches so e2e can exercise
    // the real stock / white-ghost path. Callers restore both afterwards.
    internal static bool SetForTest(bool instant, bool architectOn)
    {
        _ = InstantBuild;
        _ = ArchitectMode;
        var immediateEntry = immediate?.GetValue(null) as ConfigEntry<bool>;
        var architectEntry = architect?.GetValue(null) as ConfigEntry<bool>;
        if (immediateEntry == null || architectEntry == null)
        {
            AutoMinerPlugin.Note($"cheat-enabler SetForTest missing immediate={immediateEntry != null} architect={architectEntry != null}");
            return false;
        }
        immediateEntry.Value = instant;
        architectEntry.Value = architectOn;
        var ok = InstantBuild == instant && ArchitectMode == architectOn;
        AutoMinerPlugin.Note($"cheat-enabler SetForTest target=({instant},{architectOn}) after=({InstantBuild},{ArchitectMode}) ok={ok}");
        return ok;
    }

    private static bool Read(ref FieldInfo field, string name)
    {
        if (field == null) Probe();
        var value = field?.GetValue(null) as ConfigEntry<bool>;
        if (!reported && (immediate != null || architect != null))
        {
            reported = true;
            AutoMinerPlugin.Note($"cheat-enabler detected: instant={Value(immediate)}, architect={Value(architect)}");
        }
        return value?.Value == true;
    }

    private static bool? Value(FieldInfo field) => (field?.GetValue(null) as ConfigEntry<bool>)?.Value;

    // Cheap retries: the CE assembly may load after our Awake.
    private static void Probe()
    {
        // Environment.TickCount keeps this callable without a Unity scene.
        var now = Environment.TickCount;
        if (now - lastProbe < 3000 && lastProbe != long.MinValue) return;
        lastProbe = now;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = assembly.GetName().Name;
            if (name == null || !name.StartsWith("CheatEnabler", StringComparison.OrdinalIgnoreCase)) continue;
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = Array.FindAll(ex.Types, t => t != null);
            }
            foreach (var type in types)
            {
                if (type == null) continue;
                immediate ??= ConfigField(type, "ImmediateEnabled");
                architect ??= ConfigField(type, "ArchitectModeEnabled");
            }
            if (immediate != null || architect != null) return;
        }
    }

    private static FieldInfo ConfigField(Type type, string name)
    {
        var field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        return field != null && field.FieldType == typeof(ConfigEntry<bool>) ? field : null;
    }
}

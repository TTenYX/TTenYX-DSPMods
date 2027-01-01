using System.Runtime.CompilerServices;

namespace BlueprintPlus.Data;

internal static class BlueprintExtStore
{
    private static readonly ConditionalWeakTable<BlueprintData, BlueprintExtensionData> States =
        new ConditionalWeakTable<BlueprintData, BlueprintExtensionData>();

    internal static BlueprintExtensionData Get(BlueprintData blueprint)
    {
        return States.GetOrCreateValue(blueprint);
    }

    internal static bool TryGet(BlueprintData blueprint, out BlueprintExtensionData state)
    {
        return States.TryGetValue(blueprint, out state);
    }

    internal static void Clear(BlueprintData blueprint)
    {
        if (blueprint != null) States.Remove(blueprint);
    }

    internal static byte GetAnchor(BlueprintData blueprint)
    {
        if (blueprint == null) return 0;
        return States.TryGetValue(blueprint, out BlueprintExtensionData state) ? state.AnchorType : (byte)0;
    }

    internal static void SetAnchor(BlueprintData blueprint, byte anchorType)
    {
        if (blueprint != null) States.GetOrCreateValue(blueprint).AnchorType = anchorType;
    }
}

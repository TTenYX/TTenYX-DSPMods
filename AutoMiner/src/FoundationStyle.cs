namespace AutoMiner;

internal static class FoundationStyle
{
    internal const int NativeNoDecal = 7;

    // Fields live on the same tool instance whether the reform menu is open or closed.
    // Never forward native zero (unreformed) or use the player's bury/restore switches.
    internal static (int Type, int Color) Read(Player player) => ReadTool(player?.controller?.actionBuild?.reformTool);

    internal static (int Type, int Color) ReadTool(BuildTool_Reform tool) => tool == null
        ? (NativeNoDecal, 0)
        : (tool.brushType is >= 1 and <= NativeNoDecal ? tool.brushType : NativeNoDecal,
           tool.brushColor is >= 0 and <= 31 ? tool.brushColor : 0);
}

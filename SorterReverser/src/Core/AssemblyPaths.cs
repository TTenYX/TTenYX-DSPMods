using System;
using System.IO;

namespace SorterReverser.Core;

// Some BepInEx preloaders load Assembly-CSharp from a byte array, so
// Assembly.Location is empty. Resolve the installed file without guessing.
internal static class AssemblyPaths
{
    internal const string GameAssemblyName = "Assembly-CSharp.dll";

    internal static string? Choose(string? location, string? managedFolder)
    {
        if (!string.IsNullOrEmpty(location) && File.Exists(location)) return location;
        if (string.IsNullOrEmpty(managedFolder)) return null;
        string candidate = Path.Combine(managedFolder, GameAssemblyName);
        return File.Exists(candidate) ? candidate : null;
    }
}

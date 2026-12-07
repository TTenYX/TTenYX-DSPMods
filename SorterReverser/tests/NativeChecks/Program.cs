using System.Security.Cryptography;
using SorterReverser.Tests;

try
{
    const string expected = SorterReverser.Plugin.VerifiedAssemblySha256;
    using var assembly = File.OpenRead(typeof(PlanetFactory).Assembly.Location);
    string actual = Convert.ToHexString(SHA256.HashData(assembly)).ToLowerInvariant();
    Console.WriteLine($"native Assembly-CSharp SHA256={actual}");
    if (expected != actual) throw new InvalidOperationException("Static evidence is pinned to 0.10.35.29642; re-audit this assembly first.");
    return NativeCases.Run(Console.WriteLine) ? 0 : 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FAIL native harness: {ex}");
    return 1;
}

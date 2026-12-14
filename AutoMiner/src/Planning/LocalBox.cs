using System.Numerics;

namespace AutoMiner.Planning;

// Immutable prefab-space collider data detached on the main thread.
internal readonly struct LocalBox
{
    internal readonly Vector3 Center, Extent;
    internal readonly Quaternion Rotation;

    internal LocalBox(Vector3 center, Vector3 extent, Quaternion rotation) =>
        (Center, Extent, Rotation) = (center, extent, rotation);
}

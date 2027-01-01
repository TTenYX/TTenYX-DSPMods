using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlueprintPlus.Features;

/// <summary>
/// Mirrors the grid mapping used by BuildTool_BlueprintPaste.AddReformGridId so a
/// vein position can be tested against the cells that the native auto-foundation
/// pass actually kept. Kept free of game types for offline checks.
/// </summary>
internal static class AutoFoundationGridMap
{
    internal static bool IsUnderAnyGrid(Vector3 position, HashSet<int> gridIds, int segment,
        int latitudeCount, Func<int, int> longitudeSegmentCount)
    {
        if (gridIds == null || gridIds.Count == 0 || longitudeSegmentCount == null) return false;
        if (segment <= 0 || latitudeCount <= 0 || position.sqrMagnitude <= 0f) return false;

        Vector3 normal = position.normalized;
        float latitude = MathF.Asin(Mathf.Clamp(normal.y, -0.99999f, 0.99999f));
        float longitude = MathF.Atan2(normal.x, 0f - normal.z);
        float latitudeGrid = latitude / (MathF.PI * 2f) * segment * 5f;
        int halfLatitude = latitudeCount / 2;
        int longitudeSegments = longitudeSegmentCount((int)Mathf.Abs(latitudeGrid / 5f));
        if (longitudeSegments <= 0) return false;
        float longitudeGrid = longitude / (MathF.PI * 2f) * longitudeSegments * 5f;
        int halfLongitude = longitudeSegments * 5 / 2;

        int y = (int)((latitudeGrid >= 0f) ? latitudeGrid : ((float)halfLatitude - latitudeGrid));
        if (longitudeGrid > (float)halfLongitude)
        {
            longitudeGrid = longitudeGrid - (float)(longitudeSegments * 5) - 1f;
        }
        else if (longitudeGrid < (float)(-halfLongitude))
        {
            longitudeGrid = (float)(longitudeSegments * 5) + longitudeGrid + 1f;
        }

        int x = (int)((longitudeGrid >= 0f) ? longitudeGrid : ((float)halfLongitude - longitudeGrid));
        int parity = (x + y + (((halfLongitude - 1 - x) * (halfLatitude - 1 - y) < 0) ? 1 : 0)) % 2;
        if (parity != 0)
        {
            return gridIds.Contains((x << 16) | y);
        }

        float fraction = longitudeGrid - ((longitudeGrid > 0f)
            ? (float)(int)longitudeGrid
            : (Mathf.Ceil(longitudeGrid) - 1f));
        if (fraction < 0.8f)
        {
            int lower = ((x < halfLongitude)
                ? ((x == 0) ? halfLongitude : (x - 1))
                : ((x == 2 * halfLongitude - 1) ? (halfLongitude - 1) : (x + 1)));
            if (gridIds.Contains((lower << 16) | y)) return true;
        }
        if (fraction > 0.2f)
        {
            int upper = ((x >= halfLongitude)
                ? ((x != halfLongitude) ? (x - 1) : 0)
                : ((x == halfLongitude - 1) ? (2 * halfLongitude - 1) : (x + 1)));
            if (gridIds.Contains((upper << 16) | y)) return true;
        }
        return false;
    }
}

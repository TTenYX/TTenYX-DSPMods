using System;
using UnityEngine;

namespace BlueprintPlus.UI;

internal enum HintSignalKind
{
    Unknown,
    General,
    Item,
    Vein,
    Recipe,
    Tech,
}

/// <summary>
/// Pure helpers shared by the inspector's belt-marker and logistics tiles.
/// Signal ranges mirror SignalProtoSet.IconSprite; the station slot layout
/// matches BuildingParameters (item, local, remote, itemCountMax, keep, inc).
/// </summary>
internal static class InspectorTipRules
{
    internal static HintSignalKind ClassifySignal(int signalId)
    {
        if (signalId <= 0) return HintSignalKind.Unknown;
        if (signalId < 1000) return HintSignalKind.General;
        if (signalId < 12000) return HintSignalKind.Item;
        if (signalId < 20000) return HintSignalKind.Vein;
        if (signalId < 40000) return HintSignalKind.Recipe;
        if (signalId < 60000) return HintSignalKind.Tech;
        return HintSignalKind.Unknown;
    }

    internal static int ReadItemCountMax(int[] parameters, int slot)
    {
        if (parameters == null || slot < 0) return 0;
        int index = slot * 6 + 3;
        if (index < 0 || index >= parameters.Length) return 0;
        return Math.Max(0, parameters[index]);
    }

    /// <summary>
    /// Keep a native simple tooltip inside the tip canvas. UIItemTip clamps
    /// itself, but UIButtonTip does not; anchoredPosition is expressed against
    /// the tip's anchor (corner) inside the parent rect.
    /// </summary>
    internal static Vector2 ClampTipPosition(Vector2 pos, Vector2 anchorMin, Rect parentRect, Rect tipRect)
    {
        if (parentRect.width <= 0f || parentRect.height <= 0f || tipRect.width <= 0f || tipRect.height <= 0f) return pos;
        float anchorX = parentRect.xMin + anchorMin.x * parentRect.width + pos.x;
        float anchorY = parentRect.yMin + anchorMin.y * parentRect.height + pos.y;
        float left = anchorX + tipRect.xMin;
        float right = anchorX + tipRect.xMax;
        float bottom = anchorY + tipRect.yMin;
        float top = anchorY + tipRect.yMax;
        float dx = 0f;
        float dy = 0f;
        if (left < parentRect.xMin) dx += parentRect.xMin - left;
        if (right > parentRect.xMax) dx -= right - parentRect.xMax;
        if (bottom < parentRect.yMin) dy += parentRect.yMin - bottom;
        if (top > parentRect.yMax) dy -= top - parentRect.yMax;
        if (Math.Abs(dx) <= 0.01f && Math.Abs(dy) <= 0.01f) return pos;
        return new Vector2(Mathf.Round(pos.x + dx), Mathf.Round(pos.y + dy));
    }
}

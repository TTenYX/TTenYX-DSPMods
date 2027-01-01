using System;
using System.Collections.Generic;
using System.IO;
using BlueprintPlus.Core;
using HarmonyLib;

namespace BlueprintPlus.Data;

[HarmonyPatch]
internal static class BlueprintDataPatches
{
    private const int MaxExtensionBytes = 16 * 1024 * 1024;
    private static readonly HashSet<string> LoggedErrors = new HashSet<string>();

    [HarmonyPatch(typeof(BlueprintData), nameof(BlueprintData.Reset))]
    [HarmonyPostfix]
    private static void AfterReset(BlueprintData __instance)
    {
        BlueprintExtStore.Clear(__instance);
    }

    [HarmonyPatch(typeof(BlueprintData), nameof(BlueprintData.ResetAsEmpty))]
    [HarmonyPostfix]
    private static void AfterResetAsEmpty(BlueprintData __instance)
    {
        BlueprintExtStore.Clear(__instance);
    }

    [HarmonyPatch(typeof(BlueprintData), nameof(BlueprintData.ResetContentAsEmpty))]
    [HarmonyPostfix]
    private static void AfterResetContentAsEmpty(BlueprintData __instance)
    {
        BlueprintExtStore.Clear(__instance);
    }

    [HarmonyPatch(typeof(BlueprintData), nameof(BlueprintData.Import))]
    [HarmonyPostfix]
    private static void AfterImport(BlueprintData __instance, BinaryReader __0)
    {
        try
        {
            BlueprintExtStore.Clear(__instance);
            BinaryReader reader = __0;
            if (reader == null || reader.BaseStream == null)
                return;

            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (remaining <= 0)
                return;
            if (remaining > MaxExtensionBytes)
            {
                WarnOnce("too-large", "Blueprint extension tail is too large; ignored.");
                return;
            }

            byte[] tail = reader.ReadBytes((int)remaining);
            BlueprintExtensionData decoded = BlueprintExtensionCodec.Decode(tail);
            BlueprintExtStore.Get(__instance).CopyFrom(decoded);

            if (!string.IsNullOrEmpty(decoded.Error))
                WarnOnce(decoded.Error, "Blueprint extension tail issue: " + decoded.Error);

            if (decoded.HasV4)
            {
                BlueprintLegacyMigration.TryApply(__instance, decoded);
            }
        }
        catch (Exception e)
        {
            WarnOnce(e.GetType().Name + ":" + e.Message, "Blueprint Import postfix failed (blueprint kept vanilla data): " + e);
        }
    }

    [HarmonyPatch(typeof(BlueprintData), nameof(BlueprintData.Export))]
    [HarmonyPostfix]
    private static void AfterExport(BlueprintData __instance, BinaryWriter __0)
    {
        if (!RuntimeState.WorldEditsAllowed) return;
        try
        {
            BinaryWriter writer = __0;
            if (writer == null) return;
            BlueprintExtensionData state = BlueprintExtStore.Get(__instance);
            byte[] encoded = BlueprintExtensionCodec.Encode(state);
            writer.Write(encoded);
        }
        catch (Exception e)
        {
            WarnOnce("export:" + e.GetType().Name + ":" + e.Message,
                "Blueprint Export postfix failed (vanilla blueprint data was not changed by this error): " + e);
        }
    }

    private static void WarnOnce(string key, string message)
    {
        if (LoggedErrors.Contains(key)) return;
        LoggedErrors.Add(key);
        BlueprintPlusPlugin.Log.LogWarning(message);
    }
}

internal static class BlueprintExtensionDataExtensions
{
    internal static void CopyFrom(this BlueprintExtensionData target, BlueprintExtensionData source)
    {
        target.Clear();
        if (source == null) return;
        target.HasV4 = source.HasV4;
        target.AnchorType = source.AnchorType;
        target.AutoReformMode = source.AutoReformMode;
        target.CustomTlvs.AddRange(source.CustomTlvs);
        target.LegacyReforms.AddRange(source.LegacyReforms);
        target.HasLegacyColors = source.HasLegacyColors;
        target.LegacyColors = (uint[])source.LegacyColors.Clone();
        target.HasChecksumBlock = source.HasChecksumBlock;
        target.ChecksumValid = source.ChecksumValid;
        target.Error = source.Error;
    }
}

internal static class BlueprintLegacyMigration
{
    internal static void TryApply(BlueprintData data, BlueprintExtensionData ext)
    {
        try
        {
            if (data == null || ext == null) return;
            if (data.reformData == null) data.reformData = new BPReformData();

            if (ext.LegacyReforms.Count > 0 && data.areas != null && data.areas.Length > 0)
            {
                var arrays = new Dictionary<int, byte[]>();
                for (int i = 0; i < ext.LegacyReforms.Count; i++)
                {
                    LegacyReformRecord rec = ext.LegacyReforms[i];
                    if (rec.AreaIndex < 0 || rec.AreaIndex >= data.areas.Length) continue;
                    BlueprintArea area = data.areas[rec.AreaIndex];
                    if (area == null || area.width <= 0 || area.height <= 0) continue;

                    byte[] pixels;
                    if (!arrays.TryGetValue(rec.AreaIndex, out pixels))
                    {
                        pixels = new byte[area.width * area.height];
                        arrays[rec.AreaIndex] = pixels;
                    }

                    int x = (int)Math.Round(rec.RawX);
                    int y = (int)Math.Round(rec.RawY);
                    int segmentWidth = area.areaSegments * 5;
                    if (segmentWidth > 0 && x >= segmentWidth) x -= segmentWidth;
                    if (x < 0 || y < 0 || x >= area.width || y >= area.height) continue;

                    pixels[y * area.width + x] = (byte)((rec.Type << 5) + (rec.Color & 31));
                }

                var rects = new List<BPReformRect>(32);
                uint[] open = null;
                for (int i = 0; i < data.areas.Length; i++)
                {
                    byte[] pixels;
                    if (!arrays.TryGetValue(i, out pixels)) continue;
                    BlueprintArea area = data.areas[i];
                    BlueprintUtils.GenerateReformRect(ref rects, ref open, pixels, area.width, area.height, (byte)i);
                }
                data.reformData.rects = rects.ToArray();
            }

            if (ext.HasLegacyColors && ext.LegacyColors != null && ext.LegacyColors.Length == 16)
            {
                data.reformData.customReformColors = (uint[])ext.LegacyColors.Clone();
                data.reformData.customReformColorMask = 0xFFFFu;
            }
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Legacy BPT foundation migration failed; vanilla data kept: " + e.Message);
        }
    }
}

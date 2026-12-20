using System;
using System.Collections;
using System.IO;
using System.Reflection;

namespace ItemExchanger;

/// <summary>
/// One-way, read-only bridge for saves written under the mod's former GUID.
/// DSPModSave keeps an already-loaded .moddsv index in private static fields.
/// When the new GUID has no entry it calls IntoOtherSave(); at that point we can
/// copy the legacy entry into memory, and the next normal save writes it under
/// the new GUID (the old key is no longer registered and is dropped).
/// </summary>
internal static class LegacySaveMigration
{
    internal const string LegacyGuid = "TTenYX.DSP.FlowTradeMeter";
    private const BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;

    internal static bool TryImportLoadedLegacyEntry()
    {
        try
        {
            Type plugin = typeof(crecheng.DSPModSave.DSPModSavePlugin);
            FieldInfo entriesField = plugin.GetField("saveEntries", StaticPrivate);
            FieldInfo streamField = plugin.GetField("currentFileStream", StaticPrivate);
            IDictionary entries = entriesField?.GetValue(null) as IDictionary;
            Stream stream = streamField?.GetValue(null) as Stream;
            if (entries == null || stream == null)
            {
                return false;
            }

            object entry = null;
            foreach (DictionaryEntry pair in entries)
            {
                if (string.Equals(pair.Key as string, LegacyGuid, StringComparison.Ordinal))
                {
                    entry = pair.Value;
                    break;
                }
            }
            if (entry == null)
            {
                return false;
            }

            Type entryType = entry.GetType();
            long begin = Convert.ToInt64(entryType.GetField("begin").GetValue(entry));
            long end = Convert.ToInt64(entryType.GetField("end").GetValue(entry));
            long length = end - begin;
            if (length <= 0 || length > 64 * 1024 * 1024)
            {
                return false;
            }
            byte[] bytes = new byte[(int)length];
            long restore = stream.Position;
            try
            {
                stream.Position = begin;
                int total = 0;
                while (total < bytes.Length)
                {
                    int read = stream.Read(bytes, total, bytes.Length - total);
                    if (read <= 0) break;
                    total += read;
                }
                if (total != bytes.Length)
                {
                    return false;
                }
            }
            finally
            {
                stream.Position = restore;
            }

            using (var memory = new MemoryStream(bytes, false))
            using (var reader = new BinaryReader(memory))
            {
                ExchangeSaveData.Import(reader);
            }
            ItemExchangerPlugin.Log?.LogInfo(
                "ItemExchanger: migrated save data from legacy GUID " + LegacyGuid +
                "; balance=" + ExchangeSaveData.Balance + "; enabledMonitors=" + ExchangeSaveData.EnabledCount);
            return true;
        }
        catch (Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: legacy save migration failed: " + e.Message);
            return false;
        }
    }
}

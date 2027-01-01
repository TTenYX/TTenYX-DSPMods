using System;
using System.IO;
using System.Text;
using BlueprintPlus.Data;

namespace BlueprintPlus.Features;

/// <summary>Per-save shortcuts only. Neither the UI nor the referenced blueprints belong to this block.</summary>
internal static class QuickBlueprintShelf
{
    internal const int DefaultRows = 2, DefaultColumns = 5, DefaultDisplayRows = 2,
        MaxRows = 10, MaxColumns = 10, MaxSlots = 100;
    private const int LegacyColumns = 5, LegacyDisplayRows = 2;
    private const int LegacySlotCount = 20, ExtendedSlotCount = 50;
    private const uint MagicV1 = 0x31534251; // QBS1: 20 slots.
    private const uint MagicV2 = 0x32534251; // QBS2: 50 slots, whole-row capacity only.
    private const uint MagicV3 = 0x33534251; // QBS3: 100 slots, rows/columns/display rows as three bytes.
    // Magic and layout, fixed slot count of (ushort LE byte length + UTF-8), CRC32 LE.
    private const int MaxPathBytes = 4096;
    private const int MaxSlotBytes = sizeof(ushort) + MaxPathBytes;
    private const int MaxBlockBytes = sizeof(uint) + 3 + MaxSlots * MaxSlotBytes + sizeof(uint);
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly object Gate = new object();
    private static int _revision;
    private static (int rows, int columns, int displayRows) _layout = (DefaultRows, DefaultColumns, DefaultDisplayRows);
    private static string[] _slots = new string[MaxSlots];

    // A failed vanilla save has no Export. The next BeforeSave on this thread
    // replaces that pending snapshot rather than reusing or stacking it.
    [ThreadStatic] private static byte[] _pendingSave;
    internal static Action<string> ImportWarning;

    internal static int Revision { get { lock (Gate) return _revision; } }
    internal static (int rows, int columns, int displayRows) Layout { get { lock (Gate) return _layout; } }
    internal static int Capacity { get { lock (Gate) return ActiveCapacity; } }

    // The display preference limits the viewport, not which indices can be accessed.
    private static int ActiveCapacity => _layout.rows * _layout.columns;
    private static bool InCapacity(int index) => index >= 0 && index < ActiveCapacity;

    internal static string Get(int index)
    {
        lock (Gate) return InCapacity(index) ? _slots[index] : null;
    }

    internal static bool Set(int index, string relativeOrNull)
    {
        if (relativeOrNull != null && !Normalize(relativeOrNull, out relativeOrNull)) return false;
        lock (Gate)
        {
            if (!InCapacity(index) || _slots[index] == relativeOrNull) return false;
            _slots[index] = relativeOrNull;
            _revision++;
            return true;
        }
    }

    internal static bool Swap(int a, int b)
    {
        lock (Gate)
        {
            if (!InCapacity(a) || !InCapacity(b) || _slots[a] == _slots[b]) return false;
            (_slots[a], _slots[b]) = (_slots[b], _slots[a]);
            _revision++;
            return true;
        }
    }

    internal static bool Configure(int rows, int columns, int displayRows)
    {
        lock (Gate) return ConfigureLocked((rows, columns, displayRows));
    }

    internal static bool Resize(int count)
    {
        lock (Gate)
        {
            var (_, columns, displayRows) = _layout;
            return count % columns == 0 && ConfigureLocked((count / columns, columns, displayRows));
        }
    }

    private static bool ValidLayout((int rows, int columns, int displayRows) layout) =>
        layout.rows >= 1 && layout.rows <= MaxRows && layout.columns >= 1 && layout.columns <= MaxColumns &&
        layout.displayRows >= 1 && layout.displayRows <= MaxRows;

    private static bool ConfigureLocked((int rows, int columns, int displayRows) layout)
    {
        if (!ValidLayout(layout) || layout == _layout) return false;
        _layout = layout; // Reflow by index; shrinking hides but never drops a shortcut.
        _revision++;
        return true;
    }

    internal enum AddResult { Invalid, Added, ExpandedAndAdded, ExpandedButFull, Full }

    internal static AddResult AddNext(string relative, out int index)
    {
        index = -1;
        if (!Normalize(relative, out var path)) return AddResult.Invalid;

        lock (Gate)
        {
            int capacity = ActiveCapacity;
            int free = Array.FindIndex(_slots, 0, capacity, IsEmpty);
            bool expanded = free < 0;
            if (expanded)
            {
                if (_layout.rows == MaxRows) return AddResult.Full;
                ++_layout.rows;
                free = Array.FindIndex(_slots, capacity, _layout.columns, IsEmpty);
            }
            ++_revision;
            // A previously hidden row can be full; reveal it, never overwrite it or skip a row.
            if (free < 0) return AddResult.ExpandedButFull;
            _slots[free] = path;
            index = free;
            return expanded ? AddResult.ExpandedAndAdded : AddResult.Added;
        }
    }

    private static bool IsEmpty(string slot) => slot == null;

    internal static void Reset() => Replace((DefaultRows, DefaultColumns, DefaultDisplayRows), new string[MaxSlots]);

    private static void Replace((int rows, int columns, int displayRows) layout, string[] slots)
    {
        lock (Gate)
        {
            _layout = layout;
            _slots = slots;
            _revision++;
        }
    }

    internal static void BeforeSave() => _pendingSave = Encode();

    internal static void Export(BinaryWriter writer)
    {
        byte[] bytes = _pendingSave;
        _pendingSave = null;
        writer.Write(bytes ?? Encode());
    }

    private static byte[] Encode()
    {
        int rows, columns, displayRows;
        string[] slots;
        lock (Gate)
        {
            (rows, columns, displayRows) = _layout;
            slots = (string[])_slots.Clone();
        }
        // Keep the oldest wire format that can represent the whole snapshot, including hidden slots.
        int capacity = rows * columns;
        uint magic = MagicV3;
        int slotCount = MaxSlots;
        if (columns == LegacyColumns && displayRows == LegacyDisplayRows)
        {
            int needed = Math.Max(capacity, Array.FindLastIndex(slots, static path => path != null) + 1);
            if (needed <= LegacySlotCount) (magic, slotCount) = (MagicV1, LegacySlotCount);
            else if (needed <= ExtendedSlotCount) (magic, slotCount) = (MagicV2, ExtendedSlotCount);
        }
        using var buffer = new MemoryStream();
        using var block = new BinaryWriter(buffer, Utf8, true);
        block.Write(magic);
        if (magic == MagicV3)
        {
            block.Write((byte)rows);
            block.Write((byte)columns);
            block.Write((byte)displayRows);
        }
        else block.Write((byte)capacity);
        for (int i = 0; i < slotCount; i++)
        {
            string path = slots[i];
            byte[] data = path == null ? Array.Empty<byte>() : Utf8.GetBytes(path);
            block.Write((ushort)data.Length);
            block.Write(data);
        }
        block.Write(Crc32.Compute(buffer.GetBuffer(), 0, (int)buffer.Length));
        return buffer.ToArray();
    }

    internal static void Import(BinaryReader reader)
    {
        // DSPCore supplies one isolated stream per mod. Validate the whole
        // block before publishing even the first slot; never merge with the old save.
        try
        {
            byte[] bytes = reader.ReadBytes(MaxBlockBytes + 1);
            if (bytes.Length > MaxBlockBytes) throw new InvalidDataException("block too large");
            using var stream = new MemoryStream(bytes, false);
            using var block = new BinaryReader(stream, Utf8);
            uint magic = block.ReadUInt32();
            int slotCount = magic switch
            {
                MagicV1 => LegacySlotCount,
                MagicV2 => ExtendedSlotCount,
                MagicV3 => MaxSlots,
                _ => throw new InvalidDataException("unknown format")
            };
            int layoutBytes = magic == MagicV3 ? 3 : 1;
            if (bytes.Length > sizeof(uint) + layoutBytes + slotCount * MaxSlotBytes + sizeof(uint))
                throw new InvalidDataException("block too large");

            (int rows, int columns, int displayRows) layout;
            if (magic == MagicV3)
                layout = (block.ReadByte(), block.ReadByte(), block.ReadByte());
            else
            {
                int capacity = block.ReadByte();
                // Earlier QBS1 writers could save partial rows. Don't shift the original slot indices.
                bool validCapacity = magic == MagicV1 ? capacity >= 2 && capacity <= LegacySlotCount
                    : capacity >= LegacyColumns && capacity <= ExtendedSlotCount && capacity % LegacyColumns == 0;
                if (!validCapacity) throw new InvalidDataException("invalid capacity");
                layout = ((capacity + LegacyColumns - 1) / LegacyColumns, LegacyColumns, LegacyDisplayRows);
            }
            if (!ValidLayout(layout)) throw new InvalidDataException("invalid layout");

            var slots = new string[MaxSlots];
            for (int i = 0; i < slotCount; i++)
            {
                int length = block.ReadUInt16();
                if (length == 0) continue;
                if (length > MaxPathBytes || length > stream.Length - stream.Position - sizeof(uint))
                    throw new InvalidDataException("invalid path length");
                if (!Normalize(Utf8.GetString(block.ReadBytes(length)), out slots[i]))
                    throw new InvalidDataException("unsafe blueprint path");
            }
            if (stream.Length - stream.Position != sizeof(uint) ||
                block.ReadUInt32() != Crc32.Compute(bytes, 0, bytes.Length - sizeof(uint)))
                throw new InvalidDataException("invalid checksum or trailing data");
            Replace(layout, slots);
        }
        catch (Exception e)
        {
            Reset();
            ImportWarning?.Invoke(e.Message);
        }
    }

    internal static bool TryRelative(string root, string full, out string relative)
    {
        relative = null;
        try
        {
            if (!Absolute(root) || !Absolute(full)) return false;
            string prefix = RootPrefix(root);
            string file = Path.GetFullPath(full);
            if (!file.StartsWith(prefix, PathComparison) || !Normalize(file.Substring(prefix.Length), out string path))
                return false;
            if (!CheckComponents(prefix, path, out _)) return false;
            relative = path;
            return true;
        }
        catch (Exception) { return false; }
    }

    internal static bool TryFullPath(string root, string relative, out string full)
    {
        full = null;
        try
        {
            if (!Absolute(root) || !Normalize(relative, out string path)) return false;
            return CheckComponents(RootPrefix(root), path, out full);
        }
        catch (Exception) { return false; }
    }

    private static StringComparison PathComparison => Path.DirectorySeparatorChar == '\\'
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool Absolute(string path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return false;
        // On Windows both "C:file" and "/file" are rooted but drive-relative.
        return Path.DirectorySeparatorChar != '\\' || Path.GetPathRoot(path).Length >= 3;
    }

    private static string RootPrefix(string root) =>
        Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

    // Reject symlinks/junctions below the game's trusted root, including the
    // leaf. Missing files are legal shortcuts: the caller decides when to rebind.
    private static bool CheckComponents(string prefix, string path, out string full)
    {
        full = null;
        string candidate = Path.GetFullPath(Path.Combine(prefix, path.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(prefix, PathComparison)) return false;
        string current = prefix;
        string[] parts = path.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            try
            {
                var attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0) return false;
                bool directory = (attributes & FileAttributes.Directory) != 0;
                bool needsDirectory = i < parts.Length - 1;
                if (directory != needsDirectory) return false;
            }
            // No descendant can exist. Avoid probing a long chain of missing folders.
            catch (FileNotFoundException) { break; }
            catch (DirectoryNotFoundException) { break; }
        }
        full = candidate;
        return true;
    }

    private static bool Normalize(string input, out string relative)
    {
        relative = null;
        if (string.IsNullOrEmpty(input) || input.Length > MaxPathBytes ||
            !input.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return false;
        string path = input.Replace('\\', '/');
        foreach (string part in path.Split('/'))
        {
            if (part.Length == 0 || part.Length > 255 || part.EndsWith(".", StringComparison.Ordinal) ||
                part.EndsWith(" ", StringComparison.Ordinal) || IsDevice(part)) return false;
            foreach (char c in part)
                if (c < ' ' || "<>:\"|?*".IndexOf(c) >= 0) return false;
        }
        try { if (Utf8.GetByteCount(path) > MaxPathBytes) return false; }
        catch (EncoderFallbackException) { return false; }
        relative = path;
        return true;
    }

    private static bool IsDevice(string part)
    {
        int dot = part.IndexOf('.');
        string name = (dot < 0 ? part : part.Substring(0, dot)).TrimEnd(' ').ToUpperInvariant();
        return name == "CON" || name == "PRN" || name == "AUX" || name == "NUL" ||
               name == "CONIN$" || name == "CONOUT$" ||
               (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) ||
                                     name.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".IndexOf(name[3]) >= 0);
    }
}

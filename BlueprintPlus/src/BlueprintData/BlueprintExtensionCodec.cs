using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BlueprintPlus.Data;

internal sealed class RawBlueprintTlv
{
    internal string Key = "";
    internal byte[] Data = Array.Empty<byte>();
}

internal struct LegacyReformRecord
{
    internal byte Kind;
    internal int AreaIndex;
    internal int Type;
    internal int Color;
    internal float RawY;
    internal float RawX;
}

internal sealed class BlueprintExtensionData
{
    internal bool HasV4;
    internal byte AnchorType;
    internal byte AutoReformMode;
    internal readonly List<RawBlueprintTlv> CustomTlvs = new List<RawBlueprintTlv>();
    internal readonly List<LegacyReformRecord> LegacyReforms = new List<LegacyReformRecord>();
    internal bool HasLegacyColors;
    internal uint[] LegacyColors = new uint[16];
    internal bool HasChecksumBlock;
    internal bool ChecksumValid;
    internal string Error;

    internal void Clear()
    {
        HasV4 = false;
        AnchorType = 0;
        AutoReformMode = 0;
        CustomTlvs.Clear();
        LegacyReforms.Clear();
        HasLegacyColors = false;
        LegacyColors = new uint[16];
        HasChecksumBlock = false;
        ChecksumValid = false;
        Error = null;
    }
}

/// <summary>
/// Reads and writes the BlueprintTweaks v4 tail and a BlueprintPlus integrity footer.
/// Pure managed code; deliberately never touches Unity or game assemblies.
/// </summary>
internal static class BlueprintExtensionCodec
{
    internal const byte BptVersion = 4;
    private static readonly byte[] Magic = { 0x42, 0x50, 0x54, 0x4F }; // BPTO
    private const byte FooterVersion = 1;
    private const int FooterHeaderSize = 16;
    private const int FooterCrcSize = 4;
    private const int MaxTlvCount = 4096;
    private const int MaxTlvKeyLength = 4096;

    internal static BlueprintExtensionData Decode(byte[] tail)
    {
        var result = new BlueprintExtensionData();
        if (tail == null || tail.Length == 0)
        {
            return result;
        }

        try
        {
            using (var stream = new MemoryStream(tail, false))
            using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                byte version = reader.ReadByte();
                if (version < 1 || version > BptVersion)
                {
                    result.Error = "unsupported BPT extension version " + version;
                    return result;
                }

                result.HasV4 = true;

                bool hasOldData = version >= 3 ? reader.ReadByte() == 1 : version >= 1;
                if (hasOldData)
                {
                    int count = reader.ReadInt32();
                    if (count < 0 || count > 1048576)
                        throw new InvalidDataException("legacy foundation count out of range");

                    for (int i = 0; i < count; i++)
                    {
                        var record = new LegacyReformRecord
                        {
                            Kind = reader.ReadByte(),
                            AreaIndex = reader.ReadInt32(),
                            Type = reader.ReadInt32(),
                            Color = reader.ReadInt32(),
                            RawY = reader.ReadSingle(),
                            RawX = reader.ReadSingle()
                        };
                        result.LegacyReforms.Add(record);
                    }

                    if (version >= 2 && reader.ReadBoolean())
                    {
                        for (int i = 0; i < 16; i++)
                        {
                            float r = reader.ReadSingle();
                            float g = reader.ReadSingle();
                            float b = reader.ReadSingle();
                            float a = reader.ReadSingle();
                            result.LegacyColors[i] = PackColor(r, g, b, a);
                        }
                        result.HasLegacyColors = true;
                    }
                }

                if (version >= 3)
                    result.AnchorType = reader.ReadByte();

                if (version >= 4)
                {
                    result.AutoReformMode = reader.ReadByte();
                    if (reader.ReadBoolean())
                    {
                        int tlvCount = 0;
                        while (reader.ReadBoolean())
                        {
                            if (++tlvCount > MaxTlvCount)
                                throw new InvalidDataException("too many custom TLV entries");

                            string key = reader.ReadString();
                            if (key.Length > MaxTlvKeyLength)
                                throw new InvalidDataException("custom TLV key is too long");

                            short length = reader.ReadInt16();
                            if (length < 0)
                                throw new InvalidDataException("negative custom TLV length");

                            byte[] data = length == 0 ? Array.Empty<byte>() : reader.ReadBytes(length);
                            if (data.Length != length)
                                throw new EndOfStreamException("truncated custom TLV");

                            result.CustomTlvs.Add(new RawBlueprintTlv { Key = key, Data = data });
                        }
                    }
                }

                int v4End = checked((int)stream.Position);
                ReadFooter(tail, result, v4End);
            }
        }
        catch (Exception e)
        {
            result.Error = e.GetType().Name + ": " + e.Message;
            result.HasV4 = false;
        }

        return result;
    }

    internal static byte[] Encode(BlueprintExtensionData data)
    {
        if (data == null) data = new BlueprintExtensionData();

        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(BptVersion);
                writer.Write((byte)0);
                writer.Write(data.AnchorType);
                writer.Write(data.AutoReformMode);

                bool hasCustom = data.CustomTlvs.Count > 0;
                writer.Write(hasCustom);
                if (hasCustom)
                {
                    for (int i = 0; i < data.CustomTlvs.Count; i++)
                    {
                        RawBlueprintTlv tlv = data.CustomTlvs[i];
                        if (tlv == null || tlv.Key == null) continue;
                        if (tlv.Data == null) throw new ArgumentException("TLV data is null");
                        if (tlv.Data.Length > short.MaxValue) throw new InvalidDataException("TLV is too large");

                        writer.Write(true);
                        writer.Write(tlv.Key);
                        writer.Write((short)tlv.Data.Length);
                        writer.Write(tlv.Data);
                    }
                    writer.Write(false);
                }

                int v4Length = checked((int)stream.Length);
                writer.Write(Magic, 0, Magic.Length);
                writer.Write(FooterVersion);
                writer.Write((byte)0);
                writer.Write((ushort)0);
                writer.Write(v4Length);
                writer.Write(0); // payload length; the integrity block currently carries no extra payload

                byte[] beforeCrc = stream.ToArray();
                writer.Write(Crc32.Compute(beforeCrc, 0, beforeCrc.Length));
            }
            return stream.ToArray();
        }
    }

    private static void ReadFooter(byte[] tail, BlueprintExtensionData result, int offset)
    {
        if (offset < 0 || offset + FooterHeaderSize + FooterCrcSize > tail.Length) return;
        if (tail[offset] != Magic[0] || tail[offset + 1] != Magic[1] ||
            tail[offset + 2] != Magic[2] || tail[offset + 3] != Magic[3]) return;

        result.HasChecksumBlock = true;
        try
        {
            byte version = tail[offset + 4];
            int v4Length = BitConverter.ToInt32(tail, offset + 8);
            int payloadLength = BitConverter.ToInt32(tail, offset + 12);
            if (version != FooterVersion || payloadLength < 0 ||
                v4Length != offset || offset + FooterHeaderSize + payloadLength + FooterCrcSize != tail.Length)
            {
                result.ChecksumValid = false;
                if (result.Error == null) result.Error = "invalid BlueprintPlus footer length/version";
                return;
            }

            int crcOffset = offset + FooterHeaderSize + payloadLength;
            uint stored = BitConverter.ToUInt32(tail, crcOffset);
            uint actual = Crc32.Compute(tail, 0, crcOffset);
            result.ChecksumValid = stored == actual;
            if (!result.ChecksumValid && result.Error == null)
                result.Error = "BlueprintPlus footer checksum mismatch";
        }
        catch (Exception e)
        {
            result.ChecksumValid = false;
            if (result.Error == null) result.Error = e.GetType().Name + ": " + e.Message;
        }
    }

    private static uint PackColor(float r, float g, float b, float a)
    {
        byte R = ToByte(r);
        byte G = ToByte(g);
        byte B = ToByte(b);
        byte A = ToByte(a);
        return ((uint)R << 24) | ((uint)G << 16) | ((uint)B << 8) | A;
    }

    private static byte ToByte(float value)
    {
        if (float.IsNaN(value)) return 0;
        float clamped = Math.Max(0f, Math.Min(1f, value));
        return (byte)Math.Round(clamped * 255f);
    }
}

internal static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int j = 0; j < 8; j++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    internal static uint Compute(byte[] data, int offset, int count)
    {
        uint crc = 0xFFFFFFFFu;
        for (int i = 0; i < count; i++)
            crc = Table[(crc ^ data[offset + i]) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}

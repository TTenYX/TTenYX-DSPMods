using System.Text;
using BpToolOpt.Data;

int pass = 0, fail = 0;

void Check(string name, bool ok, string detail = "")
{
    if (ok) { pass++; Console.WriteLine($"PASS {name}" + (detail.Length > 0 ? " :: " + detail : "")); }
    else { fail++; Console.WriteLine($"FAIL {name}" + (detail.Length > 0 ? " :: " + detail : "")); }
}

Check("crc32 known value", Crc32.Compute(Encoding.ASCII.GetBytes("123456789"), 0, 9) == 0xCBF43926u);

BlueprintExtensionData empty = BlueprintExtensionCodec.Decode(Array.Empty<byte>());
Check("empty tail has no v4", !empty.HasV4 && empty.Error == null);

var state = new BlueprintExtensionData { AnchorType = 2, AutoReformMode = 3 };
state.CustomTlvs.Add(new RawBlueprintTlv { Key = "other.mod:data", Data = new byte[] { 1, 2, 3, 4 } });
byte[] encoded = BlueprintExtensionCodec.Encode(state);
Check("v4 prefix is BlueprintTweaks compatible", encoded.Length > 4 && encoded[0] == 4 && encoded[1] == 0 && encoded[2] == 2 && encoded[3] == 3);
BlueprintExtensionData decoded = BlueprintExtensionCodec.Decode(encoded);
Check("roundtrip anchor", decoded.HasV4 && decoded.AnchorType == 2);
Check("roundtrip auto reform", decoded.AutoReformMode == 3);
Check("roundtrip TLV", decoded.CustomTlvs.Count == 1 && decoded.CustomTlvs[0].Key == "other.mod:data" && decoded.CustomTlvs[0].Data.SequenceEqual(new byte[] { 1, 2, 3, 4 }));
Check("checksum valid", decoded.HasChecksumBlock && decoded.ChecksumValid && decoded.Error == null);

byte[] corrupt = (byte[])encoded.Clone();
corrupt[corrupt.Length - 1] ^= 0x01;
BlueprintExtensionData badCrc = BlueprintExtensionCodec.Decode(corrupt);
Check("corrupt checksum is flagged but v4 still readable", badCrc.HasV4 && badCrc.HasChecksumBlock && !badCrc.ChecksumValid && badCrc.AnchorType == 2);

byte[] noFooter = encoded.Take(encoded.Length - 20).ToArray();
BlueprintExtensionData noCrc = BlueprintExtensionCodec.Decode(noFooter);
Check("legacy v4 without footer is accepted", noCrc.HasV4 && noCrc.AnchorType == 2 && noCrc.AutoReformMode == 3 && !noCrc.HasChecksumBlock);

BlueprintExtensionData unknown = BlueprintExtensionCodec.Decode(new byte[] { 5, 0, 1, 2, 0 });
Check("unknown BPT version does not crash", !unknown.HasV4 && !string.IsNullOrEmpty(unknown.Error));

BlueprintExtensionData truncated = BlueprintExtensionCodec.Decode(encoded.Take(2).ToArray());
Check("truncated tail fails soft", !truncated.HasV4 && !string.IsNullOrEmpty(truncated.Error));

var legacy = new BlueprintExtensionData { AnchorType = 1 };
byte[] again = BlueprintExtensionCodec.Encode(legacy);
BlueprintExtensionData plain = BlueprintExtensionCodec.Decode(again);
Check("default TLV list is empty", plain.CustomTlvs.Count == 0);
Check("two encodes are deterministic", BlueprintExtensionCodec.Encode(legacy).SequenceEqual(again));

Console.WriteLine($"SUMMARY PASS={pass} FAIL={fail}");
return fail == 0 ? 0 : 1;

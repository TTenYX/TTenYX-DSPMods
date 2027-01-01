using System;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx.Configuration;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.Data;

namespace BlueprintPlus
{
    /// <summary>Test-only IcarusII bridge for the generic e2e runner.</summary>
    public static class IcarusIIBridge
    {
        // Results of the last RunSelfCheck() call (test-only, exposed via WriteSnapshot).
        private static bool _selfCheckRan;
        private static bool _codecRoundTrip;
        private static bool _codecChecksumOk;
        private static bool _codecBadCrcRejected;
        private static bool _anchorStoreRoundTrip;
        private static bool _mirrorToggleLong;
        private static bool _mirrorToggleLat;
        private static bool _dragSortRuntimeActive;
        private static bool _dragSortMatchesConfig;
        private static string _selfCheckError = "";

        public static bool WriteSnapshot(string path)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"plugin\": \"BlueprintPlus\",\n");
                sb.Append("  \"version\": \"").Append(BlueprintPlusPlugin.PluginVersion).Append("\",\n");
                sb.Append("  \"enableFolding\": ").Append(B(ModConfig.EnableFolding)).Append(",\n");
                sb.Append("  \"dragSortProperties\": ").Append(B(ModConfig.DragSortProperties)).Append(",\n");
                sb.Append("  \"showKeyHints\": ").Append(B(ModConfig.ShowKeyHints)).Append(",\n");
                sb.Append("  \"factoryUndo\": ").Append(B(ModConfig.FactoryUndo)).Append(",\n");
                sb.Append("  \"undoMaxHistory\": ").Append(I(ModConfig.UndoMaxHistory)).Append(",\n");
                sb.Append("  \"settingsRevision\": ").Append(RuntimeState.SettingsRevision.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"blueprintTweaksLoaded\": ").Append(L(RuntimeState.BlueprintTweaksLoaded)).Append(",\n");
                sb.Append("  \"blueprintTweaksTakenOver\": ").Append(L(RuntimeState.BlueprintTweaksTakenOver)).Append(",\n");
                sb.Append("  \"fieldDragSortLoaded\": ").Append(L(RuntimeState.FieldDragSortLoaded)).Append(",\n");
                sb.Append("  \"fieldDragSortTakenOver\": ").Append(L(RuntimeState.FieldDragSortTakenOver)).Append(",\n");
                sb.Append("  \"nebulaPresent\": ").Append(L(RuntimeState.NebulaPresent)).Append(",\n");
                sb.Append("  \"worldEditsAllowed\": ").Append(L(RuntimeState.WorldEditsAllowed)).Append(",\n");
                sb.Append("  \"selfCheckRan\": ").Append(L(_selfCheckRan)).Append(",\n");
                sb.Append("  \"selfCheck\": {\n");
                sb.Append("    \"codecRoundTrip\": ").Append(L(_codecRoundTrip)).Append(",\n");
                sb.Append("    \"codecChecksumOk\": ").Append(L(_codecChecksumOk)).Append(",\n");
                sb.Append("    \"codecBadCrcRejected\": ").Append(L(_codecBadCrcRejected)).Append(",\n");
                sb.Append("    \"anchorStoreRoundTrip\": ").Append(L(_anchorStoreRoundTrip)).Append(",\n");
                sb.Append("    \"mirrorToggleLong\": ").Append(L(_mirrorToggleLong)).Append(",\n");
                sb.Append("    \"mirrorToggleLat\": ").Append(L(_mirrorToggleLat)).Append(",\n");
                sb.Append("    \"dragSortRuntimeActive\": ").Append(L(_dragSortRuntimeActive)).Append(",\n");
                sb.Append("    \"dragSortMatchesConfig\": ").Append(L(_dragSortMatchesConfig)).Append(",\n");
                sb.Append("    \"error\": \"").Append(Esc(_selfCheckError)).Append("\"\n");
                sb.Append("  }\n");
                sb.Append("}\n");
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex)
            {
                BlueprintPlusPlugin.Log?.LogWarning("IcarusIIBridge WriteSnapshot failed: " + ex.Message);
                return false;
            }
        }

        public static bool SetFoldingEnabled(bool enabled)
        {
            try { ModConfig.EnableFolding.Value = enabled; return true; }
            catch (Exception ex)
            {
                BlueprintPlusPlugin.Log?.LogWarning("IcarusIIBridge SetFoldingEnabled failed: " + ex.Message);
                return false;
            }
        }

        public static bool IsFoldingEnabled()
        {
            return ModConfig.EnableFolding != null && ModConfig.EnableFolding.Value;
        }

        public static bool SetDragSortProperties(bool enabled)
        {
            try { ModConfig.DragSortProperties.Value = enabled; return true; }
            catch (Exception ex)
            {
                BlueprintPlusPlugin.Log?.LogWarning("IcarusIIBridge SetDragSortProperties failed: " + ex.Message);
                return false;
            }
        }

        public static bool IsDragSortPropertiesEnabled()
        {
            return ModConfig.DragSortProperties != null && ModConfig.DragSortProperties.Value;
        }

        /// <summary>
        /// In-game self-check of pure/runtime BlueprintPlus logic (test-only entry):
        /// blueprint v4 + CRC extension round trip / bad-CRC rejection / anchor store /
        /// mirror toggles restoring stock state / merged drag-sort runtime gate.
        /// Results are written into the next WriteSnapshot().
        /// </summary>
        public static bool RunSelfCheck()
        {
            _selfCheckRan = true;
            _selfCheckError = "";
            bool all = true;
            try
            {
                // 1) Blueprint extension codec: encode one BPT v4 payload (anchor + auto reform + TLV)
                //    with the BlueprintPlus CRC footer, then decode it back.
                var data = new BlueprintExtensionData { AnchorType = 2, AutoReformMode = 3 };
                data.CustomTlvs.Add(new RawBlueprintTlv { Key = "BlueprintPlusE2E", Data = new byte[] { 1, 2, 3, 0x7F } });
                byte[] tail = BlueprintExtensionCodec.Encode(data);
                BlueprintExtensionData dec = BlueprintExtensionCodec.Decode(tail);
                bool tlvOk = dec != null && dec.CustomTlvs.Count == 1 && dec.CustomTlvs[0].Key == "BlueprintPlusE2E" &&
                             dec.CustomTlvs[0].Data != null && dec.CustomTlvs[0].Data.Length == 4 &&
                             dec.CustomTlvs[0].Data[0] == 1 && dec.CustomTlvs[0].Data[1] == 2 &&
                             dec.CustomTlvs[0].Data[2] == 3 && dec.CustomTlvs[0].Data[3] == 0x7F;
                _codecChecksumOk = dec != null && dec.HasChecksumBlock && dec.ChecksumValid;
                _codecRoundTrip = dec != null && dec.HasV4 && dec.AnchorType == 2 && dec.AutoReformMode == 3 &&
                                  tlvOk && _codecChecksumOk && string.IsNullOrEmpty(dec.Error);

                // 2) Flipping a CRC byte must be detected (no silent bad tail).
                byte[] bad = (byte[])tail.Clone();
                bad[bad.Length - 1] ^= 0xFF;
                BlueprintExtensionData badDec = BlueprintExtensionCodec.Decode(bad);
                _codecBadCrcRejected = badDec != null && badDec.HasChecksumBlock && !badDec.ChecksumValid &&
                                       !string.IsNullOrEmpty(badDec.Error);

                // 3) Anchor side table: default 0, set 2, read back 2.
                BlueprintData bp = BlueprintData.CreateNew();
                byte a0 = BlueprintExtStore.GetAnchor(bp);
                BlueprintExtStore.SetAnchor(bp, 2);
                byte a1 = BlueprintExtStore.GetAnchor(bp);
                _anchorStoreRoundTrip = a0 == 0 && a1 == 2;

                // 4) Mirror toggles flip the state and flip it back; previous state restored.
                if (RuntimeState.WorldEditsAllowed && ModConfig.MirrorBlueprints.Value)
                {
                    bool prevLong = BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong;
                    bool prevLat = BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat;
                    try
                    {
                        BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong = false;
                        BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat = false;
                        Features.MirrorFeature.ToggleLongitude();
                        bool lonOn = BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong;
                        Features.MirrorFeature.ToggleLongitude();
                        bool lonOff = !BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong;
                        _mirrorToggleLong = lonOn && lonOff;

                        Features.MirrorFeature.ToggleLatitude();
                        bool latOn = BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat;
                        Features.MirrorFeature.ToggleLatitude();
                        bool latOff = !BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat;
                        _mirrorToggleLat = latOn && latOff;
                    }
                    finally
                    {
                        BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong = prevLong;
                        BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat = prevLat;
                        try { BlueprintTweaks.BlueprintUtilsPatch2.UpdateBlueprintDisplay(); } catch { }
                    }
                }
                else
                {
                    _mirrorToggleLong = false;
                    _mirrorToggleLat = false;
                }

                // 5) Merged BFDS drag-sort runtime gate follows config + single-player editing.
                _dragSortRuntimeActive = Features.FieldDragSortFeature.Active;
                bool expectedActive = RuntimeState.WorldEditsAllowed && ModConfig.DragSortProperties.Value;
                _dragSortMatchesConfig = _dragSortRuntimeActive == expectedActive;

                all = _codecRoundTrip && _codecChecksumOk && _codecBadCrcRejected && _anchorStoreRoundTrip &&
                      _mirrorToggleLong && _mirrorToggleLat && _dragSortMatchesConfig;
                BlueprintPlusPlugin.Log?.LogInfo("IcarusIIBridge RunSelfCheck all=" + all +
                    " codec=" + _codecRoundTrip + " checksum=" + _codecChecksumOk + " badCrc=" + _codecBadCrcRejected +
                    " anchor=" + _anchorStoreRoundTrip + " mirrorLong=" + _mirrorToggleLong + " mirrorLat=" + _mirrorToggleLat +
                    " dragSortActive=" + _dragSortRuntimeActive + " matchesConfig=" + _dragSortMatchesConfig);
                return all;
            }
            catch (Exception ex)
            {
                _selfCheckError = ex.GetType().Name + ": " + ex.Message;
                BlueprintPlusPlugin.Log?.LogWarning("IcarusIIBridge RunSelfCheck failed: " + _selfCheckError);
                return false;
            }
        }

        private static string B(ConfigEntry<bool> e)
        {
            return e != null && e.Value ? "true" : "false";
        }

        private static string I(ConfigEntry<int> e)
        {
            return e == null ? "null" : e.Value.ToString(CultureInfo.InvariantCulture);
        }

        private static string L(bool value)
        {
            return value ? "true" : "false";
        }

        private static string Esc(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
        }
    }
}

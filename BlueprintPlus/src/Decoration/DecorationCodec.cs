using System;
using UnityEngine;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// Wire-format conversion between live vegetation and decoration blueprint entries.
    ///
    /// A decoration entry is written as an ordinary sand (item 1099) building whose
    /// modelIndex points at the vegetation's ModelProto and whose four parameters carry
    /// { protoId, round(scale.x*1000), round(scale.y*1000), round(scale.z*1000) }.
    /// Both local offset copies carry the world position and both yaws the encoded
    /// rotation, exactly like a sand entry, so the game's own blueprint serializer and
    /// preview-position math work unchanged.
    ///
    /// Placeholder recognition is deliberately conservative:
    ///   * the entry's modelIndex resolves to a ModelProto with RendererType == 1, or
    ///   * it is an item 1099 entry whose parameters resolve to a copyable VegeProto.
    /// A real sand building (item 1099 on a non-vegetation model) is never classified
    /// as decoration.
    /// </summary>
    internal static class DecorationCodec
    {
        internal const short SandItemId = 1099;
        internal const int VegeRendererType = 1;

        internal static bool IsCopyableProto(VegeProto proto)
        {
            if (proto == null) return false;
            int type = (int)proto.Type;
            // VFX (8) and Detail (9) clutter is not copyable; stones, trees, ice and
            // decorations are.
            return type != 8 && type != 9;
        }

        internal static bool IsCopyableVege(VegeData vege)
        {
            try
            {
                if (vege.id == 0 || vege.protoId == 0) return false;
                ProtoSet<VegeProto> veges = LDB.veges;
                if (veges == null) return false;
                return IsCopyableProto(veges.Select((int)vege.protoId));
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsVegeModel(int modelIndex)
        {
            if (modelIndex <= 0) return false;
            try
            {
                ProtoSet<ModelProto> models = LDB.models;
                if (models == null) return false;
                ModelProto model = models.Select(modelIndex);
                return model != null && model.RendererType == VegeRendererType;
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsPlaceholder(BlueprintBuilding building)
        {
            if (building == null) return false;
            if (IsVegeModel(building.modelIndex)) return true;
            return building.itemId == SandItemId && ResolveProto(building.modelIndex, building.parameters) != null;
        }

        internal static bool IsPlaceholder(BuildPreview preview)
        {
            if (preview == null) return false;
            int modelIndex = preview.desc != null ? preview.desc.modelIndex : 0;
            if (IsVegeModel(modelIndex)) return true;
            return preview.item != null && preview.item.ID == SandItemId &&
                   ResolveProto(modelIndex, preview.parameters) != null;
        }

        /// <summary>
        /// Resolves the decoration proto of a wire entry. The proto id in parameters[0]
        /// wins when it names a copyable vegetation; otherwise the first copyable proto
        /// using the entry's modelIndex is taken (a placeholder written by an older or
        /// different data version can still be recognized).
        /// </summary>
        internal static VegeProto ResolveProto(int modelIndex, int[] parameters)
        {
            try
            {
                ProtoSet<VegeProto> veges = LDB.veges;
                if (veges == null) return null;
                if (parameters != null && parameters.Length >= 1)
                {
                    VegeProto byId = veges.Select(parameters[0]);
                    if (IsCopyableProto(byId)) return byId;
                }
                if (modelIndex > 0)
                {
                    VegeProto[] all = veges.dataArray;
                    if (all != null)
                    {
                        for (int i = 0; i < all.Length; i++)
                        {
                            VegeProto proto = all[i];
                            if (IsCopyableProto(proto) && proto.ModelIndex == modelIndex) return proto;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("resolve-proto", "Could not resolve decoration proto: " + e.Message);
            }
            return null;
        }

        private static int ToMilli(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 1000;
            float scaled = value * 1000f;
            if (scaled > 1E+09f) return 1000000000;
            if (scaled < -1E+09f) return -1000000000;
            // Same rounding as the wire format the standalone plugin writes.
            return Mathf.RoundToInt(scaled);
        }

        internal static int[] Pack(VegeData vege)
        {
            return new int[4]
            {
                (int)vege.protoId,
                ToMilli(vege.scl.x),
                ToMilli(vege.scl.y),
                ToMilli(vege.scl.z)
            };
        }

        internal static Vector3 UnpackScale(int[] parameters)
        {
            if (parameters == null || parameters.Length < 4) return Vector3.one;
            float x = parameters[1] / 1000f;
            float y = parameters[2] / 1000f;
            float z = parameters[3] / 1000f;
            if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z) || x <= 0f || y <= 0f || z <= 0f) return Vector3.one;
            return new Vector3(x, y, z);
        }

        internal static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        internal static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        internal static bool IsFinite(Quaternion value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
        }

        /// <summary>
        /// Vegetation PrefabDesc entries are not authored for preview placement; the
        /// game's own preview and build-condition code iterates these arrays. Fill any
        /// missing one with an empty array so a decoration preview never throws.
        /// </summary>
        internal static void EnsurePreviewDesc(PrefabDesc desc)
        {
            if (desc == null) return;
            try
            {
                if (desc.landPoints == null) desc.landPoints = new Vector3[0];
                if (desc.waterPoints == null) desc.waterPoints = new Vector3[0];
                if (desc.waterTypes == null) desc.waterTypes = new int[0];
                if (desc.buildColliders == null) desc.buildColliders = new ColliderData[0];
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("ensure-preview-desc", "Could not normalize vegetation preview descriptor: " + e.Message);
            }
        }

        /// <summary>
        /// Converts one live vegetation into a wire building entry positioned inside
        /// the given tropic area box. Mirrors how the game places a sand building:
        /// grid-relative local offsets plus a yaw relative to the spherical frame.
        /// </summary>
        internal static BlueprintBuilding MakeBuilding(PlanetData planet, VegeData vege, int index, int areaIndex, BPGratBox area, int segment, float latitudeRadPerGrid)
        {
            int longitudeSegmentCount = BlueprintUtils.GetLongitudeSegmentCount(BlueprintUtils.GetDir(area.x, area.y), segment);
            float longitudeRadPerGrid = BlueprintUtils.GetLongitudeRadPerGrid(longitudeSegmentCount, segment);
            Vector3 normalized = vege.pos.normalized;
            float latitudeRad = BlueprintUtils.GetLatitudeRad(normalized);
            float longitudeRad = BlueprintUtils.GetLongitudeRad(normalized);
            bool pole = BlueprintUtils.IsPolePoint(normalized, 5E-07f);
            if (pole) normalized = normalized.y > 0f ? Vector3.up : Vector3.down;

            BlueprintBuilding building = new BlueprintBuilding();
            building.index = index;
            building.areaIndex = areaIndex;
            building.localOffset_x = (longitudeRad - area.x) / longitudeRadPerGrid;
            building.localOffset_y = (latitudeRad - area.y) / latitudeRadPerGrid;
            building.localOffset_z = (vege.pos.magnitude - planet.realRadius - 0.2f) / 1.3333333f;
            building.localOffset_x2 = building.localOffset_x;
            building.localOffset_y2 = building.localOffset_y;
            building.localOffset_z2 = building.localOffset_z;
            float ringLength = longitudeSegmentCount * 5;
            if (building.localOffset_x < -0.5001f)
            {
                building.localOffset_x += ringLength;
                building.localOffset_x2 = building.localOffset_x;
            }
            if (building.localOffset_x > -0.5001f + ringLength)
            {
                building.localOffset_x -= ringLength;
                building.localOffset_x2 = building.localOffset_x;
            }
            if (pole)
            {
                building.localOffset_x = 0f;
                building.localOffset_x2 = 0f;
            }
            Quaternion frame = Maths.SphericalRotation(normalized, 0f);
            frame.w = 0f - frame.w;
            Quaternion localRot = frame * vege.rot;
            building.yaw = localRot.eulerAngles.y;
            building.yaw2 = building.yaw;
            building.itemId = SandItemId;
            building.modelIndex = vege.modelIndex;
            building.parameters = Pack(vege);
            building.outputObj = null;
            building.inputObj = null;
            return building;
        }
    }
}

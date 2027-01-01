using UnityEngine;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// Complete, restorable description of one live vegetation instance. Captured by
    /// <see cref="DecorationRuntime.TryCaptureVegetation"/> before a dismantle so an
    /// undo can re-create the same decoration with the same proto, model, pose, scale,
    /// state flags and spatial-hash bits.
    /// </summary>
    public sealed class DecorationVegetationSnapshot
    {
        /// <summary>Vegetation pool id at capture time. Pool ids may be recycled; use the id returned by RestoreVegetation afterwards.</summary>
        public int Id;
        public short ProtoId;
        public short ModelIndex;
        public Vector3 Pos;
        public Quaternion Rot;
        public Vector3 Scl;
        /// <summary>Raw state flags (includes the original/natural bit 0x80). Restored unchanged.</summary>
        public byte StateFlags;
        /// <summary>SimpleHash bits of the vegetation; restored as-is when non-zero.</summary>
        public uint HashBits;
        /// <summary>Recorded for diagnostics only. The combat stat is removed with the vegetation and is not re-created on restore.</summary>
        public int CombatStatId;

        public bool IsOriginal => (StateFlags & 0x80) != 0;

        /// <summary>
        /// True when slot <paramref name="id"/> still holds a live vegetation matching
        /// this snapshot's proto and model.
        /// </summary>
        public bool Matches(PlanetFactory factory, int id)
        {
            if (factory == null || factory.vegePool == null) return false;
            if (id <= 0 || id >= factory.vegeCursor || id >= factory.vegePool.Length) return false;
            VegeData vege = factory.vegePool[id];
            if (vege.id != id) return false;
            return vege.protoId == ProtoId && vege.modelIndex == ModelIndex;
        }
    }
}

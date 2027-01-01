using System;
using System.Collections.Generic;
using BlueprintPlus.Decoration;
using UnityEngine;

namespace BlueprintPlus.BulkRemoval
{
    /// <summary>
    /// Identity helpers for decoration vegetation snapshots. All calls that
    /// read live data or touch the world must run on the main thread.
    /// </summary>
    public static class DecorationSnapshotUtil
    {
        public static bool SameIdentity(DecorationVegetationSnapshot a, DecorationVegetationSnapshot b)
        {
            return a != null && b != null && MatchesPose(a, a.Pos, b.Id, b.ProtoId, b.ModelIndex, b.Pos, b.Rot, b.Scl);
        }

        internal static bool MatchesPose(DecorationVegetationSnapshot snapshot, Vector3 expectedPosition,
            int id, short protoId, short modelIndex, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (snapshot.Id != id || snapshot.ProtoId != protoId || snapshot.ModelIndex != modelIndex) return false;
            if ((expectedPosition - position).sqrMagnitude > 0.000001f) return false;
            if (Mathf.Abs(Quaternion.Dot(snapshot.Rot, rotation)) < 0.9999f) return false;
            if ((snapshot.Scl - scale).sqrMagnitude > 0.0001f) return false;
            return true;
        }

        /// <summary>Freezes the committed blueprint-copy vegetation selection (never hover/preselection).</summary>
        public static List<DecorationVegetationSnapshot> CaptureCommittedSelection()
        {
            var result = new List<DecorationVegetationSnapshot>();
            try
            {
                if (!DecorationRuntime.Active) return result;
                DecorationVegetationSnapshot[] snaps = DecorationRuntime.CaptureSelectedVegetation();
                if (snaps == null) return result;
                for (int i = 0; i < snaps.Length; i++)
                {
                    if (snaps[i] != null && snaps[i].Id != 0) result.Add(snaps[i]);
                }
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("CaptureCommittedSelection failed: " + e.Message);
            }
            return result;
        }

        /// <summary>F3 box: returns live vegetation ids inside the box (only when the decoration runtime is active).</summary>
        public static List<int> CollectInBox(PlanetFactory factory, BPGratBox box)
        {
            if (factory == null) return new List<int>();
            try
            {
                if (!DecorationRuntime.Active) return new List<int>();
                List<int> ids = DecorationRuntime.CollectVegetationInBox(factory, box);
                return ids ?? new List<int>();
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("CollectVegetationInBox failed: " + e.Message);
                return new List<int>();
            }
        }

        public static bool TryCapture(PlanetFactory factory, int id, out DecorationVegetationSnapshot snapshot)
        {
            snapshot = null;
            if (factory == null || id == 0) return false;
            try
            {
                return DecorationRuntime.TryCaptureVegetation(factory, id, out snapshot) && snapshot != null;
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("TryCaptureVegetation failed for " + id + ": " + e.Message);
                return false;
            }
        }

        public static bool Remove(PlanetFactory factory, int id)
        {
            try
            {
                return DecorationRuntime.RemoveVegetation(factory, id);
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("RemoveVegetation failed for " + id + ": " + e.Message);
                return false;
            }
        }

        public static int Restore(PlanetFactory factory, DecorationVegetationSnapshot snapshot)
        {
            try
            {
                return DecorationRuntime.RestoreVegetation(factory, snapshot);
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("RestoreVegetation failed for " + (snapshot == null ? 0 : snapshot.Id) + ": " + e.Message);
                return 0;
            }
        }
    }
}

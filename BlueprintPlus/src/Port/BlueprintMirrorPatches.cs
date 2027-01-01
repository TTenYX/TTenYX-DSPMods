using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using BlueprintPlus.Config;

namespace BlueprintTweaks
{
    public enum MajorAxis
    {
        XAXIS,
        ZAXIS
    }

    [HarmonyPatch]
    public static class BlueprintUtilsPatch2
    {
        public delegate float RefAction(ref Vector4 area, ref float latValueOut, bool longAxis, bool latAxis, float yaw);
        public delegate void RectRefAction(ref float xPos, ref float yPos, int yawCount);
        public delegate float MirrorFunc(ref Vector4 area, bool longAxis, int yawCount);
        public delegate float ApplyFunc(float value, int yawCount);

        public static bool mirrorLat;
        public static bool mirrorLong;

        public static Dictionary<int, MajorAxis> buildingsAxis = new Dictionary<int, MajorAxis>();
        public static Dictionary<int, Vector2> buildingsOffsets = new Dictionary<int, Vector2>();

        private const int StationParameterBase = 192;

        public static void Init()
        {
            int[] xAxisModels = { 52, 121, 64, 376, 69 };
            for (int i = 0; i < xAxisModels.Length; i++)
            {
                buildingsAxis[xAxisModels[i]] = MajorAxis.XAXIS;
            }

            buildingsOffsets[64] = new Vector2(0, -1);
            buildingsOffsets[376] = new Vector2(0, -1);
            buildingsOffsets[54] = new Vector2(-1, 0);
            buildingsOffsets[118] = new Vector2(-1, 0);
        }

        public static void UpdateBlueprintDisplay()
        {
            if (GameMain.mainPlayer?.controller == null) return;
            if (GameMain.mainPlayer.controller.actionBuild.blueprintMode != EBlueprintMode.Paste) return;

            GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool.ForceDetermineBP();
        }

        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "_OnClose")]
        [HarmonyPrefix]
        public static void Close()
        {
            if (ModConfig.ResetOnBuildModeExit.Value)
            {
                mirrorLat = false;
                mirrorLong = false;
            }
        }

        [HarmonyPatch(typeof(BlueprintUtils), "TransitionWidthAndHeight")]
        [HarmonyPrefix]
        public static void MirrorObjects(float _yaw, ref float _width, ref float _height)
        {
            if (mirrorLat)
            {
                _width *= -1f;
            }

            if (mirrorLong)
            {
                _height *= -1f;
            }
        }

        // A quarter turn swaps which coordinate belongs to which mirror axis.
        private static bool IsQuarterTurn(int yawCount)
        {
            return yawCount == 1 || yawCount == 3;
        }

        private static bool ShouldFlipLatitude(int yawCount)
        {
            if (mirrorLat == mirrorLong) return mirrorLat;
            return IsQuarterTurn(yawCount) ? mirrorLat : mirrorLong;
        }

        private static bool ShouldFlipLongitude(int yawCount)
        {
            if (mirrorLat == mirrorLong) return mirrorLat;
            return IsQuarterTurn(yawCount) ? mirrorLong : mirrorLat;
        }

        public static void MirrorReformRect(ref float xPos, ref float yPos, int yawCount)
        {
            if (ShouldFlipLongitude(yawCount))
            {
                xPos = -xPos;
            }

            if (ShouldFlipLatitude(yawCount))
            {
                yPos = -yPos;
            }
        }

        public static float ApplyMirrorLat(float latValue, int yawCount)
        {
            return ShouldFlipLatitude(yawCount) ? -latValue : latValue;
        }

        public static float ApplyMirrorLong(float longValue, int yawCount)
        {
            return ShouldFlipLongitude(yawCount) ? -longValue : longValue;
        }

        public static float MirrorRotation(float yaw)
        {
            if (mirrorLat)
            {
                return mirrorLong ? yaw + 180f : -yaw;
            }

            return mirrorLong ? 180f - yaw : yaw;
        }

        public static float MirrorAreaLong(ref Vector4 area, bool longAxis, int yawCount)
        {
            bool pickZ = longAxis ^ ShouldFlipLongitude(yawCount);
            return pickZ ? area.z : area.x;
        }

        public static float MirrorAreaLat(ref Vector4 area, bool latAxis, int yawCount)
        {
            bool pickW = latAxis ^ ShouldFlipLatitude(yawCount);
            return pickW ? area.w : area.y;
        }

        public static float MirrorArea(ref Vector4 area, ref float latValueOut, bool longAxis, bool latAxis, float yaw)
        {
            int yawCount = Mathf.FloorToInt(yaw / 90f);

            bool pickZ = longAxis ^ ShouldFlipLongitude(yawCount);
            bool pickW = latAxis ^ ShouldFlipLatitude(yawCount);

            latValueOut = pickW ? area.w : area.y;
            return pickZ ? area.z : area.x;
        }

        public static float MirrorBuildingRotation(float yaw, BlueprintBuilding building)
        {
            if (buildingsAxis.TryGetValue(building.modelIndex, out MajorAxis axis) && axis == MajorAxis.XAXIS)
            {
                return MirrorRotation(yaw + 90f) - 90f;
            }

            return MirrorRotation(yaw);
        }

        [HarmonyPatch(typeof(BlueprintUtils), "RefreshBuildPreview")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> TranspileRefreshBuildPreview(
            IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var matcher = new CodeMatcher(instructions, generator);

            matcher.MatchForward(false,
                new CodeMatch(OpCodes.Call, AccessTools.Method(typeof(Mathf), nameof(Mathf.FloorToInt))));
            matcher.Advance(1);
            object yawCount = matcher.Operand;

            RewriteReformGrid(matcher, yawCount);
            RewriteBuildingGrid(matcher, yawCount);

            return matcher.InstructionEnumeration();
        }

        private static CodeMatch FieldLoad(Type owner, string fieldName)
        {
            return new CodeMatch(OpCodes.Ldfld, AccessTools.Field(owner, fieldName));
        }

        private static object NextStoreOperand(CodeMatcher matcher)
        {
            while (matcher.Opcode != OpCodes.Stloc_S)
            {
                matcher.Advance(1);
            }

            return matcher.Operand;
        }

        // Both sides of the conditional read are ldfld's; drop the condition and
        // both field reads so the replacement selector provides the value instead.
        private static void StripConditionalFieldReads(CodeMatcher matcher)
        {
            for (int i = 0; i < 2; i++)
            {
                while (matcher.Opcode != OpCodes.Ldfld)
                {
                    matcher.RemoveInstruction();
                }

                matcher.RemoveInstruction();
            }
        }

        private static void EmitAreaSelector(CodeMatcher matcher, object area, object axis, object yawCount,
            MirrorFunc selector)
        {
            matcher.InsertAndAdvance(
                new CodeInstruction(OpCodes.Ldloc_S, area),
                new CodeInstruction(OpCodes.Ldloc_S, axis),
                new CodeInstruction(OpCodes.Ldloc_S, yawCount),
                Transpilers.EmitDelegate<MirrorFunc>(selector));
        }

        private static void RewriteReformGrid(CodeMatcher matcher, object yawCount)
        {
            // The reform-rectangle branches compute x/y in locals before the grid loop.
            matcher.MatchForward(false, FieldLoad(typeof(BPReformRect), nameof(BPReformRect.y)));

            object xPos = NextStoreOperand(matcher);
            matcher.Advance(1);
            object yPos = NextStoreOperand(matcher);

            matcher.MatchForward(true,
                new CodeMatch(OpCodes.Ldelema, typeof(Vector4)),
                new CodeMatch(OpCodes.Stloc_S),
                new CodeMatch(OpCodes.Ldloc_S));

            matcher.Advance(-1);
            object area = matcher.Operand;
            matcher.Advance(1);
            object latitudeAxis = matcher.Operand;

            StripConditionalFieldReads(matcher);
            EmitAreaSelector(matcher, area, latitudeAxis, yawCount, MirrorAreaLat);
            matcher.InsertAndAdvance(
                new CodeInstruction(OpCodes.Ldloca_S, xPos),
                new CodeInstruction(OpCodes.Ldloca_S, yPos),
                new CodeInstruction(OpCodes.Ldloc_S, yawCount),
                Transpilers.EmitDelegate<RectRefAction>(MirrorReformRect));

            matcher.MatchForward(true,
                new CodeMatch(OpCodes.Ldc_I4_0),
                new CodeMatch(OpCodes.Stloc_S));
            object latitudeStep = matcher.Operand;
            matcher.MatchForward(false, new CodeMatch(OpCodes.Ldloc_S, latitudeStep));
            matcher.InsertAndAdvance(
                new CodeInstruction(OpCodes.Ldloc_S, yawCount),
                Transpilers.EmitDelegate<ApplyFunc>(ApplyMirrorLat));

            matcher.MatchForward(false, new CodeMatch(OpCodes.Ldloc_S, area));
            matcher.Advance(-2);
            object longitudeAxis = matcher.Operand;

            StripConditionalFieldReads(matcher);
            EmitAreaSelector(matcher, area, longitudeAxis, yawCount, MirrorAreaLong);

            matcher.MatchForward(true,
                new CodeMatch(OpCodes.Ldc_I4_0),
                new CodeMatch(OpCodes.Stloc_S));
            object longitudeStep = matcher.Operand;
            matcher.MatchForward(false, new CodeMatch(OpCodes.Ldloc_S, longitudeStep));
            matcher.InsertAndAdvance(
                new CodeInstruction(OpCodes.Ldloc_S, yawCount),
                Transpilers.EmitDelegate<ApplyFunc>(ApplyMirrorLong));
        }

        private static void RewriteBuildingGrid(CodeMatcher matcher, object yawCount)
        {
            matcher.MatchForward(false, FieldLoad(typeof(BuildPreview), nameof(BuildPreview.bpgpuiModelId)));

            matcher.MatchForward(true,
                new CodeMatch(OpCodes.Ldelema, typeof(Vector4)),
                new CodeMatch(OpCodes.Stloc_S),
                new CodeMatch(OpCodes.Ldloc_S));
            matcher.Advance(-1);
            object area = matcher.Operand;
            matcher.Advance(1);
            object longitudeAxis = matcher.Operand;

            StripConditionalFieldReads(matcher);
            object latitudeAxis = matcher.Operand;

            while (matcher.Opcode != OpCodes.Stloc_S)
            {
                matcher.RemoveInstruction();
            }

            object latitudeValue = matcher.Operand;

            matcher.RemoveInstruction();
            EmitAreaSelector(matcher, area, longitudeAxis, yawCount, MirrorAreaLong);
            EmitAreaSelector(matcher, area, latitudeAxis, yawCount, MirrorAreaLat);
            matcher.InsertAndAdvance(new CodeInstruction(OpCodes.Stloc_S, latitudeValue));

            matcher.MatchForward(false,
                    new CodeMatch(OpCodes.Call,
                        AccessTools.Method(typeof(BlueprintUtils), nameof(BlueprintUtils.TransitionWidthAndHeight))))
                .Advance(-3);
            matcher.RemoveInstruction();
            matcher.RemoveInstruction();
            matcher.RemoveInstruction();
            matcher.SetInstruction(
                Transpilers.EmitDelegate<Func<float, BlueprintBuilding, Vector2>>(OffsetBeforeTransition));

            RewriteYawSites(matcher);

            matcher.MatchForward(false,
                new CodeMatch(OpCodes.Ldloc_S),
                FieldLoad(typeof(BlueprintBuilding), nameof(BlueprintBuilding.index)));
            object building = matcher.Operand;

            matcher.MatchForward(false,
                    FieldLoad(typeof(BuildPreview), nameof(BuildPreview.desc)),
                    FieldLoad(typeof(PrefabDesc), nameof(PrefabDesc.isInserter)))
                .Advance(-1);
            object preview = matcher.Operand;

            matcher.Advance(1).InsertAndAdvance(
                new CodeInstruction(OpCodes.Ldloc_S, preview),
                new CodeInstruction(OpCodes.Ldloc_S, building),
                Transpilers.EmitDelegate<Action<BuildPreview, BlueprintBuilding>>(ApplyMirrorToPreview));
        }

        private static void RewriteYawSites(CodeMatcher matcher)
        {
            var yawFields = new[]
            {
                AccessTools.Field(typeof(BlueprintBuilding), nameof(BlueprintBuilding.yaw)),
                AccessTools.Field(typeof(BlueprintBuilding), nameof(BlueprintBuilding.yaw2)),
                AccessTools.Field(typeof(BlueprintBuilding), nameof(BlueprintBuilding.yaw)),
                AccessTools.Field(typeof(BlueprintBuilding), nameof(BlueprintBuilding.yaw2))
            };

            for (int i = 0; i < yawFields.Length; i++)
            {
                matcher.MatchForward(false, new CodeMatch(OpCodes.Ldfld, yawFields[i])).Advance(-1);
                object building = matcher.Operand;
                matcher.Advance(2).InsertAndAdvance(
                    new CodeInstruction(OpCodes.Ldloc_S, building),
                    Transpilers.EmitDelegate<Func<float, BlueprintBuilding, float>>(MirrorBuildingRotation));
            }
        }

        private static Vector2 OffsetBeforeTransition(float yaw, BlueprintBuilding building)
        {
            float x = building.localOffset_x;
            float y = building.localOffset_y;

            if (mirrorLat != mirrorLong &&
                buildingsOffsets.TryGetValue(building.modelIndex, out Vector2 offset))
            {
                float rotatedYaw = MirrorBuildingRotation(building.yaw, building);
                offset = offset.Rotate(rotatedYaw + (mirrorLong ? 180f : 0f));

                x += offset.x;
                y += offset.y;
            }

            return BlueprintUtils.TransitionWidthAndHeight(yaw, x, y);
        }

        private static void ApplyMirrorToPreview(BuildPreview preview, BlueprintBuilding building)
        {
            if (!mirrorLat && !mirrorLong) return;

            PrefabDesc desc = preview.desc;

            if (desc.isInserter)
            {
                EntityInputsAndOutputs(preview, true);
            }

            if (desc.isBelt)
            {
                EntityInputsAndOutputs(preview, false);
            }

            if (desc.isStation)
            {
                MirrorStationData(preview, building);
            }

            if (desc.isSplitter)
            {
                MirrorSplitterData(preview, building);
            }
        }

        private static Pose[] GetAttachmentPoses(PrefabDesc desc, bool useSlots)
        {
            return useSlots ? desc.slotPoses : desc.portPoses;
        }

        private static int FindMatchingPose(Pose[] poses, Vector3 position, Quaternion rotation)
        {
            for (int i = 0; i < poses.Length; i++)
            {
                Pose pose = poses[i];
                if (!((pose.position - position).sqrMagnitude < 0.1f)) continue;
                if (!pose.rotation.Approximately(rotation)) continue;
                return i;
            }

            return -1;
        }

        private static void EntityInputsAndOutputs(BuildPreview preview, bool useSlots)
        {
            if (preview.input != null)
            {
                PrefabDesc inputDesc = preview.input.desc;
                if (!inputDesc.isBelt && !inputDesc.isInserter)
                {
                    Pose[] inputPoses = GetAttachmentPoses(inputDesc, useSlots);
                    if (preview.inputFromSlot < inputPoses.Length)
                    {
                        Quaternion inverseRotation = Quaternion.Inverse(preview.input.lrot);
                        Vector3 localPosition = inverseRotation * (preview.lpos - preview.input.lpos);
                        Quaternion localRotation = inverseRotation * preview.lrot;

                        int match = FindMatchingPose(inputPoses, localPosition, localRotation);
                        if (match >= 0)
                        {
                            preview.inputFromSlot = match;
                        }
                    }
                }
            }

            if (preview.output != null)
            {
                PrefabDesc outputDesc = preview.output.desc;
                if (!outputDesc.isBelt && !outputDesc.isInserter)
                {
                    Pose[] outputPoses = GetAttachmentPoses(outputDesc, useSlots);
                    if (preview.outputToSlot < outputPoses.Length)
                    {
                        Quaternion inverseRotation = Quaternion.Inverse(preview.output.lrot);
                        Vector3 localPosition = inverseRotation * (preview.lpos2 - preview.output.lpos);
                        Quaternion localRotation =
                            inverseRotation * (preview.lrot2 * Quaternion.Euler(0f, -180f, 0f));

                        int match = FindMatchingPose(outputPoses, localPosition, localRotation);
                        if (match >= 0)
                        {
                            preview.outputToSlot = match;
                        }
                    }
                }
            }
        }

        public static Vector2 RotateXZ(Vector3 inVec, float angleRad)
        {
            float cos = Mathf.Cos(angleRad);
            float sin = Mathf.Sin(angleRad);
            return new Vector2(inVec.x * cos - inVec.z * sin, inVec.x * sin + inVec.z * cos);
        }

        private static void GetPlanarFlip(BlueprintBuilding building, out bool flipX, out bool flipY)
        {
            flipX = mirrorLat;
            flipY = mirrorLong;

            float finalYaw = MirrorBuildingRotation(building.yaw, building);
            if (Mathf.Abs(Mathf.DeltaAngle(building.yaw, finalYaw)) == 180f)
            {
                flipX = !mirrorLat;
                flipY = !mirrorLong;
            }
        }

        private static int FindMirroredPose(Pose[] poses, float yawRad, Vector2 transitionedPosition,
            bool flipX, bool flipY)
        {
            Vector2 mirrored = new Vector2(
                flipX ? -transitionedPosition.x : transitionedPosition.x,
                flipY ? -transitionedPosition.y : transitionedPosition.y);

            for (int j = 0; j < poses.Length; j++)
            {
                Vector2 candidate = RotateXZ(poses[j].position, yawRad);
                if ((mirrored - candidate).sqrMagnitude < 0.1f)
                {
                    return j;
                }
            }

            return -1;
        }

        private static void MirrorStationData(BuildPreview preview, BlueprintBuilding building)
        {
            if (preview.desc.isCollectStation) return;
            if (building.parameters == null || building.parameters.Length == 0) return;

            Pose[] ports = preview.desc.portPoses;

            if (!mirrorLat && !mirrorLong)
            {
                for (int i = 0; i < ports.Length; i++)
                {
                    int parameterIndex = StationParameterBase + i * 4;
                    preview.parameters[parameterIndex] = building.parameters[parameterIndex];
                    preview.parameters[parameterIndex + 1] = building.parameters[parameterIndex + 1];
                }

                return;
            }

            float yawRad = building.yaw * Mathf.Deg2Rad;
            GetPlanarFlip(building, out bool flipX, out bool flipY);

            for (int i = 0; i < ports.Length; i++)
            {
                Vector2 transitionedPosition = RotateXZ(ports[i].position, yawRad);
                int sourceSlot = FindMirroredPose(ports, yawRad, transitionedPosition, flipX, flipY);
                if (sourceSlot < 0) continue;

                int currentIndex = StationParameterBase + i * 4;
                int sourceIndex = StationParameterBase + sourceSlot * 4;

                preview.parameters[currentIndex] = building.parameters[sourceIndex];
                preview.parameters[currentIndex + 1] = building.parameters[sourceIndex + 1];
            }
        }

        private static void MirrorSplitterData(BuildPreview preview, BlueprintBuilding building)
        {
            if (building.parameters == null || building.parameters.Length == 0) return;

            Pose[] ports = preview.desc.portPoses;
            float yawRad = building.yaw * Mathf.Deg2Rad;
            GetPlanarFlip(building, out bool flipX, out bool flipY);

            for (int i = 0; i < ports.Length; i++)
            {
                Vector2 transitionedPosition = RotateXZ(ports[i].position, yawRad);
                int sourceSlot = FindMirroredPose(ports, yawRad, transitionedPosition, flipX, flipY);
                if (sourceSlot < 0) continue;

                preview.parameters[i] = building.parameters[sourceSlot];
            }
        }
    }
}

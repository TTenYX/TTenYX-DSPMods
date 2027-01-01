using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BlueprintPlus.Config;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// When a green prebuild is completed, PlanetFactory.BuildFinally flattens the
    /// terrain under the new building. FlattenTerrain's native removal loop deletes
    /// every vegetation with protoId &lt; 9999 inside the building's collider bounds,
    /// including holographic railings and other player-placed decorations. This is
    /// why a chess board's railings vanished only when its buildings finished.
    ///
    /// With the option on (default), during BuildFinally only natural vegetation
    /// (VegeData.original == true) is removed; player-placed decorations (original
    /// == false, including pasted and hand-planted ones) fall through to the native
    /// height-adjust branch instead. Natural trees/rocks keep native behaviour.
    /// </summary>
    public static class DecorationBuildProtection
    {
        [ThreadStatic] private static int _buildFinallyDepth;
        [ThreadStatic] private static int _preservedCount;
        private static bool _installed;

        internal static void Install(Harmony harmony)
        {
            if (_installed || harmony == null) return;
            try
            {
                MethodInfo build = AccessTools.Method(typeof(PlanetFactory), nameof(PlanetFactory.BuildFinally));
                MethodInfo flatten = AccessTools.Method(typeof(PlanetFactory), nameof(PlanetFactory.FlattenTerrain));
                if (build == null || flatten == null)
                {
                    DecorationLog.WarnOnce("build-protect-install", "Build protection hook targets missing; vanilla building completion removal remains.");
                    return;
                }
                harmony.Patch(build,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(DecorationBuildProtection), nameof(BuildFinallyPrefix))),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(DecorationBuildProtection), nameof(BuildFinallyPostfix))),
                    finalizer: new HarmonyMethod(AccessTools.Method(typeof(DecorationBuildProtection), nameof(BuildFinallyFinalizer))));
                harmony.Patch(flatten,
                    transpiler: new HarmonyMethod(AccessTools.Method(typeof(DecorationBuildProtection), nameof(FlattenTerrainTranspiler))));
                _installed = true;
                DecorationLog.Info("Build protection installed: building completion keeps player-placed decorations (config=" +
                    (ModConfig.ProtectPlacedDecorationsOnBuild != null && ModConfig.ProtectPlacedDecorationsOnBuild.Value) + ").");
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("build-protect-install", "Build protection install failed", e);
            }
        }

        internal static void Reset()
        {
            _buildFinallyDepth = 0;
            _preservedCount = 0;
        }

        private static void BuildFinallyPrefix()
        {
            _buildFinallyDepth++;
            _preservedCount = 0;
        }

        private static void BuildFinallyPostfix()
        {
            if (_buildFinallyDepth > 0) _buildFinallyDepth--;
            if (_preservedCount > 0)
            {
                DecorationLog.Info("Build protection: kept " + _preservedCount + " player-placed decoration(s) while buildings completed.");
                _preservedCount = 0;
            }
        }

        private static void BuildFinallyFinalizer(Exception __exception)
        {
            _buildFinallyDepth = 0;
            _preservedCount = 0;
        }

        /// <summary>Called from the injected FlattenTerrain condition. True means take the height-adjust branch, not removal.</summary>
        public static bool ShouldPreserve(PlanetFactory factory, int vegeId)
        {
            try
            {
                if (_buildFinallyDepth <= 0) return false;
                if (ModConfig.ProtectPlacedDecorationsOnBuild == null || !ModConfig.ProtectPlacedDecorationsOnBuild.Value) return false;
                if (factory == null || factory.vegePool == null) return false;
                if (vegeId <= 0 || vegeId >= factory.vegePool.Length) return false;
                VegeData vege = factory.vegePool[vegeId];
                if (vege.id != vegeId) return false;
                if (vege.original) return false; // natural trees/rocks: native removal
                _preservedCount++;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static IEnumerable<CodeInstruction> FlattenTerrainTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var matcher = new CodeMatcher(instructions);
            try
            {
                matcher.MatchForward(true,
                    new CodeMatch(OpCodes.Ldarga_S),
                    new CodeMatch(OpCodes.Ldloc_S),
                    new CodeMatch(OpCodes.Call, AccessTools.Method(typeof(Bounds), nameof(Bounds.Contains), new[] { typeof(Vector3) })),
                    new CodeMatch(OpCodes.Brfalse),
                    new CodeMatch(OpCodes.Ldarg_0),
                    new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(PlanetFactory), "vegePool")),
                    new CodeMatch(OpCodes.Ldloc_S),
                    new CodeMatch(OpCodes.Ldelema, typeof(VegeData)),
                    new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(VegeData), "protoId")),
                    new CodeMatch(OpCodes.Ldc_I4, 9999),
                    new CodeMatch(OpCodes.Bge));
                if (matcher.IsInvalid)
                {
                    DecorationLog.WarnOnce("build-protect-il", "FlattenTerrain removal condition not matched; building completion will use vanilla removal.");
                    return instructions;
                }
                // MatchForward(useEnd: true) ends on the bge that skips the removal
                // branch. The id local is 4 instructions earlier (ldloc.s).
                CodeInstruction idLoad = matcher.InstructionAt(-4);
                CodeInstruction bge = matcher.Instruction;
                if (idLoad == null || idLoad.opcode != OpCodes.Ldloc_S || bge == null || bge.operand == null)
                {
                    DecorationLog.WarnOnce("build-protect-il", "FlattenTerrain matched shape unexpected; building completion will use vanilla removal.");
                    return instructions;
                }
                var inject = new[]
                {
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(idLoad.opcode, idLoad.operand),
                    new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(DecorationBuildProtection), nameof(ShouldPreserve))),
                    new CodeInstruction(OpCodes.Brtrue, bge.operand)
                };
                // Insert after bge: position on the next instruction, Insert puts the
                // four instructions before it.
                matcher.Advance(1).Insert(inject);
                DecorationLog.Info("Build protection transpiler: FlattenTerrain removal condition patched.");
                AddUndoHeightObserver(matcher);
                return matcher.InstructionEnumeration();
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("build-protect-il", "FlattenTerrain transpiler failed", e);
                return instructions;
            }
        }

        private static void AddUndoHeightObserver(CodeMatcher matcher)
        {
            FieldInfo pool = AccessTools.Field(typeof(PlanetFactory), nameof(PlanetFactory.vegePool));
            FieldInfo pos = AccessTools.Field(typeof(VegeData), nameof(VegeData.pos));
            // Match both references to the same vegePool slot in the native
            // `vege.pos = vege.pos.normalized * height` assignment.
            matcher.MatchForward(true,
                new CodeMatch(OpCodes.Ldarg_0), new CodeMatch(OpCodes.Ldfld, pool),
                new CodeMatch(OpCodes.Ldloc_S), new CodeMatch(OpCodes.Ldelema, typeof(VegeData)),
                new CodeMatch(OpCodes.Ldarg_0), new CodeMatch(OpCodes.Ldfld, pool),
                new CodeMatch(OpCodes.Ldloc_S), new CodeMatch(OpCodes.Ldelema, typeof(VegeData)),
                new CodeMatch(OpCodes.Ldflda, pos),
                new CodeMatch(OpCodes.Call, AccessTools.PropertyGetter(typeof(Vector3), nameof(Vector3.normalized))),
                new CodeMatch(OpCodes.Ldloc_S),
                new CodeMatch(OpCodes.Call, AccessTools.Method(typeof(Vector3), "op_Multiply", new[] { typeof(Vector3), typeof(float) })),
                new CodeMatch(OpCodes.Stfld, pos));
            if (matcher.IsInvalid || !Equals(matcher.InstructionAt(-10).operand, matcher.InstructionAt(-6).operand) ||
                matcher.Instruction.labels.Count != 0 || matcher.Instruction.blocks.Count != 0)
            {
                DecorationLog.WarnOnce("undo-height-il", "Native vegetation height assignment not matched; paste Undo keeps its original pose check.");
                return;
            }
            // Observe a copy of the value on the stack. The original stfld, model
            // update and native height calculation are not replaced.
            CodeInstruction idLoad = matcher.InstructionAt(-6);
            matcher.Insert(new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(idLoad.opcode, idLoad.operand),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(DecorationBuildProtection), nameof(ObserveUndoHeight))));
            DecorationLog.Info("Build protection transpiler: paste Undo observes native height changes.");
        }

        public static void ObserveUndoHeight(Vector3 position, PlanetFactory factory, int vegeId)
        {
            if (_buildFinallyDepth <= 0) return;
            try { DecorationPasteUndoPositions.Observe(factory, vegeId, position); }
            catch (Exception e) { DecorationLog.ErrorOnce("undo-height-observe", "Paste undo height observation failed", e); }
        }
    }
}

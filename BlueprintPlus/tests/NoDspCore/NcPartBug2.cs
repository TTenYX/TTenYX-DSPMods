using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        private static void RemoveProbeEntity(PlanetFactory factory, int id)
        {
            if (factory == null || id <= 0) return;
            try
            {
                if (factory.entityPool != null && id < factory.entityPool.Length && factory.entityPool[id].id == id)
                    factory.RemoveEntityWithComponents(id, false);
            }
            catch { }
        }

        private static EntityData MakeAssemblerEntityData(ItemProto asmItem, Vector3 pos)
        {
            return new EntityData
            {
                protoId = (short)asmItem.ID,
                modelIndex = (short)asmItem.prefabDesc.modelIndex,
                pos = pos,
                rot = Quaternion.identity,
                tilt = 0f
            };
        }

        public static void RunBug2Check()
        {
            bool cfgOrig = NcCfg.B("PasteLockedRecipes");
            int origOverride = NcHooks.RecipeOverride;
            bool origOverrideVal = NcHooks.RecipeOverrideValue;

            PlanetFactory factory = GameMain.localPlanet != null ? GameMain.localPlanet.factory : null;
            int srcId = 0, dstId = 0;
            var harm = new Harmony("bpto.nc.bug2." + Guid.NewGuid().ToString("N"));

            bool offRejected = false, onAccepted = false;
            bool gateBlocksLocked = false, gateAllowsUnlockedOn = false, gateAllowsUnlockedOff = false, gateDisabledWhenOff = false;
            string detail = "";

            try
            {
                if (factory == null) throw new Exception("localPlanet.factory null");
                RecipeProto rec = LDB.recipes.dataArray.FirstOrDefault(r => r != null && r.ID > 0 &&
                    r.Type == ERecipeType.Assemble && r.Items != null && r.Results != null && r.Results.Length > 0);
                ItemProto asmItem = LDB.items.dataArray.FirstOrDefault(it => it != null && it.prefabDesc != null &&
                    it.prefabDesc.isAssembler && it.prefabDesc.assemblerRecipeType == ERecipeType.Assemble);
                if (rec == null || asmItem == null) throw new Exception("recipe or assembler fixture missing");
                detail += "rec=" + rec.ID + " asm=" + asmItem.ID + " ";

                Vector3 basePos = GameMain.mainPlayer.position + new Vector3(10f, 0f, 10f);
                srcId = factory.AddEntityDataWithComponents(MakeAssemblerEntityData(asmItem, basePos), 0);
                dstId = factory.AddEntityDataWithComponents(MakeAssemblerEntityData(asmItem, basePos + new Vector3(6f, 0f, 0f)), 0);
                if (srcId <= 0 || dstId <= 0 || srcId == dstId) throw new Exception("AddEntityDataWithComponents ids invalid: " + srcId + "," + dstId);
                if (factory.entityPool[dstId].id != dstId || factory.entityPool[srcId].id != srcId)
                    throw new Exception("entityPool id mismatch after add");

                int asmIdx = factory.entityPool[dstId].assemblerId;
                if (asmIdx <= 0 || asmIdx >= factory.factorySystem.assemblerPool.Length)
                    throw new Exception("assemblerId invalid: " + asmIdx);

                MethodInfo recipeUM = AccessTools.Method(typeof(GameHistoryData), "RecipeUnlocked", new Type[] { typeof(int) });
                if (recipeUM == null) throw new Exception("RecipeUnlocked(int) not found");
                harm.Patch(recipeUM, prefix: new HarmonyMethod(typeof(NcHooks), "RecipePrefix"));

                Type bpType = typeof(BuildingParameters);
                object bpBox = Activator.CreateInstance(bpType);
                MethodInfo copyFromM = FindMethod(bpType, "CopyFromFactoryObject", 4) ?? bpType.GetMethod("CopyFromFactoryObject", Nc.All);
                InvokeMethod(bpBox, copyFromM, srcId, factory, false, false);
                SetMemberValue(bpBox, "recipeId", rec.ID);
                SetMemberValue(bpBox, "filterId", 0);
                SetMemberValue(bpBox, "recipeType", rec.Type);
                SetMemberValue(bpBox, "type", BuildingType.Assembler);
                SetMemberValue(bpBox, "parameters", new int[] { 0 });

                MethodInfo pasteM = bpType.GetMethod("PasteToFactoryObject", Nc.All);
                MethodInfo applyM = bpType.GetMethod("ApplyPrebuildParametersToEntity", Nc.All);
                if (pasteM == null || applyM == null) throw new Exception("BuildingParameters paste/apply method missing");

                NcCfg.SB("PasteLockedRecipes", false);
                NcHooks.RecipeOverride = rec.ID;
                NcHooks.RecipeOverrideValue = false;

                InvokeMethod(null, applyM, dstId, 0, 0, new int[] { 0 }, "", factory);
                int beforePaste = factory.factorySystem.assemblerPool[asmIdx].recipeId;
                InvokeMethod(bpBox, pasteM, dstId, factory);
                int afterPaste = factory.factorySystem.assemblerPool[asmIdx].recipeId;

                InvokeMethod(null, applyM, dstId, 0, 0, new int[] { 0 }, "", factory);
                int beforeApply = factory.factorySystem.assemblerPool[asmIdx].recipeId;
                InvokeMethod(null, applyM, dstId, rec.ID, 0, new int[] { 0 }, "", factory);
                int afterApplyOff = factory.factorySystem.assemblerPool[asmIdx].recipeId;

                offRejected = beforePaste == 0 && beforeApply == 0 && afterPaste != rec.ID && afterApplyOff != rec.ID;
                detail += "off=(b1=" + beforePaste + ",paste=" + afterPaste + ",b2=" + beforeApply + ",apply=" + afterApplyOff + ") ";

                NcCfg.SB("PasteLockedRecipes", true);
                NcHooks.RecipeOverrideValue = false;
                InvokeMethod(null, applyM, dstId, 0, 0, new int[] { 0 }, "", factory);
                InvokeMethod(null, applyM, dstId, rec.ID, 0, new int[] { 0 }, "", factory);
                int afterApplyOn = factory.factorySystem.assemblerPool[asmIdx].recipeId;
                onAccepted = afterApplyOn == rec.ID;
                detail += "on=(apply=" + afterApplyOn + ") ";

                MethodInfo gateM = NcTypes.PasteLockedFeature.GetMethod("GateAssembler", Nc.All);
                if (gateM == null) throw new Exception("GateAssembler missing");
                object compBox = factory.factorySystem.assemblerPool[asmIdx];
                typeof(AssemblerComponent).GetField("recipeId", Nc.All).SetValue(compBox, rec.ID);

                NcHooks.RecipeOverride = rec.ID;
                NcCfg.SB("PasteLockedRecipes", true);
                NcHooks.RecipeOverrideValue = false;
                bool g1 = (bool)InvokeMethod(null, gateM, compBox);
                gateBlocksLocked = !g1;

                NcHooks.RecipeOverrideValue = true;
                bool g2 = (bool)InvokeMethod(null, gateM, compBox);
                gateAllowsUnlockedOn = g2;

                NcCfg.SB("PasteLockedRecipes", false);
                NcHooks.RecipeOverrideValue = true;
                bool g3 = (bool)InvokeMethod(null, gateM, compBox);
                gateAllowsUnlockedOff = g3;

                NcHooks.RecipeOverrideValue = false;
                bool g4 = (bool)InvokeMethod(null, gateM, compBox);
                gateDisabledWhenOff = g4;

                detail += "gate=(lockedOnCfg=" + g1 + ",unlockedOnCfg=" + g2 + ",unlockedOffCfg=" + g3 + ",lockedOffCfg=" + g4 + ")";
            }
            catch (Exception e)
            {
                detail += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { harm.UnpatchSelf(); } catch { }
                NcHooks.RecipeOverride = origOverride;
                NcHooks.RecipeOverrideValue = origOverrideVal;
                try { NcCfg.SB("PasteLockedRecipes", cfgOrig); } catch { }
                RemoveProbeEntity(factory, dstId);
                RemoveProbeEntity(factory, srcId);
                bool srcGone = factory == null || factory.entityPool[srcId].id != srcId;
                bool dstGone = factory == null || factory.entityPool[dstId].id != dstId;
                detail += " cleanup=(srcGone=" + srcGone + ",dstGone=" + dstGone + ",cfgRestored=" + (NcCfg.B("PasteLockedRecipes") == cfgOrig) + ")";
            }

            bool ok = offRejected && onAccepted && gateBlocksLocked && gateAllowsUnlockedOn && gateAllowsUnlockedOff && gateDisabledWhenOff;
            Nc.Report(Bug2Name, ok, detail);
        }
    }
}

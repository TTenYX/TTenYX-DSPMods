using System;
using System.Reflection;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        public static void RunBug3UndoCapacity()
        {
            MethodInfo getCur = NcTypes.UndoManager.GetMethod("GetCurrentPlayerData", Nc.All);
            object pu = getCur.Invoke(null, null);
            if (pu == null)
            {
                Nc.Report(Bug3Name, false, "PlayerUndo is null");
                return;
            }

            FieldInfo uf = pu.GetType().GetField("undoStack", Nc.All);
            FieldInfo rf = pu.GetType().GetField("redoStack", Nc.All);
            object origU = uf.GetValue(pu);
            object origR = rf.GetValue(pu);
            int origCap = NcCfg.I("UndoMaxHistory");
            string key = "UndoMaxHistory";
            bool ok7 = false, ok50 = false, okClampLow = false, okClampHigh = false;
            string detail = "";

            try
            {
                NcCfg.SI(key, 7);
                getCur.Invoke(null, null);
                object u1 = uf.GetValue(pu);
                ok7 = SizeOf(u1) == 7;
                detail = "cap7=" + SizeOf(u1);

                NcCfg.SI(key, 50);
                getCur.Invoke(null, null);
                object u2 = uf.GetValue(pu);
                ok50 = SizeOf(u2) == 50;
                detail += " cap50=" + SizeOf(u2);

                NcCfg.SI(key, 2);
                getCur.Invoke(null, null);
                object u3 = uf.GetValue(pu);
                okClampLow = SizeOf(u3) == 5;
                detail += " cap2clamped=" + SizeOf(u3);

                NcCfg.SI(key, 999);
                getCur.Invoke(null, null);
                object r4 = rf.GetValue(pu);
                okClampHigh = SizeOf(r4) == 200;
                detail += " redoCap999clamped=" + SizeOf(r4);
            }
            catch (Exception e)
            {
                detail += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                NcCfg.SI(key, origCap);
                uf.SetValue(pu, origU);
                rf.SetValue(pu, origR);
            }
            Nc.Report(Bug3Name, ok7 && ok50 && okClampLow && okClampHigh, detail);
        }

        private static int SizeOf(object stack) => (int)stack.GetType().GetProperty("Size").GetValue(stack, null);
    }
}

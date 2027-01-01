using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        private static void PatchAllowInput(Harmony h)
        {
            MethodInfo m = NcTypes.LocalHotkeyFallback.GetMethod("IsGameplayInputAllowed", Nc.All);
            if (m != null)
                h.Patch(m, prefix: new HarmonyMethod(typeof(NcInputAllowHook), "Pre"));
            NcInputAllowHook.Active = true;
        }

        private static void TickLocalChordForced(int mask, KeyCode key)
        {
            var h = new Harmony("bpto.nc.allow." + Guid.NewGuid().ToString("N"));
            bool oldInputing = VFInput.inputing;
            try
            {
                VFInput.inputing = false;
                PatchAllowInput(h);
                Nc.TickLocalChord(mask, key);
            }
            finally
            {
                VFInput.inputing = oldInputing;
                NcInputAllowHook.Active = false;
                try { h.UnpatchSelf(); } catch { }
            }
        }

        private static string NormFullPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            return Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static bool IsUnderOrEqualPath(string child, string root)
        {
            string c = NormFullPath(child);
            string r = NormFullPath(root);
            if (c.Length == 0 || r.Length == 0) return false;
            return c.Equals(r, StringComparison.OrdinalIgnoreCase)
                || c.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static bool MemberExists(Type t, string name)
        {
            return t.GetField(name, Nc.All) != null || t.GetProperty(name, Nc.All) != null;
        }

        private static object GetMemberValue(object obj, string name)
        {
            Type t = obj as Type ?? obj.GetType();
            object target = obj is Type ? null : obj;
            FieldInfo f = t.GetField(name, Nc.All);
            if (f != null) return f.GetValue(target);
            PropertyInfo p = t.GetProperty(name, Nc.All);
            if (p != null) return p.GetValue(target, null);
            throw new MissingMemberException(t.FullName, name);
        }

        private static void SetMemberValue(object obj, string name, object val)
        {
            Type t = obj as Type ?? obj.GetType();
            object target = obj is Type ? null : obj;
            FieldInfo f = t.GetField(name, Nc.All);
            if (f != null) { f.SetValue(target, val); return; }
            PropertyInfo p = t.GetProperty(name, Nc.All);
            if (p != null && p.CanWrite) { p.SetValue(target, val, null); return; }
            throw new MissingMemberException(t.FullName, name);
        }

        private static object InvokeMethod(object target, MethodBase mb, params object[] given)
        {
            MethodInfo mi = mb as MethodInfo;
            if (mi == null) throw new ArgumentException("MethodBase is not MethodInfo");
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length == given.Length) return mi.Invoke(target, given);
            object[] full = new object[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                if (i < given.Length)
                {
                    full[i] = given[i];
                }
                else if (ps[i].HasDefaultValue)
                {
                    object dv = ps[i].DefaultValue;
                    full[i] = dv == DBNull.Value ? (ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null) : dv;
                }
                else
                {
                    full[i] = ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null;
                }
            }
            return mi.Invoke(target, full);
        }

        private static MethodInfo FindMethod(Type t, string name, int paramCount)
        {
            foreach (MethodInfo m in t.GetMethods(Nc.All))
            {
                if (m.Name == name && m.GetParameters().Length == paramCount) return m;
            }
            return null;
        }

        private static BlueprintData MakeProbeBlueprint(short itemId)
        {
            BlueprintData bp = BlueprintData.CreateNew();
            ItemProto proto = LDB.items.Select(itemId);
            bp.buildings = new BlueprintBuilding[]
            {
                new BlueprintBuilding
                {
                    itemId = itemId,
                    modelIndex = proto != null ? (short)proto.ModelIndex : (short)0,
                    parameters = new int[0],
                    content = "",
                    areaIndex = 0
                }
            };
            return bp;
        }

        private static void CloseAllBuildTools(PlayerAction_Build action)
        {
            if (action == null) return;
            if (action.blueprintPasteTool != null) action.blueprintPasteTool._Close();
            if (action.blueprintCopyTool != null) action.blueprintCopyTool._Close();
        }
    }
}

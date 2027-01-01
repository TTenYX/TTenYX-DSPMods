using System.Reflection;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        public static object StaticMember(System.Type t, string name)
        {
            FieldInfo f = t.GetField(name, Nc.All);
            if (f != null) return f.GetValue(null);
            PropertyInfo p = t.GetProperty(name, Nc.All);
            return p != null ? p.GetValue(null, null) : null;
        }
    }
}

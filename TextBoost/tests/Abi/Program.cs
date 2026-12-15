using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

// Static ABI check: every game/BepInEx/Harmony member this plugin references must exist and be
// reachable in the installed assemblies, and each Harmony hook must have the shape it patches.
// No game process, no UI and no drawing.
internal static class Program
{
    private static int checks;
    private static void Need(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); checks++; }

    private static int Main(string[] a)
    {
        try
        {
            if (a.Length != 4) throw new ArgumentException("Abi <plugin DLL> <game Managed> <BepInEx core> <source catalog>");
            using var res = new DefaultAssemblyResolver();
            res.AddSearchDirectory(a[1]); res.AddSearchDirectory(a[2]);
            var rp = new ReaderParameters { AssemblyResolver = res };
            using var mod = AssemblyDefinition.ReadAssembly(a[0], rp);
            using var ui = AssemblyDefinition.ReadAssembly(Path.Combine(a[1], "UnityEngine.UI.dll"), rp);
            using var game = AssemblyDefinition.ReadAssembly(Path.Combine(a[1], "Assembly-CSharp.dll"), rp);

            var plugin = mod.MainModule.GetType("TextBoost.Plugin");
            Need(plugin != null && plugin.BaseType.FullName == "BepInEx.BaseUnityPlugin", "BepInEx base");
            var metadata = plugin.CustomAttributes.Single(x => x.AttributeType.Name == "BepInPlugin");
            Need((string)metadata.ConstructorArguments[0].Value == "TTenYX.TextBoost", "GUID");
            Need((string)metadata.ConstructorArguments[1].Value == "TextBoost", "plugin name");
            Need((string)metadata.ConstructorArguments[2].Value == "0.0.3", "plugin version");
            Need(plugin.CustomAttributes.Any(x => x.AttributeType.Name == "BepInProcess" && (string)x.ConstructorArguments[0].Value == "DSPGAME.exe"), "process filter");
            Need(!mod.MainModule.Types.Any(x => x.Namespace == "UnityEngine" || x.Namespace == "UnityEngine.UI"), "test stubs must not ship");

            var catalog = (EmbeddedResource)mod.MainModule.Resources.Single(r => r.Name == "TextBoost.Controls");
            Need(catalog.GetResourceData().SequenceEqual(File.ReadAllBytes(a[3])), "embedded catalog differs");
            Console.WriteLine("Game MVID=" + game.MainModule.Mvid + "; UI MVID=" + ui.MainModule.Mvid);

            var modules = new Dictionary<string, int>();
            foreach (var member in mod.MainModule.GetMemberReferences())
            {
                var scope = member.DeclaringType.GetElementType().Scope?.Name ?? "";
                if (!(scope.StartsWith("UnityEngine", StringComparison.Ordinal) || scope == "Assembly-CSharp" || scope == "BepInEx" || scope == "0Harmony")) continue;
                if (member is MethodReference m) { var real = m.Resolve(); Need(real != null, "method missing: " + m.FullName); Need(real.IsPublic || real.IsFamily || real.IsFamilyOrAssembly, "method not accessible: " + m.FullName); }
                else if (member is FieldReference f) { var real = f.Resolve(); Need(real != null && real.IsPublic, "field missing/private: " + f.FullName); }
                modules[scope] = modules.TryGetValue(scope, out int n) ? n + 1 : 1;
            }
            foreach (var pair in modules.OrderBy(x => x.Key)) Console.WriteLine("runtime references " + pair.Key + " = " + pair.Value);

            var display = mod.MainModule.GetType("TextBoost.Display");
            Need(display != null, "display type");
            var targets = new[] { ("UnityEngine.UI.Text", "GetGenerationSettings", "Legacy"), ("UnityEngine.UI.Text", "GetMeshGenerationSettings", "Mesh"), ("UnityEngine.UI.Text", "GetMeshGenerationMinimalSettings", "Tiny"), ("UnityEngine.UI.Text", "get_pixelsPerUnit", "Pixels"), ("UnityEngine.UI.Text", "OnEnable", "ForgetText"), ("UnityEngine.UI.Graphic", "OnTransformParentChanged", "ForgetGraphic"), ("UnityEngine.UI.Graphic", "OnCanvasHierarchyChanged", "ForgetGraphic") };
            foreach (var (type, name, handler) in targets)
            {
                var t = ui.MainModule.GetType(type);
                Need(t != null, "type " + type);
                var method = t.Methods.Single(x => x.Name == name);
                var hook = display.Methods.Single(x => x.Name == handler);
                Need(method.HasBody && hook.IsStatic, "hook target " + name);
                foreach (var arg in hook.Parameters)
                    if (arg.Name == "__result") Need(arg.ParameterType.IsByReference && arg.ParameterType.GetElementType().FullName == method.ReturnType.FullName, "result signature " + name);
            }
            foreach (var owner in new[] { "UnityEngine.UI.Text", "UnityEngine.UI.InputField" })
            {
                var t = ui.MainModule.GetType(owner);
                var begin = display.Methods.Single(x => x.Name == (owner.EndsWith("InputField") ? "BeginInputMeasure" : "BeginTextMeasure"));
                foreach (var g in new[] { "get_preferredWidth", "get_preferredHeight" })
                {
                    var m = t.Methods.Single(x => x.Name == g);
                    Need(m.HasBody && m.Parameters.Count == 0 && m.ReturnType.FullName == "System.Single", "measurable getter " + owner + "." + g);
                }
                Need(begin.Parameters[0].Name == "__instance" && begin.Parameters[0].ParameterType.FullName == owner, "measurement owner " + owner);
                Need(begin.Parameters[1].Name == "__state" && begin.Parameters[1].IsOut && begin.Parameters[1].ParameterType.GetElementType().FullName == "TextBoost.Display/MeasureFrame", "measurement prefix state " + owner);
            }
            var end = display.Methods.Single(x => x.Name == "EndMeasure");
            Need(end.Parameters.Count == 1 && end.Parameters[0].Name == "__state" && end.Parameters[0].ParameterType.FullName == "TextBoost.Display/MeasureFrame", "measurement finalizer");

            var option = game.MainModule.GetType("UIOptionWindow");
            Need(option != null, "options window");
            Need(option.Methods.Any(m => m.Name == "TempOptionToUI"), "options refresh anchor");
            Need(option.Fields.Any(f => f.Name == "uiLayoutHeightComp" && f.FieldType.FullName == "UnityEngine.UI.Slider"), "UI layout slider field");
            Need(option.Fields.Any(f => f.Name == "uiLayoutHeightComp1" && f.FieldType.FullName == "UnityEngine.UI.Text"), "UI layout value text field");
            Console.WriteLine("ABI PASS=" + checks + " FAIL=0");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("ABI FAIL after " + checks + ": " + ex); return 1; }
    }
}

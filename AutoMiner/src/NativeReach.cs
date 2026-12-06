using System;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Utils;
using UnityEngine;

namespace AutoMiner;

internal static class NativeReach
{
    private static Func<BuildTool_Click, bool> surveyCheck;
    [ThreadStatic] private static BuildTool_Click activeSurvey;
    [ThreadStatic] private static float activeRadiusSquared;
    internal static bool Available => surveyCheck != null;

    internal static void Prepare()
    {
        var original = typeof(BuildTool_Click).GetMethod(nameof(BuildTool_Click.CheckBuildConditions), Type.EmptyTypes);
        if (original == null) throw new MissingMethodException(nameof(BuildTool_Click), nameof(BuildTool_Click.CheckBuildConditions));
        // Copy the CLR method body, not Harmony's composed wrapper. Never register a
        // patch on the live check: a later mod cannot replace the range expression
        // in our copy or revoke the already-created validator.
        var compiled = Compile(original);
        // Exercise the generated method before advertising availability. The
        // native empty-preview early return requires neither a planet nor Unity I/O.
        if (compiled(EmptyTool())) throw new InvalidOperationException("An empty mining survey was accepted.");
        surveyCheck = compiled;
    }

    private static BuildTool_Click EmptyTool()
    {
#if NET8_0_OR_GREATER
        var tool = (BuildTool_Click)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(BuildTool_Click));
#else
        var tool = (BuildTool_Click)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(BuildTool_Click));
#endif
        var previews = typeof(BuildTool).GetProperty(nameof(BuildTool.buildPreviews)).GetSetMethod(true);
        previews.Invoke(tool, new object[] { new System.Collections.Generic.List<BuildPreview>() });
        return tool;
    }

    internal static Func<BuildTool_Click, bool> Compile(MethodInfo original)
    {
        using var copy = new DynamicMethodDefinition(original);
        if (!copy.Definition.IsStatic || copy.Definition.Parameters.Count != 1 ||
            copy.Definition.Parameters[0].ParameterType.FullName != typeof(BuildTool_Click).FullName)
            throw new NotSupportedException("Unexpected mining validator signature.");
        copy.Definition.Body.InitLocals = original.GetMethodBody().InitLocals;
        if (!PatchDistance(copy.Definition.Body))
            throw new NotSupportedException("The game's mining distance expression is not recognized.");
        return (Func<BuildTool_Click, bool>)copy.Generate().CreateDelegate(typeof(Func<BuildTool_Click, bool>));
    }

    internal static bool PatchDistance(Mono.Cecil.Cil.MethodBody body)
    {
        var code = body.Instructions;
        var first = -1;
        var second = -1;
        for (var i = 0; i < code.Count; ++i)
        {
            if (code[i].OpCode != OpCodes.Ldfld || code[i].Operand is not FieldReference field ||
                field.DeclaringType.FullName != typeof(Mecha).FullName || field.Name != nameof(Mecha.buildArea) ||
                field.FieldType.MetadataType != MetadataType.Single) continue;
            if (first < 0) first = i;
            else if (second < 0) second = i;
            else return false;
        }
        if (first < 0 || second != first + 4 || !IsRangeRead(first) || !IsRangeRead(second) ||
            second + 2 >= code.Count || code[second + 1].OpCode != OpCodes.Mul ||
            code[second + 2].OpCode.Code is not (Code.Stloc or Code.Stloc_S or Code.Stloc_0 or Code.Stloc_1 or Code.Stloc_2 or Code.Stloc_3))
            return false;

        // Keep the native calculation, labels and independent height check. The
        // copied threshold alone is max(native squared range, explicit request).
        var larger = typeof(NativeReach).GetMethod(nameof(RangeForSurvey), BindingFlags.Static | BindingFlags.NonPublic);
        var il = body.GetILProcessor();
        var argument = il.Create(OpCodes.Ldarg_0);
        il.InsertAfter(code[second + 1], argument);
        il.InsertAfter(argument, il.Create(OpCodes.Call, body.Method.Module.ImportReference(larger)));
        return true;

        bool IsRangeRead(int at) => at >= 3 && code[at - 3].OpCode == OpCodes.Ldarg_0 &&
            IsGetter(code[at - 2], typeof(BuildTool), "get_player") && IsGetter(code[at - 1], typeof(Player), "get_mecha");
    }

    private static bool IsGetter(Instruction instruction, Type owner, string name) =>
        (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt) &&
        instruction.Operand is MethodReference method && method.DeclaringType.FullName == owner.FullName && method.Name == name;

    internal static bool Check(BuildTool_Click tool, Vector3 site, bool allowRemote)
    {
        var check = surveyCheck;
        if (check == null) return false;
        var requested = 0f;
        if (allowRemote)
        {
            var radius = (site - tool.player.position).magnitude + 1f;
            requested = radius * radius;
            if (float.IsNaN(requested) || float.IsInfinity(requested)) return false;
        }
        return WithRadiusSquared(tool, requested, check);
    }

    internal static T WithRadiusSquared<T>(BuildTool_Click tool, float requested, Func<BuildTool_Click, T> check)
    {
        var previousTool = activeSurvey;
        var previousRadius = activeRadiusSquared;
        activeSurvey = tool;
        activeRadiusSquared = requested;
        try { return check(tool); }
        finally
        {
            activeSurvey = previousTool;
            activeRadiusSquared = previousRadius;
        }
    }

    internal static float RangeForSurvey(float vanilla, BuildTool_Click tool) =>
        activeSurvey != null && ReferenceEquals(tool, activeSurvey) && activeRadiusSquared > vanilla ? activeRadiusSquared : vanilla;
}

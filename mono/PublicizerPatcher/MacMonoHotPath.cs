#if BEPINEX_PRELOADER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace OhMyMods.PublicizerPatcher;

internal static class MacMonoHotPath
{
    private const string Context = "UnityEngine.Rendering.ScriptableRenderContext";
    private const string Camera = "UnityEngine.Camera";
    private const string CameraList = "System.Collections.Generic.List`1<" + Camera + ">";
    private const string CommandBuffer = "UnityEngine.Rendering.CommandBuffer";
    private const string Target = "UnityEngine.Rendering.RenderTargetIdentifier";
    private const string Transform = "UnityEngine.Transform";

    internal static IReadOnlyDictionary<string, bool> Apply(AssemblyDefinition assembly, bool enabled = true)
    {
        var module = assembly.MainModule;
        enabled &= assembly.Name.Name == "Assembly-CSharp";
        var pipeline = enabled ? module.GetType("KingdomRenderPipeline") : null;
        return new Dictionary<string, bool>
        {
            [nameof(ClearTextureConstName)] = pipeline != null && ClearTextureConstName(pipeline),
            [nameof(RenderListOverride)] = pipeline != null && RenderListOverride(pipeline),
            [nameof(RenderMainCamCleanup)] = pipeline != null && RenderMainCamCleanup(pipeline),
            [nameof(WorldUpdateSeasonValues)] = enabled && WorldUpdateSeasonValues(module.GetType("World")),
            [nameof(ScannerAndParallaxEarlyOut)] = enabled && ScannerAndParallaxEarlyOut(module)
        };
    }

    private static bool ClearTextureConstName(TypeDefinition pipeline)
    {
        var method = Method(pipeline, "ClearTexture", "System.Void", Context + "&", Target, "UnityEngine.Color", "System.String");
        if (!MatchBody(method, ClearTextureIL) || Field(pipeline, "clearToBGColorCmdBuf", CommandBuffer) == null)
            return false;

        // The two name-building paths converge at set_name. All following commands stay in place.
        var instructions = method.Body.Instructions;
        var loadName = instructions[2];
        loadName.OpCode = OpCodes.Ldstr;
        loadName.Operand = "Clear texture";
        for (int i = 0; i < 10; i++) instructions.RemoveAt(3);
        return true;
    }

    private static bool RenderListOverride(TypeDefinition pipeline)
    {
        var renderArray = Method(pipeline, "Render", "System.Void", Context, Camera + "[]");
        if (pipeline.BaseType?.FullName != "UnityEngine.Rendering.RenderPipeline"
            || renderArray == null || !renderArray.IsVirtual || renderArray.IsNewSlot
            || renderArray.Parameters[1].ParameterType is not ArrayType { IsVector: true } array
            || !MatchBody(renderArray, RenderArrayIL)
            || !Locals(renderArray.Body, "System.Boolean", "System.Boolean", Camera + "[]",
                "System.Int32", Camera, "KingdomRenderPipeline/CamType")
            || pipeline.Methods.Any(m => m.Name == "Render" && Parameters(m, Context, CameraList))
            || pipeline.Fields.Any(f => f.Name == "_kemCachedCameras"))
            return false;

        TypeDefinition baseType;
        try { baseType = pipeline.BaseType.Resolve(); }
        catch (AssemblyResolutionException) { return false; }

        var baseArray = Method(baseType, "Render", "System.Void", Context, Camera + "[]");
        var baseList = Method(baseType, "Render", "System.Void", Context, CameraList);
        if (baseArray == null || !baseArray.IsVirtual || !baseArray.IsFamily || baseArray.IsFinal
            || baseList == null || !baseList.IsVirtual || !baseList.IsFamily || baseList.IsFinal
            || !baseList.IsNewSlot || !MatchBody(baseList, BaseRenderListIL)
            || baseList.Parameters[1].ParameterType is not GenericInstanceType list
            || baseList.Body.Instructions[4].Operand is not MethodReference toArray
            || toArray.ReturnType is not ArrayType { ElementType: GenericParameter element })
            return false;

        var module = pipeline.Module;
        var listType = module.ImportReference(list);
        var intType = module.TypeSystem.Int32;
        var getCount = new MethodReference("get_Count", intType, listType) { HasThis = true };
        var getItem = new MethodReference("get_Item", element, listType) { HasThis = true };
        getItem.Parameters.Add(new ParameterDefinition(intType));
        var arrayClear = new MethodReference("Clear", module.TypeSystem.Void,
            new TypeReference("System", "Array", module, module.TypeSystem.CoreLibrary));
        arrayClear.Parameters.Add(new ParameterDefinition(arrayClear.DeclaringType));
        arrayClear.Parameters.Add(new ParameterDefinition(intType));
        arrayClear.Parameters.Add(new ParameterDefinition(intType));

        var cache = CacheField("_kemCachedCameras", array);
        var render = new MethodDefinition("Render",
            MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.HideBySig,
            module.TypeSystem.Void);
        render.Parameters.Add(new ParameterDefinition("ctx", ParameterAttributes.None, renderArray.Parameters[0].ParameterType));
        render.Parameters.Add(new ParameterDefinition("cameras", ParameterAttributes.None, listType));
        render.Body.InitLocals = true;
        var cameras = new VariableDefinition(array);
        var count = new VariableDefinition(intType);
        var index = new VariableDefinition(intType);
        render.Body.Variables.Add(cameras);
        render.Body.Variables.Add(count);
        render.Body.Variables.Add(index);
        var il = render.Body.GetILProcessor();

        var loadCache = Instruction.Create(OpCodes.Ldsfld, cache);
        var allocate = Instruction.Create(OpCodes.Ldloc, count);
        var takeCache = Instruction.Create(OpCodes.Ldnull);
        var tryStart = Instruction.Create(OpCodes.Ldc_I4_0);
        var copy = Instruction.Create(OpCodes.Ldloc, cameras);
        var checkIndex = Instruction.Create(OpCodes.Ldloc, index);
        var finallyStart = Instruction.Create(OpCodes.Ldloc, cameras);
        var done = Instruction.Create(OpCodes.Ret);

        // Null uses a zero-length array. Take the buffer out of the slot while rendering so
        // camera callbacks that render recursively cannot overwrite the caller's camera list.
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Brfalse, loadCache);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Callvirt, getCount);
        il.Emit(OpCodes.Stloc, count);
        il.Append(loadCache);
        il.Emit(OpCodes.Stloc, cameras);
        il.Emit(OpCodes.Ldloc, cameras);
        il.Emit(OpCodes.Brfalse, allocate);
        il.Emit(OpCodes.Ldloc, cameras);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Ldloc, count);
        il.Emit(OpCodes.Beq, takeCache);
        il.Append(allocate);
        il.Emit(OpCodes.Newarr, array.ElementType);
        il.Emit(OpCodes.Stloc, cameras);

        il.Append(takeCache);
        il.Emit(OpCodes.Stsfld, cache);
        il.Append(tryStart);
        il.Emit(OpCodes.Stloc, index);
        il.Emit(OpCodes.Br, checkIndex);
        il.Append(copy);
        il.Emit(OpCodes.Ldloc, index);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Ldloc, index);
        il.Emit(OpCodes.Callvirt, getItem);
        il.Emit(OpCodes.Stelem_Ref);
        il.Emit(OpCodes.Ldloc, index);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, index);
        il.Append(checkIndex);
        il.Emit(OpCodes.Ldloc, count);
        il.Emit(OpCodes.Blt, copy);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldloc, cameras);
        il.Emit(OpCodes.Callvirt, renderArray);
        il.Emit(OpCodes.Leave, done);

        il.Append(finallyStart);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldloc, count);
        il.Emit(OpCodes.Call, arrayClear);
        il.Emit(OpCodes.Ldloc, cameras);
        il.Emit(OpCodes.Stsfld, cache);
        il.Emit(OpCodes.Endfinally);
        il.Append(done);
        render.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
        {
            TryStart = tryStart,
            TryEnd = finallyStart,
            HandlerStart = finallyStart,
            HandlerEnd = done
        });

        pipeline.Fields.Add(cache);
        pipeline.Methods.Add(render);
        return true;
    }

    private static bool RenderMainCamCleanup(TypeDefinition pipeline)
    {
        var main = Method(pipeline, "RenderMainCam", "System.Void", Context + "&", Camera,
            "UnityEngine.Rendering.CullingResults", "MainCamera");
        var draw = Method(pipeline, "DrawCamera", "System.Void", Context, Camera,
            "KingdomRenderPipeline/CamType", "KingdomRenderPipeline/ICameraEvents");
        var buffer = Field(pipeline, "CopyToGameTextureCmdBuf", CommandBuffer);
        if (main == null || draw == null || buffer == null || main.Body.HasExceptionHandlers
            || Field(pipeline, "tempWaterTextureId", "System.Int32", isStatic: true) == null
            || pipeline.Methods.Any(m => m != draw && m.HasBody && Calls(m, main).Any()))
            return false;

        var body = main.Body;
        int water = FindUnique(body, WaterCopyIL);
        int tail = body.Instructions.Count - 3;
        if (water < 0 || body.Variables.Count <= 6 || body.Variables[5].VariableType.FullName != "System.Int32"
            || body.Variables[6].VariableType.FullName != "UnityEngine.RenderTexture"
            || !Matches(body, tail, SubmitTailIL) || !DrawSubmitsAfterMain(draw, main))
            return false;

        var blitSetup = body.Instructions[water + 31];
        var waterInterior = new HashSet<Instruction>(
            body.Instructions.Skip(water + 1).Take(WaterCopyIL.Split('\n').Length - 1));
        var tailLoad = body.Instructions[tail];
        var tailSubmit = body.Instructions[tail + 1];
        var tailReturn = body.Instructions[tail + 2];
        if (body.Instructions.Any(i =>
            i.Operand is Instruction target && (target == tailSubmit || waterInterior.Contains(target))
            || i.Operand is Instruction[] targets && targets.Any(t =>
                t == tailLoad || t == tailSubmit || waterInterior.Contains(t))))
            return false;

        var il = body.GetILProcessor();
        var clear = (MethodReference)body.Instructions[water + 6].Operand;
        il.InsertBefore(blitSetup, Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(blitSetup, Instruction.Create(OpCodes.Ldfld, buffer));
        il.InsertBefore(blitSetup, Instruction.Create(OpCodes.Callvirt, clear));
        // The optional fullscreen pass already branches to this epilogue.
        foreach (var instruction in body.Instructions)
            if (instruction.Operand == tailLoad) instruction.Operand = tailReturn;
        il.Remove(tailLoad);
        il.Remove(tailSubmit);
        WidenBranches(body);
        return true;
    }

    private static bool DrawSubmitsAfterMain(MethodDefinition draw, MethodDefinition main)
    {
        var body = draw.Body;
        int afterMain = FindUnique(body, DrawSubmitIL);
        if (afterMain < 0) return false;

        var join = body.Instructions[afterMain];
        var calls = Calls(draw, main).ToArray();
        return calls.Length == 2
            && Matches(body, body.Instructions.IndexOf(calls[0]) - 7, DrawPlayersIL)
            && calls.All(call => call.Next.Operand == join);
    }

    private static bool WorldUpdateSeasonValues(TypeDefinition world)
    {
        var update = Method(world, "UpdateSeasonValues", "System.Void");
        var seasons = Field(world, "SEASONS", "System.Array", isStatic: true);
        var ctor = world?.Methods.FirstOrDefault(m => m.Name == ".cctor" && m.IsStatic && m.HasBody);
        var season = world?.Module.GetType("Season");
        if (update == null || seasons == null || season == null || !season.IsEnum
            || Field(world, "currentSeason", "Season") == null
            || Field(world, "seasonTransitionPercentages", "System.Collections.Generic.Dictionary`2<Season,System.Single>") == null
            || world.Fields.Any(f => f.Name == "_kemSeasons")
            || !MatchBody(ctor, SeasonInitializerIL)
            || world.Methods.Any(m => m != ctor && m.HasBody && m.Body.Instructions.Any(i =>
                (i.OpCode == OpCodes.Stsfld || i.OpCode == OpCodes.Ldsflda) && i.Operand == seasons))
            || !Matches(update.Body, 0, SeasonUpdateIL, exact: true)
            || !Locals(update.Body, "System.Single", "Season", "System.Collections.IEnumerator", "Season", "System.Single", "System.IDisposable"))
            return false;

        var original = update.Body.Instructions;
        var handlers = update.Body.ExceptionHandlers;
        if (handlers.Count != 1 || handlers[0].HandlerType != ExceptionHandlerType.Finally
            || handlers[0].TryStart != original[7] || handlers[0].TryEnd != original[33]
            || handlers[0].HandlerStart != original[33] || handlers[0].HandlerEnd != original[41])
            return false;

        // Preserve the initial Winter value, the dictionary writes, and the ordered > comparison.
        var array = new ArrayType(season);
        var cache = CacheField("_kemSeasons", array);
        var body = new MethodBody(update) { InitLocals = true };
        body.Variables.Add(new VariableDefinition(world.Module.TypeSystem.Single)); // max
        body.Variables.Add(new VariableDefinition(season)); // winning season
        var values = new VariableDefinition(array);
        var index = new VariableDefinition(world.Module.TypeSystem.Int32);
        body.Variables.Add(values);
        body.Variables.Add(new VariableDefinition(season)); // current element
        body.Variables.Add(new VariableDefinition(world.Module.TypeSystem.Single)); // current percentage
        body.Variables.Add(index);

        var il = body.GetILProcessor();
        var storeValues = Instruction.Create(OpCodes.Stloc, values);
        var checkIndex = Instruction.Create(OpCodes.Ldloc, index);
        var readSeason = Instruction.Create(OpCodes.Ldloc, values);
        var advance = Instruction.Create(OpCodes.Ldloc, index);

        CopyInstructions(original, 0, 4, body);
        il.Emit(OpCodes.Ldsfld, cache);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Brtrue, storeValues);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldsfld, seasons);
        il.Emit(OpCodes.Castclass, array);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stsfld, cache);
        il.Append(storeValues);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, index);
        il.Emit(OpCodes.Br, checkIndex);

        il.Append(readSeason);
        il.Emit(OpCodes.Ldloc, index);
        il.Emit(OpCodes.Ldelem_Any, season);
        CopyInstructions(original, 11, 24, body);
        il.Emit(OpCodes.Ble_Un, advance);
        CopyInstructions(original, 25, 29, body);
        il.Append(advance);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, index);
        il.Append(checkIndex);
        il.Emit(OpCodes.Ldloc, values);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Blt, readSeason);
        CopyInstructions(original, 41, 45, body);

        world.Fields.Add(cache);
        update.Body = body;
        return true;
    }

    private static bool ScannerAndParallaxEarlyOut(ModuleDefinition module)
    {
        var scanner = module.GetType("Scanner");
        var closest = Method(scanner, "GetClosest", "UnityEngine.GameObject", "System.Boolean");
        var count = Field(scanner, "_numFiltered", "System.Int32");
        var parallax = module.GetType("Parallax2D");
        var preCull = Method(parallax, "OnCameraPreCull", "System.Void", Transform, "System.Int32");
        if (closest == null || count == null || closest.Body.HasExceptionHandlers
            || Method(scanner, "Refresh", "System.Void", "System.Boolean") == null
            || Field(scanner, "observer", Transform) == null
            || Field(scanner, "_filtered", "UnityEngine.GameObject[]") == null
            || !Locals(closest.Body, "System.Int32", "System.Single", "System.Single", "UnityEngine.GameObject",
                "System.Int32", "UnityEngine.GameObject", "Lurker", "System.Single")
            || !Matches(closest.Body, 0, ScannerStartIL)
            || !Matches(closest.Body, 71, ScannerEndIL)
            || closest.Body.Instructions.Count != 80
            || !MatchBody(preCull, ParallaxIL) || !Locals(preCull.Body, "UnityEngine.Vector3", "System.Single", "System.Int32")
            || Field(parallax, "_transform", Transform) == null
            || Field(parallax, "ratio", "UnityEngine.Vector2") == null
            || Field(parallax, "showOnCamera", "Parallax2D/Parallax2DCamera") == null
            || Field(parallax, "subLayers", "System.Collections.Generic.List`1<Parallax2DParentRelative>") == null)
            return false;

        var scan = closest.Body.GetILProcessor();
        var continueScan = closest.Body.Instructions[3];
        scan.InsertBefore(continueScan, Instruction.Create(OpCodes.Ldarg_0));
        scan.InsertBefore(continueScan, Instruction.Create(OpCodes.Ldfld, count));
        scan.InsertBefore(continueScan, Instruction.Create(OpCodes.Ldc_I4_0));
        scan.InsertBefore(continueScan, Instruction.Create(OpCodes.Bgt, continueScan));
        scan.InsertBefore(continueScan, Instruction.Create(OpCodes.Ldnull));
        scan.InsertBefore(continueScan, Instruction.Create(OpCodes.Ret));
        WidenBranches(closest.Body);

        var il = preCull.Body.GetILProcessor();
        var position = preCull.Body.Variables[0];
        var targetX = new VariableDefinition(module.TypeSystem.Single);
        var startAddress = preCull.Body.Instructions[17];
        var storeX = preCull.Body.Instructions[25];
        var sublayers = preCull.Body.Instructions[30];
        var xField = (FieldReference)storeX.Operand;
        preCull.Body.Variables.Add(targetX);
        il.Remove(startAddress);
        il.InsertBefore(storeX, Instruction.Create(OpCodes.Conv_R4));
        il.InsertBefore(storeX, Instruction.Create(OpCodes.Stloc, targetX));
        il.InsertBefore(storeX, Instruction.Create(OpCodes.Ldloca, position));
        il.InsertBefore(storeX, Instruction.Create(OpCodes.Ldfld, xField));
        il.InsertBefore(storeX, Instruction.Create(OpCodes.Ldloc, targetX));
        il.InsertBefore(storeX, Instruction.Create(OpCodes.Beq, sublayers));
        il.InsertBefore(storeX, Instruction.Create(OpCodes.Ldloca, position));
        il.InsertBefore(storeX, Instruction.Create(OpCodes.Ldloc, targetX));
        WidenBranches(preCull.Body);
        return true;
    }

    private static FieldDefinition CacheField(string name, TypeReference type)
        => new FieldDefinition(name, FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.NotSerialized, type);

    private static MethodDefinition Method(TypeDefinition type, string name, string returns, params string[] parameters)
        => type?.Methods.FirstOrDefault(m => m.Name == name && m.HasBody && m.HasThis && !m.HasGenericParameters
            && m.ReturnType.FullName == returns && Parameters(m, parameters));

    private static bool Parameters(MethodReference method, params string[] names)
        => method.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(names);

    private static FieldDefinition Field(TypeDefinition type, string name, string fieldType, bool isStatic = false)
        => type?.Fields.FirstOrDefault(f => f.Name == name && f.IsStatic == isStatic && f.FieldType.FullName == fieldType);

    private static bool Locals(MethodBody body, params string[] names)
        => body.Variables.Select(v => v.VariableType.FullName).SequenceEqual(names);

    private static IEnumerable<Instruction> Calls(MethodDefinition caller, MethodDefinition target)
        => caller.Body.Instructions.Where(i => i.Operand is MethodReference m && m.FullName == target.FullName);

    private static bool MatchBody(MethodDefinition method, string pattern)
        => method != null && !method.Body.HasExceptionHandlers && Matches(method.Body, 0, pattern, exact: true);

    private static bool Matches(MethodBody body, int start, string pattern, bool exact = false)
        => Matches(body, start, pattern.Split('\n'), exact);

    private static bool Matches(MethodBody body, int start, string[] pattern, bool exact)
    {
        var instructions = body.Instructions;
        if (start < 0 || start + pattern.Length > instructions.Count
            || (exact && start + pattern.Length != instructions.Count))
            return false;

        for (int i = 0; i < pattern.Length; i++)
        {
            var instruction = instructions[start + i];
            string expected = pattern[i];
            int split = expected.IndexOf(' ');
            if (split < 0)
            {
                if (instruction.OpCode.Name != expected || instruction.Operand != null) return false;
                continue;
            }
            if (instruction.OpCode.Name != expected.Substring(0, split)
                || !MatchesOperand(instructions, start, instruction.Operand, expected.Substring(split + 1)))
                return false;
        }
        return true;
    }

    private static bool MatchesOperand(IList<Instruction> instructions, int start, object operand, string expected)
    {
        // @N denotes an instruction index relative to the start of the pattern.
        if (operand is Instruction branch)
            return expected[0] == '@' && int.TryParse(expected.Substring(1), out int index)
                && start + index >= 0 && start + index < instructions.Count && branch == instructions[start + index];
        if (operand is float value)
            return expected == "float.MaxValue" ? value == float.MaxValue
                : float.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && value == number;
        if (operand is ParameterDefinition parameter) return expected == "P_" + parameter.Index;
        if (operand is VariableDefinition variable) return expected == "V_" + variable.Index;
        if (operand is string literal) return expected == "\"" + literal + "\"";
        return expected == Convert.ToString(operand, CultureInfo.InvariantCulture);
    }

    private static int FindUnique(MethodBody body, string pattern)
    {
        var lines = pattern.Split('\n');
        int index = -1;
        for (int i = 0; i <= body.Instructions.Count - lines.Length; i++)
        {
            if (!Matches(body, i, lines, exact: false)) continue;
            if (index >= 0) return -1;
            index = i;
        }
        return index;
    }

    private static void CopyInstructions(IList<Instruction> source, int start, int end, MethodBody destination)
    {
        // The matched ranges contain no branches or parameter operands. Rebind long local operands.
        for (int i = start; i < end; i++)
        {
            var original = source[i];
            var copy = Instruction.Create(OpCodes.Nop);
            copy.OpCode = original.OpCode;
            copy.Operand = original.Operand is VariableDefinition local ? destination.Variables[local.Index] : original.Operand;
            destination.Instructions.Add(copy);
        }
    }

    // Cecil recomputes MaxStack on write. Widen existing short jumps in bodies whose layout grew.
    private static void WidenBranches(MethodBody body)
    {
        foreach (var i in body.Instructions)
        {
            i.OpCode = i.OpCode.Code switch
            {
                Code.Br_S => OpCodes.Br,
                Code.Brfalse_S => OpCodes.Brfalse,
                Code.Brtrue_S => OpCodes.Brtrue,
                Code.Beq_S => OpCodes.Beq,
                Code.Bge_S => OpCodes.Bge,
                Code.Bge_Un_S => OpCodes.Bge_Un,
                Code.Bgt_S => OpCodes.Bgt,
                Code.Bgt_Un_S => OpCodes.Bgt_Un,
                Code.Ble_S => OpCodes.Ble,
                Code.Ble_Un_S => OpCodes.Ble_Un,
                Code.Blt_S => OpCodes.Blt,
                Code.Blt_Un_S => OpCodes.Blt_Un,
                Code.Bne_Un_S => OpCodes.Bne_Un,
                Code.Leave_S => OpCodes.Leave,
                _ => i.OpCode
            };
        }
    }

    // The patterns below were checked against the shipped Mac 2.4.7 & 2.5.3 Mono assemblies.
    private const string ClearTextureIL = """
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::clearToBGColorCmdBuf
        ldarg.s P_3
        call System.Boolean System.String::IsNullOrEmpty(System.String)
        brtrue.s @9
        ldstr "Clear texture "
        ldarg.s P_3
        call System.String System.String::Concat(System.String,System.String)
        br.s @13
        ldstr "Clear texture {0}"
        ldarg.2
        box UnityEngine.Rendering.RenderTargetIdentifier
        call System.String System.String::Format(System.String,System.Object)
        callvirt System.Void UnityEngine.Rendering.CommandBuffer::set_name(System.String)
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::clearToBGColorCmdBuf
        callvirt System.Void UnityEngine.Rendering.CommandBuffer::Clear()
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::clearToBGColorCmdBuf
        ldarg.2
        callvirt System.Void UnityEngine.Rendering.CommandBuffer::SetRenderTarget(UnityEngine.Rendering.RenderTargetIdentifier)
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::clearToBGColorCmdBuf
        ldc.i4.1
        ldc.i4.1
        ldarg.3
        callvirt System.Void UnityEngine.Rendering.CommandBuffer::ClearRenderTarget(System.Boolean,System.Boolean,UnityEngine.Color)
        ldarg.1
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::clearToBGColorCmdBuf
        call System.Void UnityEngine.Rendering.ScriptableRenderContext::ExecuteCommandBuffer(UnityEngine.Rendering.CommandBuffer)
        ret
        """;

    private const string RenderArrayIL = """
        ldc.i4.0
        stloc.0
        ldarg.2
        ldlen
        conv.i4
        ldc.i4.1
        bne.un.s @13
        ldarg.2
        ldc.i4.0
        ldelem.ref
        ldsfld UnityEngine.Camera KingdomRenderPipeline::_screenCam
        call System.Boolean UnityEngine.Object::op_Inequality(UnityEngine.Object,UnityEngine.Object)
        br.s @14
        ldc.i4.0
        stloc.1
        ldloc.1
        brtrue.s @24
        ldarg.0
        ldarga.s P_0
        ldc.i4.s -3
        call UnityEngine.Rendering.RenderTargetIdentifier UnityEngine.Rendering.RenderTargetIdentifier::op_Implicit(UnityEngine.Rendering.BuiltinRenderTextureType)
        call UnityEngine.Color UnityEngine.Color::get_clear()
        ldstr "BufferPtr"
        call System.Void KingdomRenderPipeline::ClearTexture(UnityEngine.Rendering.ScriptableRenderContext&,UnityEngine.Rendering.RenderTargetIdentifier,UnityEngine.Color,System.String)
        ldarg.2
        stloc.2
        ldc.i4.0
        stloc.3
        br.s @63
        ldloc.2
        ldloc.3
        ldelem.ref
        stloc.s V_4
        ldarg.0
        ldloc.s V_4
        call KingdomRenderPipeline/CamType KingdomRenderPipeline::GetCamType(UnityEngine.Camera)
        stloc.s V_5
        ldloc.s V_5
        ldc.i4.3
        bne.un.s @47
        ldloc.0
        brtrue.s @47
        ldc.i4.1
        stloc.0
        ldarg.0
        ldarg.1
        call System.Void KingdomRenderPipeline::Finalise(UnityEngine.Rendering.ScriptableRenderContext)
        ldarg.0
        ldloc.s V_5
        call System.Boolean KingdomRenderPipeline::ShouldRenderCamType(KingdomRenderPipeline/CamType)
        brfalse.s @59
        ldarg.0
        ldarg.1
        ldloc.s V_4
        ldloc.s V_5
        ldarg.0
        ldloc.s V_5
        call KingdomRenderPipeline/ICameraEvents KingdomRenderPipeline::GetCamEvents(KingdomRenderPipeline/CamType)
        call System.Void KingdomRenderPipeline::DrawCamera(UnityEngine.Rendering.ScriptableRenderContext,UnityEngine.Camera,KingdomRenderPipeline/CamType,KingdomRenderPipeline/ICameraEvents)
        ldloc.3
        ldc.i4.1
        add
        stloc.3
        ldloc.3
        ldloc.2
        ldlen
        conv.i4
        blt.s @29
        call T Coatsink.Common.SingletonMonoBehaviour`1<Managers>::get_Inst()
        ldnull
        call System.Boolean UnityEngine.Object::op_Equality(UnityEngine.Object,UnityEngine.Object)
        brtrue.s @74
        ldloc.0
        brtrue.s @81
        ldloc.0
        brtrue.s @81
        ldloc.1
        brtrue.s @81
        ldarg.0
        ldarg.1
        call System.Void KingdomRenderPipeline::Finalise(UnityEngine.Rendering.ScriptableRenderContext)
        ret
        """;

    private const string BaseRenderListIL = """
        nop
        ldarg.0
        ldarg.1
        ldarg.2
        callvirt !0[] System.Collections.Generic.List`1<UnityEngine.Camera>::ToArray()
        callvirt System.Void UnityEngine.Rendering.RenderPipeline::Render(UnityEngine.Rendering.ScriptableRenderContext,UnityEngine.Camera[])
        nop
        ret
        """;

    private const string WaterCopyIL = """
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::CopyToGameTextureCmdBuf
        ldstr "Create temp water RT"
        callvirt System.Void UnityEngine.Rendering.CommandBuffer::set_name(System.String)
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::CopyToGameTextureCmdBuf
        callvirt System.Void UnityEngine.Rendering.CommandBuffer::Clear()
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::CopyToGameTextureCmdBuf
        ldsfld System.Int32 KingdomRenderPipeline::tempWaterTextureId
        ldloc.s V_6
        callvirt System.Int32 UnityEngine.Texture::get_width()
        ldloc.s V_6
        callvirt System.Int32 UnityEngine.Texture::get_height()
        ldloc.s V_6
        callvirt System.Int32 UnityEngine.RenderTexture::get_depth()
        ldloc.s V_6
        callvirt UnityEngine.FilterMode UnityEngine.Texture::get_filterMode()
        ldc.i4.7
        callvirt System.Void UnityEngine.Rendering.CommandBuffer::GetTemporaryRT(System.Int32,System.Int32,System.Int32,System.Int32,UnityEngine.FilterMode,UnityEngine.RenderTextureFormat)
        ldarg.1
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::CopyToGameTextureCmdBuf
        call System.Void UnityEngine.Rendering.ScriptableRenderContext::ExecuteCommandBuffer(UnityEngine.Rendering.CommandBuffer)
        ldarg.0
        ldarg.1
        ldsfld System.Int32 KingdomRenderPipeline::tempWaterTextureId
        call UnityEngine.Rendering.RenderTargetIdentifier UnityEngine.Rendering.RenderTargetIdentifier::op_Implicit(System.Int32)
        call UnityEngine.Color UnityEngine.Color::get_clear()
        ldstr "Temp Water RT"
        call System.Void KingdomRenderPipeline::ClearTexture(UnityEngine.Rendering.ScriptableRenderContext&,UnityEngine.Rendering.RenderTargetIdentifier,UnityEngine.Color,System.String)
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::CopyToGameTextureCmdBuf
        ldloc.s V_5
        call UnityEngine.Rendering.RenderTargetIdentifier UnityEngine.Rendering.RenderTargetIdentifier::op_Implicit(System.Int32)
        ldsfld System.Int32 KingdomRenderPipeline::tempWaterTextureId
        call UnityEngine.Rendering.RenderTargetIdentifier UnityEngine.Rendering.RenderTargetIdentifier::op_Implicit(System.Int32)
        callvirt System.Void UnityEngine.Rendering.CommandBuffer::Blit(UnityEngine.Rendering.RenderTargetIdentifier,UnityEngine.Rendering.RenderTargetIdentifier)
        ldarg.1
        ldarg.0
        ldfld UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline::CopyToGameTextureCmdBuf
        call System.Void UnityEngine.Rendering.ScriptableRenderContext::ExecuteCommandBuffer(UnityEngine.Rendering.CommandBuffer)
        """;

    private const string SubmitTailIL = """
        ldarg.1
        call System.Void UnityEngine.Rendering.ScriptableRenderContext::Submit()
        ret
        """;

    private const string DrawSubmitIL = """
        ldarga.s P_0
        call System.Void UnityEngine.Rendering.ScriptableRenderContext::Submit()
        ldarg.s P_3
        brfalse.s @16
        ldarg.s P_3
        ldarg.2
        callvirt UnityEngine.Rendering.CommandBuffer KingdomRenderPipeline/ICameraEvents::OnPostRenderSubmit(UnityEngine.Camera)
        """;

    private const string DrawPlayersIL = """
        ldarg.0
        ldarga.s P_0
        ldarg.2
        ldloc.1
        call T Coatsink.Common.SingletonMonoBehaviour`1<CameraMarshaller>::get_Inst()
        ldc.i4.0
        callvirt MainCamera CameraMarshaller::GetCamera(System.Int32)
        call System.Void KingdomRenderPipeline::RenderMainCam(UnityEngine.Rendering.ScriptableRenderContext&,UnityEngine.Camera,UnityEngine.Rendering.CullingResults,MainCamera)
        br.s @46
        ldarg.0
        ldarga.s P_0
        ldarg.2
        ldloc.1
        call T Coatsink.Common.SingletonMonoBehaviour`1<CameraMarshaller>::get_Inst()
        ldc.i4.1
        callvirt MainCamera CameraMarshaller::GetCamera(System.Int32)
        call System.Void KingdomRenderPipeline::RenderMainCam(UnityEngine.Rendering.ScriptableRenderContext&,UnityEngine.Camera,UnityEngine.Rendering.CullingResults,MainCamera)
        br.s @46
        """;

    private const string SeasonInitializerIL = """
        ldtoken Season
        call System.Type System.Type::GetTypeFromHandle(System.RuntimeTypeHandle)
        call System.Array System.Enum::GetValues(System.Type)
        stsfld System.Array World::SEASONS
        ret
        """;

    private const string SeasonUpdateIL = """
        ldc.r4 0
        stloc.0
        ldc.i4.4
        stloc.1
        ldsfld System.Array World::SEASONS
        callvirt System.Collections.IEnumerator System.Array::GetEnumerator()
        stloc.2
        br.s @29
        ldloc.2
        callvirt System.Object System.Collections.IEnumerator::get_Current()
        unbox.any Season
        stloc.3
        call T Coatsink.Common.SingletonMonoBehaviour`1<Managers>::get_Inst()
        ldfld Director Managers::director
        ldloc.3
        callvirt System.Single Director::GetSeasonTransitionPercentage(Season)
        stloc.s V_4
        ldarg.0
        ldfld System.Collections.Generic.Dictionary`2<Season,System.Single> World::seasonTransitionPercentages
        ldloc.3
        ldloc.s V_4
        callvirt System.Void System.Collections.Generic.Dictionary`2<Season,System.Single>::set_Item(!0,!1)
        ldloc.s V_4
        ldloc.0
        ble.un.s @29
        ldloc.3
        stloc.1
        ldloc.s V_4
        stloc.0
        ldloc.2
        callvirt System.Boolean System.Collections.IEnumerator::MoveNext()
        brtrue.s @8
        leave.s @41
        ldloc.2
        isinst System.IDisposable
        stloc.s V_5
        ldloc.s V_5
        brfalse.s @40
        ldloc.s V_5
        callvirt System.Void System.IDisposable::Dispose()
        endfinally
        ldarg.0
        ldloc.1
        stfld Season World::currentSeason
        ret
        """;

    private const string ScannerStartIL = """
        ldarg.0
        ldc.i4.0
        call System.Void Scanner::Refresh(System.Boolean)
        ldc.i4.0
        stloc.0
        ldc.r4 float.MaxValue
        stloc.1
        ldarg.0
        ldfld UnityEngine.Transform Scanner::observer
        callvirt UnityEngine.Transform UnityEngine.Component::get_transform()
        callvirt UnityEngine.Vector3 UnityEngine.Transform::get_position()
        ldfld System.Single UnityEngine.Vector3::x
        stloc.2
        ldnull
        stloc.3
        ldc.i4.0
        stloc.s V_4
        br.s @71
        ldarg.0
        ldfld UnityEngine.GameObject[] Scanner::_filtered
        ldloc.s V_4
        ldelem.ref
        stloc.s V_5
        """;

    private const string ScannerEndIL = """
        ldloc.s V_4
        ldarg.0
        ldfld System.Int32 Scanner::_numFiltered
        blt @-53
        ldarg.0
        ldloc.0
        stfld System.Int32 Scanner::_numFiltered
        ldloc.3
        ret
        """;

    private const string ParallaxIL = """
        ldarg.0
        ldfld Parallax2D/Parallax2DCamera Parallax2D::showOnCamera
        ldc.i4.2
        beq.s @9
        ldarg.2
        ldarg.0
        ldfld Parallax2D/Parallax2DCamera Parallax2D::showOnCamera
        beq.s @9
        ret
        ldarg.0
        ldfld UnityEngine.Transform Parallax2D::_transform
        callvirt UnityEngine.Vector3 UnityEngine.Transform::get_position()
        stloc.0
        ldarg.1
        callvirt UnityEngine.Vector3 UnityEngine.Transform::get_position()
        ldfld System.Single UnityEngine.Vector3::x
        stloc.1
        ldloca.s V_0
        ldloc.1
        ldc.r4 1
        ldarg.0
        ldflda UnityEngine.Vector2 Parallax2D::ratio
        ldfld System.Single UnityEngine.Vector2::x
        sub
        mul
        stfld System.Single UnityEngine.Vector3::x
        ldarg.0
        ldfld UnityEngine.Transform Parallax2D::_transform
        ldloc.0
        callvirt System.Void UnityEngine.Transform::set_position(UnityEngine.Vector3)
        ldc.i4.0
        stloc.2
        br.s @44
        ldarg.0
        ldfld System.Collections.Generic.List`1<Parallax2DParentRelative> Parallax2D::subLayers
        ldloc.2
        callvirt !0 System.Collections.Generic.List`1<Parallax2DParentRelative>::get_Item(System.Int32)
        ldloc.1
        ldarg.2
        callvirt System.Void Parallax2DParentRelative::OnCameraPreCull(System.Single,System.Int32)
        ldloc.2
        ldc.i4.1
        add
        stloc.2
        ldloc.2
        ldarg.0
        ldfld System.Collections.Generic.List`1<Parallax2DParentRelative> Parallax2D::subLayers
        callvirt System.Int32 System.Collections.Generic.List`1<Parallax2DParentRelative>::get_Count()
        blt.s @33
        ret
        """;

}
#endif

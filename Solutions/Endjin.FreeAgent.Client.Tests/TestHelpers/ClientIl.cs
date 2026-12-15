// <copyright file="ClientIl.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace Endjin.FreeAgent.Client.Tests.TestHelpers;

/// <summary>
/// Reads the IL of the client assembly, for convention tests that check how resource classes send
/// requests and use the cache.
/// </summary>
internal static class ClientIl
{
    private const BindingFlags AllDeclared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    /// <summary>
    /// Gets the public resource classes: those with a public constructor that takes a <see cref="FreeAgentClient"/> first.
    /// </summary>
    public static IReadOnlyList<Type> ResourceTypes { get; } = [.. typeof(FreeAgentClient).Assembly
        .GetExportedTypes()
        .Where(type => type.IsClass
            && !type.IsAbstract
            && type.Namespace == typeof(FreeAgentClient).Namespace
            && type.GetConstructors().Any(c => c.GetParameters() is [{ ParameterType: var first }, ..] && first == typeof(FreeAgentClient)))
        .OrderBy(type => type.Name)];

    /// <summary>
    /// Gets every method and constructor declared by a type and by the types nested in it, which hold
    /// its async state machines, lambdas and closures.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The methods.</returns>
    public static IEnumerable<MethodBase> MethodsIncludingNested(Type type)
    {
        foreach (MethodBase method in type.GetMethods(AllDeclared).Cast<MethodBase>().Concat(type.GetConstructors(AllDeclared)))
        {
            yield return method;
        }

        foreach (Type nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
        {
            foreach (MethodBase method in MethodsIncludingNested(nested))
            {
                yield return method;
            }
        }
    }

    /// <summary>
    /// Gets the methods a method runs: itself, its async state machine, and every method of the client
    /// assembly it calls or makes a delegate to, transitively, except those of the excluded types.
    /// </summary>
    /// <param name="root">The method to start from.</param>
    /// <param name="excluded">Types whose methods are not followed.</param>
    /// <returns>The methods reached.</returns>
    public static HashSet<MethodBase> Reachable(MethodBase root, params Type[] excluded)
    {
        HashSet<MethodBase> reached = [];
        Queue<MethodBase> queue = new([root]);
        Assembly assembly = typeof(FreeAgentClient).Assembly;

        while (queue.TryDequeue(out MethodBase? method))
        {
            if (!reached.Add(method))
            {
                continue;
            }

            if (method.GetCustomAttribute<StateMachineAttribute>() is { StateMachineType: Type stateMachine }
                && stateMachine.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) is MethodInfo moveNext)
            {
                queue.Enqueue(moveNext);
            }

            foreach (Instruction instruction in Instructions(method))
            {
                if (instruction.OpCode.OperandType == OperandType.InlineMethod
                    && ResolveMethod(method, instruction.Operand) is MethodBase called
                    && called.Module.Assembly == assembly
                    && !excluded.Contains(OuterType(called.DeclaringType!)))
                {
                    queue.Enqueue(called is MethodInfo { IsGenericMethod: true } generic ? generic.GetGenericMethodDefinition() : called);
                }
            }
        }

        return reached;
    }

    /// <summary>
    /// Gets the string values a method uses: its literals, and the values of the string fields it reads.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns>The strings.</returns>
    public static IEnumerable<string> Strings(MethodBase method)
    {
        foreach (Instruction instruction in Instructions(method))
        {
            if (instruction.OpCode.OperandType == OperandType.InlineString)
            {
                yield return method.Module.ResolveString(instruction.Operand);
            }
            else if ((instruction.OpCode == OpCodes.Ldfld || instruction.OpCode == OpCodes.Ldsfld)
                && ResolveField(method, instruction.Operand) is FieldInfo field)
            {
                foreach (string value in FieldStrings(field))
                {
                    yield return value;
                }
            }
        }
    }

    /// <summary>
    /// Gets the methods a method calls or makes a delegate to, in the order they appear.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns>The methods.</returns>
    public static IEnumerable<MethodBase> Calls(MethodBase method)
    {
        foreach (Instruction instruction in Instructions(method))
        {
            if (instruction.OpCode.OperandType == OperandType.InlineMethod && ResolveMethod(method, instruction.Operand) is MethodBase called)
            {
                yield return called;
            }
        }
    }

    /// <summary>
    /// Gets the name of the source method an IL method belongs to, so an async method's
    /// <c>MoveNext</c> is reported under the method's own name.
    /// </summary>
    /// <param name="method">The IL method.</param>
    /// <returns>"Type.Method".</returns>
    public static string Describe(MethodBase method)
    {
        // A state machine (<Method>d__1, or <<Method>b__0>d for an async lambda) names its method in its type;
        // a lambda or local function (<Method>b__1_0, <Method>g__Local|1_0) names it in its own name. A closure
        // class (<>c, <>c__DisplayClass1_0) names no method, so the lambda's own name is used.
        string name = SourceMethodName(method.DeclaringType?.Name) ?? SourceMethodName(method.Name) ?? method.Name;
        return $"{OuterType(method.DeclaringType!).Name}.{name}";
    }

    /// <summary>
    /// Gets the source method a compiler-generated name, such as <c>&lt;GetAsync&gt;d__4</c>, belongs to.
    /// </summary>
    /// <param name="generatedName">The name.</param>
    /// <returns>The method name, or <see langword="null"/> if the name names none.</returns>
    private static string? SourceMethodName(string? generatedName)
    {
        if (generatedName is null || !generatedName.StartsWith('<'))
        {
            return null;
        }

        string name = generatedName.TrimStart('<');
        int end = name.IndexOf('>');
        return end > 0 ? name[..end] : null;
    }

    /// <summary>
    /// Gets the outermost type that a type is nested in, or the type itself.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The outermost type.</returns>
    public static Type OuterType(Type type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    /// <summary>
    /// Walks a method's IL, returning each instruction's opcode and, for instructions with an integer or
    /// token operand, that operand.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns>The instructions.</returns>
    public static IEnumerable<Instruction> Instructions(MethodBase method)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            yield break;
        }

        int position = 0;
        while (position < il.Length)
        {
            int offset = position;
            short value = il[position++];
            if (value == 0xFE)
            {
                value = (short)(0xFE00 | il[position++]);
            }

            OpCode opCode = OpCodesByValue[value];
            int operandSize = OperandSize(opCode, il, position);
            int operand = operandSize switch
            {
                1 when opCode.OperandType == OperandType.ShortInlineI => (sbyte)il[position],
                1 when opCode.OperandType == OperandType.ShortInlineVar => il[position],
                2 => BitConverter.ToUInt16(il, position),
                4 when opCode.OperandType != OperandType.InlineSwitch => BitConverter.ToInt32(il, position),
                _ => 0,
            };

            int next = position + operandSize;
            int[] targets = opCode.OperandType switch
            {
                OperandType.ShortInlineBrTarget => [next + (sbyte)il[position]],
                OperandType.InlineBrTarget => [next + operand],
                OperandType.InlineSwitch => [.. Enumerable.Range(0, BitConverter.ToInt32(il, position))
                    .Select(i => next + BitConverter.ToInt32(il, position + 4 + (4 * i)))],
                _ => [],
            };

            yield return new Instruction(opCode, operand, offset, targets);
            position = next;
        }
    }

    /// <summary>
    /// Gets how many values an instruction pops from the evaluation stack and how many it pushes.
    /// </summary>
    /// <param name="method">The method the instruction is in.</param>
    /// <param name="instruction">The instruction.</param>
    /// <returns>The number of values popped and pushed.</returns>
    public static (int Pops, int Pushes) StackEffect(MethodBase method, Instruction instruction)
    {
        OpCode opCode = instruction.OpCode;
        MethodBase? called = opCode.OperandType == OperandType.InlineMethod ? ResolveMethod(method, instruction.Operand) : null;

        int pops = opCode.StackBehaviourPop switch
        {
            StackBehaviour.Pop0 => 0,
            StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
            StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8
                or StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8 or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi => 2,
            StackBehaviour.Varpop when called is not null =>
                called.GetParameters().Length + (!called.IsStatic && opCode != OpCodes.Newobj ? 1 : 0),
            StackBehaviour.Varpop => 0,
            _ => 3,
        };

        int pushes = opCode.StackBehaviourPush switch
        {
            StackBehaviour.Push0 => 0,
            StackBehaviour.Push1_push1 => 2,
            StackBehaviour.Varpush when called is MethodInfo info => info.ReturnType == typeof(void) ? 0 : 1,
            StackBehaviour.Varpush => 0,
            _ => 1,
        };

        return (pops, pushes);
    }

    /// <summary>
    /// Gets the source method an IL method belongs to: for an async state machine's <c>MoveNext</c>, the
    /// method that starts the state machine; otherwise the method itself.
    /// </summary>
    /// <param name="method">The IL method.</param>
    /// <returns>The source method.</returns>
    public static MethodBase Owner(MethodBase method)
    {
        if (method.Name == "MoveNext" && method.DeclaringType is { DeclaringType: Type outer } stateMachine)
        {
            MethodBase? owner = outer.GetMethods(AllDeclared)
                .FirstOrDefault(m => m.GetCustomAttribute<StateMachineAttribute>()?.StateMachineType == stateMachine);
            if (owner is not null)
            {
                return owner;
            }
        }

        return method;
    }

    /// <summary>
    /// Gets whether a method is a compiler-generated local function.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns><see langword="true"/> for a local function.</returns>
    public static bool IsLocalFunction(MethodBase method) => method.Name.StartsWith('<') && method.Name.Contains(">g__", StringComparison.Ordinal);

    /// <summary>
    /// Gets the local variable or field an instruction loads or stores, if it is one that does.
    /// </summary>
    /// <param name="method">The method the instruction is in.</param>
    /// <param name="instruction">The instruction.</param>
    /// <param name="store"><see langword="true"/> to match stores; <see langword="false"/> to match loads.</param>
    /// <returns>A description of the slot, or <see langword="null"/>.</returns>
    public static string? Slot(MethodBase method, Instruction instruction, bool store)
    {
        OpCode o = instruction.OpCode;
        if (store)
        {
            if (o == OpCodes.Stloc_0) { return "loc0"; }
            if (o == OpCodes.Stloc_1) { return "loc1"; }
            if (o == OpCodes.Stloc_2) { return "loc2"; }
            if (o == OpCodes.Stloc_3) { return "loc3"; }
            if (o == OpCodes.Stloc_S || o == OpCodes.Stloc) { return $"loc{instruction.Operand}"; }
            if (o == OpCodes.Stfld) { return ResolveField(method, instruction.Operand) is FieldInfo f ? $"fld:{f.DeclaringType!.FullName}.{f.Name}" : null; }
        }
        else
        {
            if (o == OpCodes.Ldloc_0) { return "loc0"; }
            if (o == OpCodes.Ldloc_1) { return "loc1"; }
            if (o == OpCodes.Ldloc_2) { return "loc2"; }
            if (o == OpCodes.Ldloc_3) { return "loc3"; }
            if (o == OpCodes.Ldloc_S || o == OpCodes.Ldloc) { return $"loc{instruction.Operand}"; }
            if (o == OpCodes.Ldfld) { return ResolveField(method, instruction.Operand) is FieldInfo f ? $"fld:{f.DeclaringType!.FullName}.{f.Name}" : null; }
        }

        return null;
    }


    private static IEnumerable<string> FieldStrings(FieldInfo field)
    {
        if (field.FieldType != typeof(string))
        {
            yield break;
        }

        if (field.IsStatic)
        {
            // Reading a static readonly field runs the static constructor that assigns it.
            if (field.GetValue(null) is string value)
            {
                yield return value;
            }

            yield break;
        }

        // An instance field is assigned in a constructor: every literal a constructor stores into it.
        foreach (ConstructorInfo constructor in field.DeclaringType!.GetConstructors(AllDeclared).Where(c => !c.IsStatic))
        {
            string? lastLiteral = null;
            foreach (Instruction instruction in Instructions(constructor))
            {
                if (instruction.OpCode.OperandType == OperandType.InlineString)
                {
                    lastLiteral = constructor.Module.ResolveString(instruction.Operand);
                }
                else if (instruction.OpCode == OpCodes.Stfld
                    && lastLiteral is not null
                    && ResolveField(constructor, instruction.Operand) == field)
                {
                    yield return lastLiteral;
                }
            }
        }
    }

    public static MethodBase? ResolveMethod(MethodBase method, int token)
    {
        try
        {
            return method.Module.ResolveMethod(token, GenericArguments(method.DeclaringType), method.IsGenericMethod ? method.GetGenericArguments() : null);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static FieldInfo? ResolveField(MethodBase method, int token)
    {
        try
        {
            return method.Module.ResolveField(token, GenericArguments(method.DeclaringType), method.IsGenericMethod ? method.GetGenericArguments() : null);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static Type[]? GenericArguments(Type? type) => type is { IsGenericType: true } ? type.GetGenericArguments() : null;

    private static int OperandSize(OpCode opCode, byte[] il, int position) => opCode.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
        _ => 4,
    };

    /// <summary>
    /// An IL instruction.
    /// </summary>
    /// <param name="OpCode">The opcode.</param>
    /// <param name="Operand">The integer or metadata token operand, or 0 if it has neither.</param>
    /// <param name="Offset">The instruction's offset in the method's IL.</param>
    /// <param name="Targets">The offsets a branch or switch instruction can jump to; otherwise empty.</param>
    internal readonly record struct Instruction(OpCode OpCode, int Operand, int Offset, int[] Targets);
}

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
        string name = method.Name;
        if (method.DeclaringType is { Name: string declaring } && declaring.StartsWith('<'))
        {
            name = declaring[1..declaring.IndexOf('>')];
        }
        else if (name.StartsWith('<'))
        {
            name = name[1..name.IndexOf('>')];
        }

        return $"{OuterType(method.DeclaringType!).Name}.{name}";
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
                4 when opCode.OperandType != OperandType.InlineSwitch => BitConverter.ToInt32(il, position),
                _ => 0,
            };

            yield return new Instruction(opCode, operand);
            position += operandSize;
        }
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

    private static MethodBase? ResolveMethod(MethodBase method, int token)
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

    private static FieldInfo? ResolveField(MethodBase method, int token)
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
    internal readonly record struct Instruction(OpCode OpCode, int Operand);
}

// <copyright file="JsonContextConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Reflection;
using System.Reflection.Emit;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that every type the client reads or writes with <see cref="SharedJsonOptions.SourceGenOptions"/>
/// is registered in <see cref="FreeAgentJsonContext"/>. An unregistered type compiles, but every call that
/// uses it throws <see cref="NotSupportedException"/> at run time.
/// </summary>
/// <remarks>
/// The test reads the IL of every method in the client assembly, including the state machines of async
/// methods and the closures of lambdas, and collects the type arguments of calls to the generic
/// methods that serialise with <see cref="SharedJsonOptions.SourceGenOptions"/>.
/// </remarks>
[TestClass]
public class JsonContextConventionTests
{
    private const BindingFlags AllDeclared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    [TestMethod]
    public void TypesSerialisedWithSourceGenOptions_AreAllRegisteredInFreeAgentJsonContext()
    {
        // Arrange
        HashSet<MethodInfo> sourceGenMethods = SourceGenMethodDefinitions();

        // Act
        Dictionary<Type, HashSet<string>> usages = FindTypeArguments(typeof(FreeAgentClient).Assembly, sourceGenMethods);
        List<string> unregistered = [.. usages
            .Where(usage => FreeAgentJsonContext.Default.GetTypeInfo(usage.Key) is null)
            .Select(usage => $"{usage.Key.Name} (used by {string.Join(", ", usage.Value.Order())})")
            .Order()];

        // Assert
        usages.Keys.ShouldContain(typeof(Domain.BankFeedRoot), "The IL scan should find the types the resource classes deserialise.");
        usages.Keys.ShouldContain(typeof(Domain.CategoryCreateRequestRoot), "The IL scan should find the request bodies the resource classes serialise.");
        unregistered.ShouldBeEmpty("These types are used with SharedJsonOptions.SourceGenOptions but are not registered in FreeAgentJsonContext.");
    }

    /// <summary>
    /// Gets the generic method definitions whose type argument is serialised with
    /// <see cref="SharedJsonOptions.SourceGenOptions"/>.
    /// </summary>
    private static HashSet<MethodInfo> SourceGenMethodDefinitions()
    {
        HashSet<MethodInfo> methods =
        [
            .. typeof(ClientBase).GetMethods(AllDeclared).Where(m => m.IsGenericMethodDefinition && m.Name is "PostJsonAsync" or "PutJsonAsync"),
            .. typeof(HttpResponseMessageExtensions).GetMethods(AllDeclared).Where(m => m.IsGenericMethodDefinition && m.Name is "ReadAsAsync" or "ReadContentAsJsonAsync"),
            .. typeof(HttpContentJsonExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.IsGenericMethodDefinition && m.Name == "ReadFromJsonAsync"),
        ];

        methods.Count.ShouldBeGreaterThanOrEqualTo(5, "The generic JSON helpers were not found by name.");
        return methods;
    }

    private static Dictionary<Type, HashSet<string>> FindTypeArguments(Assembly assembly, HashSet<MethodInfo> sourceGenMethods)
    {
        Dictionary<Type, HashSet<string>> usages = [];

        foreach (Type type in assembly.GetTypes())
        {
            IEnumerable<MethodBase> methods = [.. type.GetMethods(AllDeclared), .. type.GetConstructors(AllDeclared)];

            foreach (MethodBase method in methods)
            {
                foreach (MethodInfo called in CalledMethods(method))
                {
                    if (!called.IsGenericMethod || !sourceGenMethods.Contains(called.GetGenericMethodDefinition()))
                    {
                        continue;
                    }

                    Type typeArgument = called.GetGenericArguments()[0];
                    if (typeArgument.ContainsGenericParameters)
                    {
                        continue;
                    }

                    if (!usages.TryGetValue(typeArgument, out HashSet<string>? callers))
                    {
                        callers = [];
                        usages[typeArgument] = callers;
                    }

                    callers.Add(OuterTypeName(type));
                }
            }
        }

        return usages;
    }

    /// <summary>
    /// Walks a method's IL and resolves the target of every call instruction.
    /// </summary>
    private static IEnumerable<MethodInfo> CalledMethods(MethodBase method)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            yield break;
        }

        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } declaringType ? declaringType.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;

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

            if (opCode.OperandType == OperandType.InlineMethod)
            {
                int token = BitConverter.ToInt32(il, position);
                MethodBase? target = null;
                try
                {
                    target = method.Module.ResolveMethod(token, typeArguments, methodArguments);
                }
                catch (ArgumentException)
                {
                }

                if (target is MethodInfo targetMethod)
                {
                    yield return targetMethod;
                }
            }

            position += operandSize;
        }
    }

    private static int OperandSize(OpCode opCode, byte[] il, int position) => opCode.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
        _ => 4,
    };

    private static string OuterTypeName(Type type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type.Name;
    }
}

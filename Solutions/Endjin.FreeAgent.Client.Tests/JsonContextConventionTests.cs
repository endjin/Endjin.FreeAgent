// <copyright file="JsonContextConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Reflection;
using System.Reflection.Emit;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that every API type the client reads or writes as JSON is registered in
/// <see cref="FreeAgentJsonContext"/>. An unregistered type compiles, but a call that serialises it with
/// <see cref="SharedJsonOptions.SourceGenOptions"/> throws <see cref="NotSupportedException"/> at run time.
/// </summary>
/// <remarks>
/// <para>
/// The test reads the IL of every method in the client assembly, including the state machines of async
/// methods and the closures of lambdas, and collects the type arguments of calls to these generic methods:
/// <list type="bullet">
/// <item><description><c>ClientBase.PostJsonAsync</c>, <c>PutJsonAsync</c> and <c>SendActionJsonAsync</c>, which serialise the body with <see cref="SharedJsonOptions.SourceGenOptions"/>.</description></item>
/// <item><description><c>ReadFromJsonAsync</c>, <c>ReadAsAsync</c> and <c>ReadContentAsJsonAsync</c>, which the client calls with <see cref="SharedJsonOptions.SourceGenOptions"/>.</description></item>
/// <item><description><c>ClientBase.ExecuteRequestAndFollowLinksAsync</c> and <c>ExecuteRequestAndFollowLinksAsyncEnumerable</c>.
/// Paging deserialises with <see cref="SharedJsonOptions.Instance"/>, which does not need the context, so these
/// types would work unregistered today. They are checked anyway so that every root type is registered and paging
/// can move to the source-generated options without failing at run time.</description></item>
/// </list>
/// </para>
/// <para>
/// Not covered, deliberately:
/// <list type="bullet">
/// <item><description>Direct <see cref="JsonSerializer"/> calls. The only ones serialise with
/// <see cref="SharedJsonOptions.Instance"/> (<c>BankStatementUploads</c>) or deserialise an open generic
/// <c>T</c> (paging in <c>ClientBase</c>, whose closed types are covered through its callers above).</description></item>
/// <item><description><c>JsonContent.Create&lt;T&gt;</c>. The resource classes call it only for empty transition
/// bodies (<c>new { }</c> or <c>new object()</c>) with the default options, and an anonymous type cannot be registered.
/// <c>PostJsonAsync</c>, <c>PutJsonAsync</c> and <c>SendActionJsonAsync</c>, which serialise with the source-generated options, are covered.</description></item>
/// </list>
/// </para>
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
    public void TypesReadOrWrittenAsJson_AreAllRegisteredInFreeAgentJsonContext()
    {
        // Arrange
        HashSet<MethodInfo> jsonMethods = JsonMethodDefinitions();

        // Act
        Dictionary<Type, HashSet<string>> usages = FindTypeArguments(typeof(FreeAgentClient).Assembly, jsonMethods);
        List<string> unregistered = [.. usages
            .Where(usage => FreeAgentJsonContext.Default.GetTypeInfo(usage.Key) is null)
            .Select(usage => $"{usage.Key.Name} (used by {string.Join(", ", usage.Value.Order())})")
            .Order()];

        // Assert
        usages.Keys.ShouldContain(typeof(Domain.BankFeedRoot), "The IL scan should find the types the resource classes deserialise.");
        usages.Keys.ShouldContain(typeof(Domain.CategoryCreateRequestRoot), "The IL scan should find the request bodies the resource classes serialise.");
        usages.Keys.ShouldContain(typeof(Domain.InvoiceEmailRoot), "The IL scan should find the request bodies the resource classes send to action endpoints.");
        usages.Keys.ShouldContain(typeof(Domain.EstimateEmailRoot), "The IL scan should find the request bodies the resource classes send to action endpoints.");
        usages.Keys.ShouldContain(typeof(Domain.CreditNoteEmailRoot), "The IL scan should find the request bodies the resource classes send to action endpoints.");
        usages.Keys.ShouldContain(typeof(Domain.ContactsRoot), "The IL scan should find the types the resource classes page through.");
        unregistered.ShouldBeEmpty("These types are read or written as JSON but are not registered in FreeAgentJsonContext.");
    }

    /// <summary>
    /// Gets the generic method definitions whose type argument is read or written as JSON.
    /// </summary>
    private static HashSet<MethodInfo> JsonMethodDefinitions()
    {
        HashSet<MethodInfo> methods =
        [
            .. typeof(ClientBase).GetMethods(AllDeclared).Where(m => m.IsGenericMethodDefinition && m.Name is "PostJsonAsync" or "PutJsonAsync" or "SendActionJsonAsync" or "ExecuteRequestAndFollowLinksAsync" or "ExecuteRequestAndFollowLinksAsyncEnumerable"),
            .. typeof(HttpResponseMessageExtensions).GetMethods(AllDeclared).Where(m => m.IsGenericMethodDefinition && m.Name is "ReadAsAsync" or "ReadContentAsJsonAsync" or "ReadOptionalJsonAsync"),
            .. typeof(HttpContentJsonExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.IsGenericMethodDefinition && m.Name == "ReadFromJsonAsync"),
        ];

        methods.Count.ShouldBeGreaterThanOrEqualTo(8, "The generic JSON helpers were not found by name.");
        return methods;
    }

    private static Dictionary<Type, HashSet<string>> FindTypeArguments(Assembly assembly, HashSet<MethodInfo> jsonMethods)
    {
        Dictionary<Type, HashSet<string>> usages = [];

        foreach (Type type in assembly.GetTypes())
        {
            IEnumerable<MethodBase> methods = [.. type.GetMethods(AllDeclared), .. type.GetConstructors(AllDeclared)];

            foreach (MethodBase method in methods)
            {
                foreach (MethodInfo called in CalledMethods(method))
                {
                    if (!called.IsGenericMethod || !jsonMethods.Contains(called.GetGenericMethodDefinition()))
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

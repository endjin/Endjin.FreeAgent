// <copyright file="CacheConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;
using System.Reflection.Emit;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks, by reading the client's IL, that every resource class caches only through
/// <see cref="CacheGeneration"/>, that it caches under a generation captured before its request, and
/// that every write invalidates it.
/// </summary>
/// <remarks>
/// <para>
/// A resource class that read or wrote <see cref="IMemoryCache"/> directly could cache a value without a
/// generation (so no write would expire it) or serve a value whose generation has been invalidated.
/// </para>
/// <para>
/// A read must pass <see cref="CacheGeneration.Set{T}(string, T, CancellationToken, TimeSpan?, TimeSpan?)"/>
/// a token loaded from a local (or, in an async method, a state machine field) that was assigned the result
/// of <see cref="CacheGeneration.Capture"/>, and that assignment must come before the method's first request.
/// A token captured after the request, or any other token such as the caller's cancellation token, would
/// let a result fetched before a write be cached after it. The test finds the token argument by walking
/// back from the call over the arguments that follow it, using each instruction's stack effect.
/// </para>
/// <para>
/// A write is a call to a <see cref="ClientBase"/> method that sends a POST, PUT or DELETE, or to an action
/// helper, which may send a GET that changes state. Its task must reach
/// <see cref="CacheGeneration.InvalidateAfterAsync{T}(Task{T})"/> before it is awaited: after the send,
/// the IL must reach a call to that method before any <c>ConfigureAwait</c>, <c>GetAwaiter</c>,
/// <c>ret</c> or <c>throw</c>. So a ternary that picks one of two sends for one call, or a task stored in a
/// local and passed in later, is accepted. A send in a local function whose task the local function
/// returns or awaits is checked at the local function's call sites instead. A send in a lambda is not
/// followed, because a delegate can be called from anywhere; the resource classes have none.
/// </para>
/// </remarks>
[TestClass]
public class CacheConventionTests
{
    /// <summary>
    /// The number of resource classes that send writes. Update it when a class gains or loses its writes.
    /// </summary>
    private const int ExpectedWritingClassCount = 34;

    private static readonly Type[] BannedCacheTypes =
        [typeof(IMemoryCache), typeof(MemoryCache), typeof(CacheExtensions), typeof(ICacheEntry)];

    private static readonly string[] WriteSendNames =
    [
        "PostAsync", "PutAsync", "DeleteAsync", "PostJsonAsync", "PutJsonAsync", "SendAsync",
        nameof(ClientBase.SendActionAsync), nameof(ClientBase.SendActionJsonAsync),
    ];

    [TestMethod]
    public void ResourceClasses_DoNotUseTheMemoryCacheDirectly()
    {
        // Act
        List<string> failures = [.. ClientIl.ResourceTypes
            .SelectMany(ClientIl.MethodsIncludingNested)
            .SelectMany(m => ClientIl.Calls(m)
                .Where(c => BannedCacheTypes.Contains(c.DeclaringType) || c is ConstructorInfo { DeclaringType: var t } && t == typeof(CacheGeneration))
                .Select(c => $"{ClientIl.Describe(m)} calls {c.DeclaringType!.Name}.{c.Name}"))
            .Distinct()
            .Order()];

        // Assert
        failures.ShouldBeEmpty(
            $"Resource classes must cache through the CacheGeneration from ClientBase.GetCacheGeneration:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [TestMethod]
    public void ResourceClasses_HaveNoMemoryCacheField()
    {
        // Act
        List<string> fields = [.. ClientIl.ResourceTypes
            .SelectMany(t => t.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            .Where(f => typeof(IMemoryCache).IsAssignableFrom(f.FieldType))
            .Select(f => $"{f.DeclaringType!.Name}.{f.Name}")];

        // Assert
        fields.ShouldBeEmpty();
    }

    [TestMethod]
    public void ResourceClasses_UseTheirOwnCacheGeneration()
    {
        // Act: a class that asked for another class's generation would expire, and be expired by, the wrong writes.
        List<string> failures = [];
        foreach (Type type in ClientIl.ResourceTypes)
        {
            List<Type> requested = [.. ClientIl.MethodsIncludingNested(type)
                .SelectMany(ClientIl.Calls)
                .OfType<MethodInfo>()
                .Where(c => c.DeclaringType == typeof(ClientBase) && c.Name == nameof(ClientBase.GetCacheGeneration))
                .Select(c => c.IsGenericMethod ? c.GetGenericArguments()[0] : typeof(Type))];

            failures.AddRange(requested.Where(r => r != type).Select(r => $"{type.Name} asks for the generation of {r.Name}"));
            if (requested.Count == 0 && type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Any(f => f.FieldType == typeof(CacheGeneration)))
            {
                failures.Add($"{type.Name} has a CacheGeneration field but never asks for its generation");
            }
        }

        // Assert
        failures.ShouldBeEmpty();
    }

    [TestMethod]
    public void CachedReads_UseAGenerationCapturedBeforeTheRequest()
    {
        // Arrange
        List<string> failures = [];
        int setCalls = 0;

        // Act
        foreach (MethodBase method in ClientIl.ResourceTypes.SelectMany(ClientIl.MethodsIncludingNested))
        {
            List<ClientIl.Instruction> instructions = [.. ClientIl.Instructions(method)];
            Dictionary<string, int> captured = CaptureSlots(method, instructions);
            int firstSend = instructions.FindIndex(i => IsRequest(method, i));

            for (int index = 0; index < instructions.Count; index++)
            {
                if (Called(method, instructions[index]) is not MethodInfo { Name: nameof(CacheGeneration.Set) } set || set.DeclaringType != typeof(CacheGeneration))
                {
                    continue;
                }

                setCalls++;
                string? slot = TokenArgumentSlot(method, instructions, index, set.GetParameters().Length - 3);
                if (slot is null || !captured.TryGetValue(slot, out int capturedAt))
                {
                    failures.Add($"{ClientIl.Describe(method)}: Set is not given a token from CacheGeneration.Capture");
                }
                else if (firstSend >= 0 && capturedAt > firstSend)
                {
                    failures.Add($"{ClientIl.Describe(method)}: the generation is captured after the request");
                }
            }
        }

        // Assert
        failures.ShouldBeEmpty();
        setCalls.ShouldBeGreaterThan(80, "The test should have found the resource classes' cached reads.");
    }

    [TestMethod]
    public void Writes_InvalidateTheCacheGeneration()
    {
        // Arrange
        List<MethodBase> methods = [.. ClientIl.ResourceTypes.SelectMany(ClientIl.MethodsIncludingNested)];
        HashSet<MethodBase> localFunctionSends = [];
        List<string> failures;
        HashSet<Type> writingClasses;

        // Act: repeat until no more local functions turn out to return or await a send.
        int deferred;
        do
        {
            deferred = localFunctionSends.Count;
            failures = [];
            writingClasses = [];

            foreach (MethodBase method in methods)
            {
                List<ClientIl.Instruction> instructions = [.. ClientIl.Instructions(method)];
                for (int index = 0; index < instructions.Count; index++)
                {
                    if (Called(method, instructions[index]) is not MethodBase called || !(IsWriteSend(called) || localFunctionSends.Contains(called)))
                    {
                        continue;
                    }

                    writingClasses.Add(ClientIl.OuterType(method.DeclaringType!));
                    if (ReachesInvalidateAfter(method, instructions, index))
                    {
                        continue;
                    }

                    MethodBase owner = ClientIl.Owner(method);
                    if (ClientIl.IsLocalFunction(owner))
                    {
                        localFunctionSends.Add(owner);
                    }
                    else
                    {
                        failures.Add($"{ClientIl.Describe(method)}: {called.Name}");
                    }
                }
            }
        }
        while (localFunctionSends.Count != deferred);

        // Assert
        failures.Distinct().ShouldBeEmpty(
            $"These writes are not passed to CacheGeneration.InvalidateAfterAsync:{Environment.NewLine}{string.Join(Environment.NewLine, failures.Distinct().Order())}");
        writingClasses.Count.ShouldBe(
            ExpectedWritingClassCount,
            $"Classes that write:{Environment.NewLine}{string.Join(", ", writingClasses.Select(t => t.Name).Order())}");
    }

    [TestMethod]
    public void PublicWriteMethods_InvalidateTheCacheGeneration()
    {
        // Act: every public method that writes, directly or through helpers, reaches InvalidateAfterAsync.
        List<string> failures = [];
        foreach (Type type in ClientIl.ResourceTypes)
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                HashSet<MethodBase> reached = ClientIl.Reachable(method, typeof(ClientBase), typeof(CacheGeneration));
                List<MethodBase> calls = [.. reached.SelectMany(ClientIl.Calls)];
                if (calls.Any(IsWriteSend) && !calls.Any(IsInvalidateAfter))
                {
                    failures.Add($"{type.Name}.{method.Name}");
                }
            }
        }

        // Assert
        failures.ShouldBeEmpty();
    }

    private static bool IsWriteSend(MethodBase method) =>
        method.DeclaringType == typeof(ClientBase) && WriteSendNames.Contains(method.Name);

    private static bool IsInvalidateAfter(MethodBase method) =>
        method.DeclaringType == typeof(CacheGeneration) && method.Name == nameof(CacheGeneration.InvalidateAfterAsync);

    private static MethodBase? Called(MethodBase method, ClientIl.Instruction instruction) =>
        instruction.OpCode.OperandType == OperandType.InlineMethod ? ClientIl.ResolveMethod(method, instruction.Operand) : null;

    /// <summary>
    /// Gets whether an instruction sends a request: a <see cref="ClientBase"/> method that returns a task, or
    /// another resource method that does (which sends one in turn).
    /// </summary>
    private static bool IsRequest(MethodBase method, ClientIl.Instruction instruction) =>
        Called(method, instruction) is MethodInfo called
        && typeof(Task).IsAssignableFrom(called.ReturnType)
        && (called.DeclaringType == typeof(ClientBase) || ClientIl.ResourceTypes.Contains(called.DeclaringType));

    /// <summary>
    /// Gets the locals and fields assigned the result of <see cref="CacheGeneration.Capture"/>, with the index
    /// of the first such assignment.
    /// </summary>
    private static Dictionary<string, int> CaptureSlots(MethodBase method, List<ClientIl.Instruction> instructions)
    {
        Dictionary<string, int> slots = [];
        for (int index = 0; index + 1 < instructions.Count; index++)
        {
            if (Called(method, instructions[index]) is MethodInfo { Name: nameof(CacheGeneration.Capture) } capture
                && capture.DeclaringType == typeof(CacheGeneration)
                && ClientIl.Slot(method, instructions[index + 1], store: true) is string slot)
            {
                slots.TryAdd(slot, index);
            }
        }

        return slots;
    }

    /// <summary>
    /// Finds the instruction that pushed a call's token argument, given how many arguments follow it, and
    /// returns the local or field it loads.
    /// </summary>
    private static string? TokenArgumentSlot(MethodBase method, List<ClientIl.Instruction> instructions, int callIndex, int argumentsAfter)
    {
        int needed = argumentsAfter;
        for (int index = callIndex - 1; index >= 0; index--)
        {
            (int pops, int pushes) = ClientIl.StackEffect(method, instructions[index]);
            needed -= pushes;
            if (needed < 0)
            {
                return ClientIl.Slot(method, instructions[index], store: false);
            }

            needed += pops;
        }

        return null;
    }

    private static bool ReachesInvalidateAfter(MethodBase method, List<ClientIl.Instruction> instructions, int sendIndex)
    {
        for (int index = sendIndex + 1; index < instructions.Count; index++)
        {
            ClientIl.Instruction instruction = instructions[index];
            if (instruction.OpCode == OpCodes.Ret || instruction.OpCode == OpCodes.Throw)
            {
                return false;
            }

            if (Called(method, instruction) is MethodBase called)
            {
                if (IsInvalidateAfter(called))
                {
                    return true;
                }

                if (called.Name is "ConfigureAwait" or "GetAwaiter")
                {
                    return false;
                }
            }
        }

        return false;
    }
}

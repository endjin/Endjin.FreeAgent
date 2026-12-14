// <copyright file="CacheConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks, by reading the client's IL, that every resource class caches only through
/// <see cref="CacheGeneration"/>, that it caches under a generation captured before its request, and
/// that every write invalidates it.
/// </summary>
/// <remarks>
/// <para>
/// A resource class that read or wrote <see cref="IMemoryCache"/> directly could cache a value without a
/// generation (so no write would expire it) or serve a value whose generation has been invalidated. It
/// gets its generation from <see cref="ClientBase.GetCacheGeneration{TResource}(IMemoryCache)"/> with its
/// own type, which decides whether it shares the generation every write expires.
/// </para>
/// <para>
/// A read must pass <see cref="CacheGeneration.Set{T}(string, T, CancellationToken, TimeSpan?, TimeSpan?)"/>
/// a token that, followed back through every local, argument and state machine field it can have been
/// copied through (see <see cref="IlFlow"/>), can only have come from <see cref="CacheGeneration.Capture"/>
/// calls made before the method's first request. A token captured after the request, recaptured after
/// it, or replaced by another token such as the caller's cancellation token, would let a result fetched
/// before a write be cached after it. A captured token must not be kept in a field of the resource class:
/// two calls running at once would share it. Copies, named arguments in any order and conditional
/// arguments are followed. A <c>Set</c> in a lambda or local function is rejected even when it is
/// correct, because the token comes from a closure the check does not follow; call <c>Set</c> in the
/// method that captured the token.
/// </para>
/// <para>
/// A write is a call to a <see cref="ClientBase"/> method that sends a POST, PUT or DELETE, or to an action
/// helper, which may send a GET that changes state. The task each write returns must itself be passed to
/// <see cref="CacheGeneration.InvalidateAfterAsync{T}(Task{T})"/>, directly, through a local, or as one
/// arm of a conditional, and must not be awaited any other way. A local function that returns or awaits a
/// write's task is itself treated as a write, and checked at its call sites. A write in a lambda is
/// rejected, because a delegate can be called from anywhere; the resource classes have none.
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
                .Where(c => BannedCacheTypes.Contains(c.DeclaringType)
                    || (c.DeclaringType == typeof(CacheGeneration) && (c is ConstructorInfo || c.Name == nameof(CacheGeneration.For))))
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
        // Act: a class that asked for another class's generation could be treated as reference data, or not, wrongly.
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
            IlFlow flow = IlFlow.Of(method);
            int firstRequest = Enumerable.Range(0, flow.Instructions.Count).FirstOrDefault(i => IsRequest(flow.Called(i)), int.MaxValue);

            foreach ((string field, IlFlow.Value value) in flow.StoresIntoFields())
            {
                if (flow.Origins(value).Any(o => IsCapture(flow, o)))
                {
                    failures.Add($"{ClientIl.Describe(method)}: a captured generation is kept in {field}");
                }
            }

            for (int index = 0; index < flow.Instructions.Count; index++)
            {
                if (flow.Called(index) is not MethodInfo { Name: nameof(CacheGeneration.Set) } set || set.DeclaringType != typeof(CacheGeneration))
                {
                    continue;
                }

                setCalls++;
                IlFlow.Value? token = flow.Argument(index, 3);
                HashSet<string> origins = token is null ? ["unknown"] : flow.Origins(token);
                List<string> notCaptured = [.. origins.Where(o => !IsCapture(flow, o))];
                if (notCaptured.Count > 0)
                {
                    failures.Add($"{ClientIl.Describe(method)}: Set is given a token that may not come from CacheGeneration.Capture ({string.Join(", ", notCaptured)})");
                }
                else if (origins.Any(o => IlFlow.CallIndex(o) > firstRequest))
                {
                    failures.Add($"{ClientIl.Describe(method)}: the generation is captured after the request");
                }
            }
        }

        // Assert
        failures.Distinct().ShouldBeEmpty();
        setCalls.ShouldBeGreaterThan(80, "The test should have found the resource classes' cached reads.");
    }

    [TestMethod]
    public void Writes_InvalidateTheCacheGeneration()
    {
        // Arrange
        List<IlFlow> flows = [.. ClientIl.ResourceTypes.SelectMany(ClientIl.MethodsIncludingNested).Select(IlFlow.Of)];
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

            foreach (IlFlow flow in flows)
            {
                HashSet<string> invalidated = [];
                HashSet<string> awaited = [];
                for (int index = 0; index < flow.Instructions.Count; index++)
                {
                    if (flow.Called(index) is not MethodBase called)
                    {
                        continue;
                    }

                    if (IsInvalidateAfter(called) && flow.Argument(index, 1) is IlFlow.Value write)
                    {
                        invalidated.UnionWith(flow.Origins(write));
                    }
                    else if (called.Name is "ConfigureAwait" or "GetAwaiter" && flow.Argument(index, 0) is IlFlow.Value awaitedTask)
                    {
                        awaited.UnionWith(flow.Origins(awaitedTask));
                    }
                }

                for (int index = 0; index < flow.Instructions.Count; index++)
                {
                    if (flow.Called(index) is not MethodBase called || !(IsWriteSend(called) || localFunctionSends.Contains(called)))
                    {
                        continue;
                    }

                    writingClasses.Add(ClientIl.OuterType(flow.Method.DeclaringType!));
                    string send = $"call:{index}";
                    if (invalidated.Contains(send) && !awaited.Contains(send))
                    {
                        continue;
                    }

                    MethodBase owner = ClientIl.Owner(flow.Method);
                    if (ClientIl.IsLocalFunction(owner))
                    {
                        localFunctionSends.Add(owner);
                    }
                    else
                    {
                        string problem = invalidated.Contains(send) ? "is also awaited outside InvalidateAfterAsync" : "is not passed to InvalidateAfterAsync";
                        failures.Add($"{ClientIl.Describe(flow.Method)}: {called.Name} {problem}");
                    }
                }
            }
        }
        while (localFunctionSends.Count != deferred);

        // Assert
        failures.Distinct().ShouldBeEmpty(
            $"These writes do not invalidate the cache generation:{Environment.NewLine}{string.Join(Environment.NewLine, failures.Distinct().Order())}");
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

    private static bool IsCapture(IlFlow flow, string origin) =>
        IlFlow.CallIndex(origin) is int index and >= 0
        && flow.Called(index) is MethodInfo { Name: nameof(CacheGeneration.Capture) } capture
        && capture.DeclaringType == typeof(CacheGeneration);

    /// <summary>
    /// Gets whether a call sends a request: a <see cref="ClientBase"/> method that returns a task, or
    /// another resource method that does (which sends one in turn).
    /// </summary>
    private static bool IsRequest(MethodBase? called) =>
        called is MethodInfo method
        && typeof(Task).IsAssignableFrom(method.ReturnType)
        && (method.DeclaringType == typeof(ClientBase) || ClientIl.ResourceTypes.Contains(method.DeclaringType));
}

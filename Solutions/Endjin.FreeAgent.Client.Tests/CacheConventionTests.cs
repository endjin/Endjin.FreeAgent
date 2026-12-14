// <copyright file="CacheConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks, by reading the client's IL, that every resource class caches only through
/// <see cref="CacheGeneration"/>, and that every write invalidates it.
/// </summary>
/// <remarks>
/// <para>
/// A resource class that read or wrote <see cref="IMemoryCache"/> directly could cache a value without a
/// generation (so no write would expire it) or serve a value whose generation has been invalidated.
/// </para>
/// <para>
/// A write is a call to a <see cref="ClientBase"/> method that sends a POST, PUT or DELETE, or to an action
/// helper, which may send a GET that changes state. Each one must be passed straight to
/// <see cref="CacheGeneration.InvalidateAfterAsync{T}(Task{T})"/>: in the IL, the next call after the
/// send is that method. This holds in every method, so a write in a private helper is checked too.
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
    public void Writes_InvalidateTheCacheGeneration()
    {
        // Arrange
        List<string> failures = [];
        HashSet<Type> writingClasses = [];

        // Act
        foreach (MethodBase method in ClientIl.ResourceTypes.SelectMany(ClientIl.MethodsIncludingNested))
        {
            List<MethodBase> calls = [.. ClientIl.Calls(method)];
            for (int i = 0; i < calls.Count; i++)
            {
                if (!IsWriteSend(calls[i]))
                {
                    continue;
                }

                writingClasses.Add(ClientIl.OuterType(method.DeclaringType!));
                if (i + 1 >= calls.Count || !IsInvalidateAfter(calls[i + 1]))
                {
                    failures.Add($"{ClientIl.Describe(method)}: {calls[i].Name}");
                }
            }
        }

        // Assert
        failures.ShouldBeEmpty(
            $"These writes are not passed to CacheGeneration.InvalidateAfterAsync:{Environment.NewLine}{string.Join(Environment.NewLine, failures.Order())}");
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
}

// <copyright file="ResourceConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;
using System.Threading;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks, by reflection, that every asynchronous public method on every resource class accepts a
/// <see cref="CancellationToken"/> as its last parameter.
/// </summary>
[TestClass]
public class ResourceConventionTests
{
    /// <summary>
    /// The number of resource classes exposed as properties of <see cref="FreeAgentClient"/>.
    /// </summary>
    private const int ExpectedExposedResourceCount = 48;

    /// <summary>
    /// The number of public resource classes in the client assembly, including those that callers
    /// construct directly rather than reach through a <see cref="FreeAgentClient"/> property.
    /// </summary>
    private const int ExpectedResourceTypeCount = 52;

    /// <summary>
    /// Methods allowed to omit a trailing <see cref="CancellationToken"/>, as "Type.Method(ParameterTypes)".
    /// </summary>
    /// <remarks>
    /// <c>Contacts.GetAllAsync()</c> coexists with <c>GetAllAsync(string, string?, ..., CancellationToken)</c>,
    /// whose parameters are all optional. Adding a token to the parameterless overload would make
    /// <c>GetAllAsync()</c> ambiguous, so it stays as it is.
    /// </remarks>
    private static readonly HashSet<string> AllowList =
    [
        "Contacts.GetAllAsync()",
    ];

    [TestMethod]
    public void ExposedResources_AsyncMethods_TakeCancellationTokenLast()
    {
        // Arrange
        List<Type> resourceTypes = [.. typeof(FreeAgentClient)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.PropertyType)
            .Where(IsResourceType)
            .Distinct()
            .OrderBy(t => t.Name)];

        // Act
        List<string> failures = FindViolations(resourceTypes);

        // Assert
        resourceTypes.Count.ShouldBe(
            ExpectedExposedResourceCount,
            $"Resource types found: {string.Join(", ", resourceTypes.Select(t => t.Name))}");
        failures.ShouldBeEmpty(
            $"These methods do not take a CancellationToken as their last parameter:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [TestMethod]
    public void AllResourceTypes_AsyncMethods_TakeCancellationTokenLast()
    {
        // Arrange
        List<Type> resourceTypes = [.. typeof(FreeAgentClient).Assembly
            .GetExportedTypes()
            .Where(IsResourceType)
            .OrderBy(t => t.Name)];

        // Act
        List<string> failures = FindViolations(resourceTypes);

        // Assert
        resourceTypes.Count.ShouldBe(
            ExpectedResourceTypeCount,
            $"Resource types found: {string.Join(", ", resourceTypes.Select(t => t.Name))}");
        failures.ShouldBeEmpty(
            $"These methods do not take a CancellationToken as their last parameter:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [TestMethod]
    public void AllowList_EveryEntry_NamesAnExistingMethod()
    {
        // Arrange
        HashSet<string> signatures = [.. typeof(FreeAgentClient).Assembly
            .GetExportedTypes()
            .Where(IsResourceType)
            .SelectMany(GetAsyncMethods)
            .Select(Describe)];

        // Act
        List<string> stale = [.. AllowList.Where(entry => !signatures.Contains(entry))];

        // Assert
        stale.ShouldBeEmpty($"Allow-list entries that match no method: {string.Join(", ", stale)}");
    }

    /// <summary>
    /// A resource type is a public, non-abstract class in the client namespace with a public
    /// constructor whose first parameter is a <see cref="FreeAgentClient"/>.
    /// </summary>
    private static bool IsResourceType(Type type) =>
        type.IsClass
        && !type.IsAbstract
        && type.IsPublic
        && type.Namespace == typeof(FreeAgentClient).Namespace
        && type.GetConstructors().Any(c =>
        {
            ParameterInfo[] parameters = c.GetParameters();
            return parameters.Length > 0 && parameters[0].ParameterType == typeof(FreeAgentClient);
        });

    private static List<string> FindViolations(IEnumerable<Type> resourceTypes) =>
        [.. resourceTypes
            .SelectMany(GetAsyncMethods)
            .Where(m => !HasTrailingCancellationToken(m))
            .Select(Describe)
            .Where(signature => !AllowList.Contains(signature))
            .Order()];

    private static IEnumerable<MethodInfo> GetAsyncMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && IsAsyncReturnType(m.ReturnType));

    private static bool IsAsyncReturnType(Type returnType)
    {
        if (returnType == typeof(Task) || returnType == typeof(ValueTask))
        {
            return true;
        }

        if (!returnType.IsGenericType)
        {
            return false;
        }

        Type definition = returnType.GetGenericTypeDefinition();
        return definition == typeof(Task<>)
            || definition == typeof(ValueTask<>)
            || definition == typeof(IAsyncEnumerable<>);
    }

    private static bool HasTrailingCancellationToken(MethodInfo method)
    {
        ParameterInfo[] parameters = method.GetParameters();
        return parameters.Length > 0 && parameters[^1].ParameterType == typeof(CancellationToken);
    }

    private static string Describe(MethodInfo method) =>
        $"{method.DeclaringType!.Name}.{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})";
}

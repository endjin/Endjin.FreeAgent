// <copyright file="NullResultCachingTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections;
using System.Net;
using System.Reflection;
using System.Text;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that every GetById-style method throws when the response body has no record, and does not cache
/// that missing record: the next call sends a new request.
/// </summary>
[TestClass]
public class NullResultCachingTests
{
    /// <summary>
    /// Methods that match the filter but are not GetById-style, each with the reason.
    /// </summary>
    private static readonly Dictionary<string, string> NotGetById = new(StringComparer.Ordinal)
    {
        ["Contacts.GetByOrganisationNameAsync"] = "Searches the cached contact list. An empty list is a valid, cacheable result.",
        ["Projects.GetByNameAsync"] = "Searches the cached project list. An empty list is a valid, cacheable result.",
    };

    /// <summary>
    /// Gets the names of the GetById-style methods: each public instance <c>Get…Async</c> method of a resource
    /// class that returns a single record and takes one or more string ids (and optionally a
    /// <see cref="CancellationToken"/>).
    /// </summary>
    public static IEnumerable<object[]> GetByIdMethodNames => GetByIdMethods().Select(method => new object[] { Name(method) });

    [TestMethod]
    public void GetByIdMethods_FindsTheKnownMethods()
    {
        // Guards the filter the data-driven test relies on.
        List<string> names = [.. GetByIdMethods().Select(Name)];

        names.Count.ShouldBeGreaterThan(28);
        names.ShouldContain("Contacts.GetByIdAsync");
        names.ShouldContain("Bills.GetByIdAsync");
        names.ShouldNotContain("Invoices.GetPdfAsync");
        NotGetById.Keys.ShouldAllBe(name => AllCandidates().Any(m => Name(m) == name), "Remove an exclusion once its method has gone.");
    }

    [TestMethod]
    [DynamicData(nameof(GetByIdMethodNames))]
    public async Task GetByIdMethod_ResponseIsEmptyObject_ThrowsAndNextCallSendsANewRequest(string methodName)
    {
        // Arrange
        MethodInfo method = GetByIdMethods().Single(m => Name(m) == methodName);
        using MemoryCache cache = new(new MemoryCacheOptions());
        using TestHttpMessageHandler handler = new();
        using HttpClient httpClient = new(handler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(httpClient);
        FreeAgentClient client = new(new FreeAgentOptionsBuilder().Build(), cache, httpClientFactory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(client, httpClientFactory).ConfigureAwait(false);
        handler.Response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };

        object resource = Activator.CreateInstance(method.DeclaringType!, client, cache)!;
        object?[] arguments = [.. method.GetParameters().Select(p => p.ParameterType == typeof(CancellationToken) ? (object)CancellationToken.None : "1")];

        // Act
        Exception? first = await ExceptionFrom(() => (Task)method.Invoke(resource, arguments)!).ConfigureAwait(false);
        Exception? second = await ExceptionFrom(() => (Task)method.Invoke(resource, arguments)!).ConfigureAwait(false);

        // Assert
        first.ShouldNotBeNull($"{methodName} should throw for a response with no record.");
        second.ShouldNotBeNull();
        second.GetType().ShouldBe(first.GetType());
        handler.CallCount.ShouldBe(2, $"{methodName} should not serve the missing record from the cache.");
    }

    private static IEnumerable<MethodInfo> GetByIdMethods() => AllCandidates().Where(method => !NotGetById.ContainsKey(Name(method)));

    private static IEnumerable<MethodInfo> AllCandidates() => ClientIl.ResourceTypes
        .Where(type => type.GetConstructor([typeof(FreeAgentClient), typeof(IMemoryCache)]) is not null)
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Where(method => method.Name.StartsWith("Get", StringComparison.Ordinal)
            && method.ReturnType is { IsGenericType: true } returnType
            && returnType.GetGenericTypeDefinition() == typeof(Task<>)
            && returnType.GetGenericArguments()[0] is Type result
            && result != typeof(string)
            && !typeof(IEnumerable).IsAssignableFrom(result)
            && method.GetParameters() is { Length: > 0 } parameters
            && parameters.Any(p => p.ParameterType == typeof(string))
            && parameters.All(p => p.ParameterType == typeof(string) || p.ParameterType == typeof(CancellationToken)))
        .OrderBy(Name, StringComparer.Ordinal);

    private static string Name(MethodInfo method) => $"{method.DeclaringType!.Name}.{method.Name}";

    private static async Task<Exception?> ExceptionFrom(Func<Task> call)
    {
        try
        {
            await call().ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}

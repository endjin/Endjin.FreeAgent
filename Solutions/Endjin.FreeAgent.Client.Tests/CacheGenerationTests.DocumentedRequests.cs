// <copyright file="CacheGenerationTests.DocumentedRequests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>


using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;

using NodaTime;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that every request the client can send is in the FreeAgent documentation.
/// </summary>
/// <remarks>
/// Earlier versions had resource classes for endpoints that do not exist in the documentation. Their tests passed,
/// because the tests answered whatever address the class used.
/// </remarks>
public partial class CacheGenerationTests
{
    /// <summary>
    /// Gets the requests whose address is a mistake in the documentation, and the address that is documented.
    /// </summary>
    private static Dictionary<string, string> DocumentationMistakes { get; } = new(StringComparer.Ordinal)
    {
        ["DELETE /v2/bank_transactions/1"] = "DELETE /v2/bank_transaction/:id",
        ["DELETE /v2/price_list_items/1"] = "DELETE /v2/price_list_item/:id",
        ["DELETE /v2/tasks/1"] = "DELETE /v2/users/:id",
    };

    private static readonly MethodInfo EnumerateMethod = typeof(CacheGenerationTests).GetMethod(nameof(EnumerateAsync), BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly Lazy<(string Method, string[] Path, string Page)[]> DocumentedRequests = new(ReadDocumentedRequests);

    /// <summary>
    /// Gets every public method of every resource class that sends requests.
    /// </summary>
    public static IEnumerable<object[]> EveryMethodCase => EveryMethod().Select(m => new object[] { Signature(m) });

    [TestMethod]
    [DynamicData(nameof(EveryMethodCase))]
    public async Task EveryMethod_SendsOnlyDocumentedRequests(string signature)
    {
        // Arrange
        MethodInfo method = EveryMethod().Single(m => Signature(m) == signature);
        List<(string Method, Uri Uri)> requests = [];
        this.handler.Responder = request =>
        {
            requests.Add((request.Method.Method, request.RequestUri!));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") });
        };

        // Act: the empty response makes some methods throw after the request, which does not matter here.
        await Catch(this.CallAsync(method, withOptional: false));
        int withDefaults = requests.Count;
        Exception? failure = await Catch(this.CallAsync(method, withOptional: true));

        // Assert
        withDefaults.ShouldBeGreaterThan(0, $"{signature} sent no request.");
        requests.Count.ShouldBeGreaterThan(withDefaults, $"{signature} sent no request with its optional arguments: {failure?.Message}");
        requests.Select(Undocumented).Where(problem => problem is not null).Distinct().ShouldBeEmpty();
    }

    private Task CallAsync(MethodInfo method, bool withOptional)
    {
        if (EveryWriteOverrides.TryGetValue(Signature(method), out Func<FreeAgentClient, Task>? call))
        {
            return call(this.freeAgentClient);
        }

        // An empty cache for each call, so that the second one also sends its request.
        object resource = Resource(this.freeAgentClient, this.cache, method.DeclaringType!);
        this.cache.Compact(1);
        try
        {
            object result = method.Invoke(resource, [.. method.GetParameters().Select(p => Argument(p, withOptional))])!;
            return result as Task ?? (Task)EnumerateMethod.MakeGenericMethod(method.ReturnType.GetGenericArguments()).Invoke(null, [result])!;
        }
        catch (TargetInvocationException ex)
        {
            return Task.FromException(ex.InnerException!);
        }
    }

    /// <summary>
    /// Reads a stream to its end, because a method that returns one sends no request until it is enumerated.
    /// </summary>
    private static async Task EnumerateAsync<T>(IAsyncEnumerable<T> items)
    {
        await foreach (T item in items)
        {
        }
    }

    private static object? Argument(ParameterInfo parameter, bool withOptional) =>
        parameter.HasDefaultValue && !withOptional ? EveryWriteArgument(parameter)
        : parameter.Name switch
        {
            "page" => 1,
            "period" when parameter.ParameterType == typeof(int) => 1,

            // The lists that filter by a contact or a project accept only one of them. Other methods filter by project.
            "project" when parameter.Member.Name is "GetPageAsync" or "GetAllAsyncEnumerable" && ((MethodInfo)parameter.Member).GetParameters().Any(p => p.Name == "contact") => null,
            "range" => new DateInterval(new LocalDate(2024, 3, 1), new LocalDate(2024, 3, 31)),
            "perPage" => 100,
            "status" => "draft",
            "projectUrl" when parameter.ParameterType == typeof(string) => "https://api.freeagent.com/v2/projects/1",
            "updated" => EveryWriteArgument(parameter),
            _ => EveryWriteValue(parameter.ParameterType),
        };

    private static IEnumerable<MethodInfo> EveryMethod() => ClientIl.ResourceTypes
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Where(m => typeof(Task).IsAssignableFrom(m.ReturnType)
            || (m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>)))
        .OrderBy(Signature, StringComparer.Ordinal);

    private static string? Undocumented((string Method, Uri Uri) request)
    {
        string address = $"{request.Method} {request.Uri.AbsolutePath}";
        if (DocumentationMistakes.ContainsKey(address))
        {
            return null;
        }

        // A placeholder such as :id matches only a number or a date, so that a wrong word in its place is found.
        string[] path = request.Uri.AbsolutePath.Trim('/').Split('/');
        string[] pages = [.. DocumentedRequests.Value
            .Where(d => d.Method == request.Method && d.Path.Length == path.Length && d.Path.Zip(path).All(s => s.First == s.Second || (s.First == "*" && Regex.IsMatch(s.Second, @"^\d[\d-]*$"))))
            .Select(d => d.Page)
            .Distinct()];
        if (pages.Length == 0)
        {
            return address;
        }

        string[] unknown = [.. request.Uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(q => Uri.UnescapeDataString(q.Split('=')[0]))
            .Where(name => name is not ("page" or "per_page") && !pages.Any(page => Regex.IsMatch(page, $@"[?&]{Regex.Escape(name)}=|`{Regex.Escape(name)}`")))];
        return unknown.Length == 0 ? null : $"{address}: {string.Join(", ", unknown)}";
    }

    private static (string Method, string[] Path, string Page)[] ReadDocumentedRequests() =>
    [
        .. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "docs"), "*.md")
            .Select(File.ReadAllText)
            .SelectMany(page => Regex.Matches(page, @"\b(GET|POST|PUT|DELETE)\s+https://api\.freeagent\.com/([^\s?]+)")
                .Select(m => (m.Groups[1].Value, m.Groups[2].Value.Trim('/').Split('/').Select(s => Regex.IsMatch(s, @"^(:.*|\d[\d-]*)$") ? "*" : s).ToArray(), page))),
    ];
}

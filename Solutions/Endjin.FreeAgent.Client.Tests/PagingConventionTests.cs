// <copyright file="PagingConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that every resource method that returns a collection follows FreeAgent's pagination.
/// </summary>
/// <remarks>
/// <para>
/// FreeAgent returns every multi-item response in pages of 25 and links the next page with a
/// <c>Link: &lt;...&gt;; rel="next"</c> header. A method that sends a single
/// <see cref="ClientBase"/> <c>GetAsync</c> and reads the body returns only the first page.
/// </para>
/// <para>
/// The IL test looks at each public instance method of each resource class whose result is a
/// <see cref="Task{TResult}"/> of a collection (not <see cref="string"/> and not a byte array). The
/// method's own body, which includes its async state machine, its lambdas and local functions, and the
/// non-public methods of its class that it calls, must not call <c>ClientBase.GetAsync</c>. Other
/// public methods it calls are checked on their own. <see cref="ClientBase"/> itself is not followed,
/// because <see cref="ClientBase.ExecuteRequestAndFollowLinksAsync{T}"/> calls <c>GetAsync</c> once
/// for each page.
/// </para>
/// </remarks>
[TestClass]
public class PagingConventionTests
{
    /// <summary>
    /// Methods that may call <c>ClientBase.GetAsync</c> directly, each with the reason. Each entry is
    /// "Type.Method". The target is an empty list.
    /// </summary>
    private static readonly Dictionary<string, string> AllowList = new(StringComparer.Ordinal)
    {
        ["Invoices.GetTimelineAsync"] = "TEMPORARY: fixed in another shard of the paging sweep. Integration removes this entry.",
    };

    private static readonly MethodInfo ClientBaseGetAsync = typeof(ClientBase).GetMethod(
        "GetAsync",
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
        [typeof(Uri), typeof(CancellationToken)])!;

    /// <summary>
    /// Gets the names of the list methods that the behaviour test runs.
    /// </summary>
    public static IEnumerable<object[]> PagedMethodNames => PagedMethods.Keys.Select(name => new object[] { name });

    private static Dictionary<string, PagedMethod> PagedMethods { get; } = new PagedMethod[]
    {
        new("CapitalAssets.GetAllAsync", "capital_assets", Described, true, (c, m) => Items(new CapitalAssets(c, m).GetAllAsync())),
        new("CapitalAssetTypes.GetAllAsync", "capital_asset_types", Named, true, (c, m) => Items(new CapitalAssetTypes(c, m).GetAllAsync())),
        new("HirePurchases.GetAllAsync", "hire_purchases", Described, true, (c, m) => Items(new HirePurchases(c, m).GetAllAsync())),
        new("Mileages.GetAllAsync", "mileages", Described, true, (c, m) => Items(new Mileages(c, m).GetAllAsync())),
        new("PriceListItems.GetAllAsync", "price_list_items", Described, true, (c, m) => Items(new PriceListItems(c, m).GetAllAsync())),
        new("RecurringInvoices.GetAllAsync", "recurring_invoices", marker => $$"""{"contact_name":"{{marker}}"}""", true, (c, m) => Items(new RecurringInvoices(c, m).GetAllAsync())),
        new("RecurringInvoices.GetAllByContactAsync", "recurring_invoices", marker => $$"""{"contact_name":"{{marker}}"}""", true, (c, m) => Items(new RecurringInvoices(c, m).GetAllByContactAsync(new Uri("https://api.freeagent.com/v2/contacts/1")))),
        new("StockItems.GetAllAsync", "stock_items", StockItem, true, (c, m) => Items(new StockItems(c, m).GetAllAsync())),
        new("Webhooks.GetAllAsync", "webhooks", marker => $$"""{"url":"https://api.freeagent.com/v2/webhooks/{{marker}}"}""", true, (c, m) => Items(new Webhooks(c, m).GetAllAsync())),
        new("SalesTaxPeriods.GetAllAsync", "sales_tax_periods", marker => $$"""{"sales_tax_name":"{{marker}}"}""", false, (c, m) => Items(new SalesTaxPeriods(c, m).GetAllAsync())),
        new("CorporationTaxReturns.GetAllAsync", "corporation_tax_returns", FiledReturn, true, (c, m) => Items(new CorporationTaxReturns(c, m).GetAllAsync())),
        new("FinalAccountsReports.GetAllAsync", "final_accounts_reports", FiledReturn, true, (c, m) => Items(new FinalAccountsReports(c, m).GetAllAsync())),
        new("SelfAssessmentReturns.GetAllAsync", "self_assessment_returns", SelfAssessmentReturn, true, (c, m) => Items(new SelfAssessmentReturns(c, m).GetAllAsync("1"))),
        new("PayrollProfiles.GetAllAsync", "profiles", marker => $$"""{"title":"{{marker}}"}""", true, (c, m) => Items(new PayrollProfiles(c, m).GetAllAsync(2026))),
        new("PayrollProfiles.GetByUserAsync", "profiles", marker => $$"""{"title":"{{marker}}"}""", false, (c, m) => Items(new PayrollProfiles(c, m).GetByUserAsync(2026, new Uri("https://api.freeagent.com/v2/users/1")))),
        new("DepreciationProfiles.GetAllAsync", "depreciation_profiles", Named, true, (c, m) => Items(new DepreciationProfiles(c, m).GetAllAsync())),
        new("Company.GetBusinessCategoriesAsync", "business_categories", marker => $"\"{marker}\"", true, (c, m) => Items(new Company(c, m).GetBusinessCategoriesAsync())),
        new("Company.GetTaxTimelineAsync", "timeline_items", Described, false, (c, m) => Items(new Company(c, m).GetTaxTimelineAsync())),
        new("EmailAddresses.GetAllAsync", "email_addresses", marker => $"\"{marker}@example.com\"", true, (c, m) => Items(new EmailAddresses(c, m).GetAllAsync())),
        new("SalesTaxRates.GetAllAsync", "sales_tax_rates", Described, true, (c, m) => Items(new SalesTaxRates(c, m).GetAllAsync())),
        new("CisBands.GetAvailableBandsAsync", "available_bands", Named, true, (c, m) => Items(new CisBands(c, m).GetAvailableBandsAsync())),
        new("EcMossSalesTaxRates.GetAsync", "sales_tax_rates", marker => $$"""{"percentage":20,"band":"{{marker}}"}""", true, (c, m) => Items(new EcMossSalesTaxRates(c, m).GetAsync("FR", new DateOnly(2024, 1, 1)))),
        new("TrialBalances.GetSummaryAsync", "trial_balance_summary", TrialBalanceEntry, true, (c, m) => Items(new TrialBalances(c, m).GetSummaryAsync())),
        new("TrialBalances.GetOpeningBalancesAsync", "trial_balance_summary", TrialBalanceEntry, true, (c, m) => Items(new TrialBalances(c, m).GetOpeningBalancesAsync())),
    }.ToDictionary(method => method.Name, StringComparer.Ordinal);

    [TestMethod]
    public void CollectionMethods_DoNotCallGetAsyncDirectly()
    {
        // Act
        List<string> violations = [.. CollectionMethods()
            .Where(method => CallsGetAsync(method))
            .Select(Name)
            .Where(name => !AllowList.ContainsKey(name))
            .Order()];

        // Assert
        violations.ShouldBeEmpty(
            $"These methods return a collection but read a single page with ClientBase.GetAsync; use ExecuteRequestAndFollowLinksAsync instead:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [TestMethod]
    public void AllowList_EveryEntryIsAnExistingCollectionMethod()
    {
        // Arrange
        HashSet<string> names = [.. CollectionMethods().Select(Name)];

        // Act
        List<string> missing = [.. AllowList.Keys.Where(name => !names.Contains(name)).Order()];

        // Assert
        missing.ShouldBeEmpty($"These allow-list entries do not name a public collection method of a resource class:{Environment.NewLine}{string.Join(Environment.NewLine, missing)}");
        AllowList.Values.ShouldAllBe(reason => !string.IsNullOrWhiteSpace(reason));
    }

    [TestMethod]
    public void CollectionMethods_FindsTheKnownListMethods()
    {
        // Arrange: guards the filter the convention test relies on.
        HashSet<string> names = [.. CollectionMethods().Select(Name)];

        // Assert
        names.ShouldContain("Expenses.GetAllAsync");
        names.ShouldContain("Company.GetBusinessCategoriesAsync");
        names.ShouldNotContain("Invoices.GetPdfAsync");
        names.ShouldNotContain("Company.GetAsync");
        PagedMethods.Keys.ShouldAllBe(name => names.Contains(name));
    }

    [TestMethod]
    [DynamicData(nameof(PagedMethodNames))]
    public async Task ListMethod_ResponseHasNextLink_ReturnsItemsFromEveryPage(string methodName)
    {
        // Arrange
        PagedMethod method = PagedMethods[methodName];
        using MemoryCache cache = new(new MemoryCacheOptions());
        using TestHttpMessageHandler handler = new();
        using HttpClient httpClient = new(handler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(httpClient);
        FreeAgentClient client = new(new FreeAgentOptionsBuilder().Build(), cache, httpClientFactory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(client, httpClientFactory);

        HttpResponseMessage firstPage = Page(method, "Page1");
        firstPage.Headers.Add("Link", "<https://api.freeagent.com/v2/paged?page=2>; rel=\"next\"");
        handler.Response = firstPage;
        handler.SetupResponse("v2/paged?page=2", Page(method, "Page2"));

        // Act
        List<object> first = [.. await method.Invoke(client, cache)];
        int requestsAfterFirstCall = handler.CallCount;
        List<object> second = method.Cached ? [.. await method.Invoke(client, cache)] : first;

        // Assert
        first.Select(Json).ShouldSatisfyAllConditions(
            items => items.Count().ShouldBe(2),
            items => items.First().ShouldContain("Page1"),
            items => items.Last().ShouldContain("Page2"));
        second.Select(Json).ShouldBe(first.Select(Json));
        requestsAfterFirstCall.ShouldBe(2);
        handler.CallCount.ShouldBe(2);
        handler.GetRequest(1)!.RequestUri!.PathAndQuery.ShouldBe("/v2/paged?page=2");
    }

    private static IEnumerable<MethodInfo> CollectionMethods() => ClientIl.ResourceTypes
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Where(method => method.ReturnType is { IsGenericType: true } returnType
            && returnType.GetGenericTypeDefinition() == typeof(Task<>)
            && returnType.GetGenericArguments()[0] is Type result
            && result != typeof(string)
            && result != typeof(byte[])
            && typeof(IEnumerable).IsAssignableFrom(result));

    private static string Name(MethodInfo method) => $"{method.DeclaringType!.Name}.{method.Name}";

    /// <summary>
    /// Gets whether a method's own body calls <c>ClientBase.GetAsync</c>. The body is the method, its
    /// async state machine, and every method of its own class it calls or makes a delegate to, except
    /// the class's public methods, which the test checks separately.
    /// </summary>
    private static bool CallsGetAsync(MethodInfo root)
    {
        Type owner = root.DeclaringType!;
        HashSet<MethodBase> reached = [];
        Queue<MethodBase> queue = new([root]);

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

            foreach (MethodBase called in ClientIl.Calls(method))
            {
                MethodBase definition = called is MethodInfo { IsGenericMethod: true } generic ? generic.GetGenericMethodDefinition() : called;

                if (definition == ClientBaseGetAsync)
                {
                    return true;
                }

                bool isOwnPublicMethod = definition.DeclaringType == owner && definition.IsPublic;
                if (definition.DeclaringType is Type declaring && ClientIl.OuterType(declaring) == owner && !isOwnPublicMethod)
                {
                    queue.Enqueue(definition);
                }
            }
        }

        return false;
    }

    private static async Task<IEnumerable<object>> Items<T>(Task<IEnumerable<T>> task) => (await task.ConfigureAwait(false)).Cast<object>();

    private static async Task<IEnumerable<object>> Items<T>(Task<List<T>> task) => (await task.ConfigureAwait(false)).Cast<object>();

    private static string Json(object item) => JsonSerializer.Serialize(item, item.GetType(), SharedJsonOptions.Instance);

    private static HttpResponseMessage Page(PagedMethod method, string marker) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($$"""{"{{method.Property}}":[{{method.Item(marker)}}]}""", Encoding.UTF8, "application/json"),
    };

    private static string Described(string marker) => $$"""{"description":"{{marker}}"}""";

    private static string Named(string marker) => $$"""{"name":"{{marker}}"}""";

    private static string StockItem(string marker) =>
        $$"""{"url":"https://api.freeagent.com/v2/stock_items/1","description":"{{marker}}","opening_quantity":"0","opening_balance":"0","cost_of_sale_category":"https://api.freeagent.com/v2/categories/1","stock_on_hand":"0","created_at":"2024-01-01T00:00:00Z","updated_at":"2024-01-01T00:00:00Z"}""";

    private static string FiledReturn(string marker) =>
        $$"""{"url":"https://api.freeagent.com/v2/returns/{{marker}}","period_starts_on":"2023-01-01","period_ends_on":"2023-12-31","filing_due_on":"2024-12-31","filing_status":"unfiled"}""";

    private static string SelfAssessmentReturn(string marker) =>
        $$"""{"url":"https://api.freeagent.com/v2/users/1/self_assessment_returns/{{marker}}","period_starts_on":"2023-04-06","period_ends_on":"2024-04-05","payments":[],"filing_due_on":"2025-01-31","filing_status":"unfiled"}""";

    private static string TrialBalanceEntry(string marker) =>
        $$"""{"category":"https://api.freeagent.com/v2/categories/1","nominal_code":"001","display_nominal_code":"001","name":"{{marker}}","total":0}""";

    private sealed record PagedMethod(
        string Name,
        string Property,
        Func<string, string> Item,
        bool Cached,
        Func<FreeAgentClient, IMemoryCache, Task<IEnumerable<object>>> Invoke);
}

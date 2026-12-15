// <copyright file="ResourceEscapingTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Specialized;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that caller-supplied strings are escaped before they are put into a request URI, so that
/// a value cannot add query parameters, start a fragment, or leave its path segment.
/// </summary>
[TestClass]
public class ResourceEscapingTests
{
    /// <summary>
    /// A query value that, if not escaped, would add a <c>per_page</c> parameter and a fragment. It also
    /// carries a space, a percent sign, an equals sign and a plus sign.
    /// </summary>
    private const string HostileQueryValue = "all&per_page=1#x =%+";

    private MemoryCache cache = null!;
    private HttpClient httpClient = null!;
    private TestHttpMessageHandler messageHandler = null!;
    private FreeAgentClient freeAgentClient = null!;

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.messageHandler = new TestHttpMessageHandler
        {
            Response = Json("{}"),
        };
        this.httpClient = new HttpClient(this.messageHandler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);

        this.freeAgentClient = new FreeAgentClient(
            new FreeAgentOptionsBuilder().Build(),
            this.cache,
            httpClientFactory,
            Substitute.For<ILoggerFactory>());

        await TestHelper.SetupForTestingAsync(this.freeAgentClient, httpClientFactory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.cache?.Dispose();
        this.httpClient?.Dispose();
        this.messageHandler?.Dispose();
    }

    [TestMethod]
    public async Task ContactsGetAllAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.Contacts.GetAllAsync(view: HostileQueryValue);

        this.ShouldHaveOnlyListQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task ContactsGetAllAsync_SortWithReservedCharacters_SendsOneEscapedSortParameter()
    {
        await this.freeAgentClient.Contacts.GetAllAsync(view: "all", sort: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("sort", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("per_page", "100");
    }

    [TestMethod]
    public async Task ContactsGetAllAsync_DescendingSort_ReachesTheWireUnchanged()
    {
        await this.freeAgentClient.Contacts.GetAllAsync(view: "all", sort: "-updated_at");

        this.messageHandler.LastRequest!.RequestUri!.Query.ShouldBe("?view=all&sort=-updated_at&per_page=100");
    }

    [TestMethod]
    public async Task TasksGetAllAsync_ViewAndSortWithReservedCharacters_SendsOneEscapedParameterEach()
    {
        await this.freeAgentClient.Tasks.GetAllAsync(view: HostileQueryValue, sort: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("view", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("sort", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("per_page", "100");
    }

    [TestMethod]
    public async Task TasksGetAllAsync_DescendingSort_ReachesTheWireUnchanged()
    {
        await this.freeAgentClient.Tasks.GetAllAsync(sort: "-updated_at");

        this.messageHandler.LastRequest!.RequestUri!.Query.ShouldBe("?sort=-updated_at&per_page=100");
    }

    [TestMethod]
    public async Task TasksGetAllByProjectUrlAsync_ProjectUrlWithQuerySeparators_SendsOneEscapedProjectParameter()
    {
        Uri project = new("https://api.freeagent.com/v2/projects/1&per_page=1");

        await this.freeAgentClient.Tasks.GetAllByProjectUrlAsync(project);

        this.ShouldHaveOnlyListQueryParameter("project", project.ToString());
    }

    [TestMethod]
    public async Task TasksCreateAsync_ProjectIdWithQuerySeparators_SendsOneEscapedProjectParameter()
    {
        this.messageHandler.Response = Json("{\"task\":{\"name\":\"Design\",\"is_billable\":true,\"status\":\"Active\"}}");
        TaskItem task = new() { Name = "Design", IsBillable = true, Status = "Active", Project = new Uri("https://api.freeagent.com/v2/projects/1&per_page=1") };

        await this.freeAgentClient.Tasks.CreateAsync(task);

        this.ShouldHaveOnlyQueryParameter("project", "1&per_page=1");
    }

    [TestMethod]
    public async Task TasksCreateAsync_ProjectIdWithEscapedCharacters_IsNotEscapedTwice()
    {
        this.messageHandler.Response = Json("{\"task\":{\"name\":\"Design\",\"is_billable\":true,\"status\":\"Active\"}}");
        TaskItem task = new() { Name = "Design", IsBillable = true, Status = "Active", Project = new Uri("https://api.freeagent.com/v2/projects/a%20b") };

        await this.freeAgentClient.Tasks.CreateAsync(task);

        this.ShouldHaveOnlyQueryParameter("project", "a b");
    }

    [TestMethod]
    public async Task TimeslipsGetAllAsync_StringFiltersWithReservedCharacters_SendsOneEscapedParameterEach()
    {
        await this.freeAgentClient.Timeslips.GetAllAsync(fromDate: HostileQueryValue, toDate: HostileQueryValue, view: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("from_date", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("to_date", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("view", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("per_page", "100");
    }

    [TestMethod]
    public async Task TimeslipsGetAllAsync_UpdatedSinceWithPositiveOffset_SendsTheUtcTimestamp()
    {
        DateTimeOffset updatedSince = new(2024, 1, 15, 10, 30, 0, TimeSpan.FromHours(1));

        await this.freeAgentClient.Timeslips.GetAllAsync(updatedSince: updatedSince);

        this.ShouldHaveOnlyListQueryParameter("updated_since", "2024-01-15T09:30:00.000Z");
    }

    [TestMethod]
    public async Task UsersGetAllUsersAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.Users.GetAllUsersAsync(view: HostileQueryValue);

        this.ShouldHaveOnlyListQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task InvoicesGetAllAsync_ViewAndSortWithReservedCharacters_SendsOneEscapedParameterEach()
    {
        await this.freeAgentClient.Invoices.GetAllAsync(view: HostileQueryValue, sort: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("view", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("sort", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("per_page", "100");
    }

    [TestMethod]
    public async Task RecurringInvoicesGetAllAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.RecurringInvoices.GetAllAsync(view: HostileQueryValue);

        this.ShouldHaveOnlyListQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task EstimatesGetAllByStatusAsync_StatusWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.Estimates.GetAllByStatusAsync(HostileQueryValue);

        this.ShouldHaveOnlyListQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task CreditNotesGetAllAsync_ViewAndSortWithReservedCharacters_SendsOneEscapedParameterEach()
    {
        await this.freeAgentClient.CreditNotes.GetAllAsync(view: HostileQueryValue, sort: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("view", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("sort", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("per_page", "100");
    }

    [TestMethod]
    public async Task NotesGetAllByProjectUrlAsync_ProjectUrlWithQuerySeparators_SendsOneEscapedProjectParameter()
    {
        Uri project = new("https://api.freeagent.com/v2/projects/1&per_page=1");

        await this.freeAgentClient.Notes.GetAllByProjectUrlAsync(project);

        this.ShouldHaveOnlyListQueryParameter("project", project.ToString());
    }

    [TestMethod]
    public async Task NotesGetAllByContactUrlAsync_ContactUrlWithQuerySeparators_SendsOneEscapedContactParameter()
    {
        Uri contact = new("https://api.freeagent.com/v2/contacts/1&per_page=1");

        await this.freeAgentClient.Notes.GetAllByContactUrlAsync(contact);

        this.ShouldHaveOnlyListQueryParameter("contact", contact.ToString());
    }

    [TestMethod]
    public async Task NotesCreateForProjectAsync_ProjectUrlWithQuerySeparators_SendsOneEscapedProjectParameter()
    {
        this.messageHandler.Response = Json("{\"note\":{\"note\":\"Hello\"}}");
        Uri project = new("https://api.freeagent.com/v2/projects/1&per_page=1");

        await this.freeAgentClient.Notes.CreateForProjectAsync(project, new NoteItem { Note = "Hello" });

        this.ShouldHaveOnlyQueryParameter("project", project.ToString());
    }

    [TestMethod]
    public async Task NotesCreateForContactAsync_ContactUrlWithQuerySeparators_SendsOneEscapedContactParameter()
    {
        this.messageHandler.Response = Json("{\"note\":{\"note\":\"Hello\"}}");
        Uri contact = new("https://api.freeagent.com/v2/contacts/1&per_page=1");

        await this.freeAgentClient.Notes.CreateForContactAsync(contact, new NoteItem { Note = "Hello" });

        this.ShouldHaveOnlyQueryParameter("contact", contact.ToString());
    }

    [TestMethod]
    public async Task BankAccountsGetAllAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.BankAccounts.GetAllAsync(view: HostileQueryValue);

        this.ShouldHaveOnlyListQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task BankTransactionsGetAllAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        Uri bankAccount = new("https://api.freeagent.com/v2/bank_accounts/1");

        await this.freeAgentClient.BankTransactions.GetAllAsync(bankAccount, view: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("view", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("bank_account", bankAccount.ToString());
        this.ShouldHaveSingleQueryParameter("per_page", "100");
    }

    [TestMethod]
    public async Task BillsGetAllAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.Bills.GetAllAsync(view: HostileQueryValue);

        this.ShouldHaveOnlyListQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task MileagesGetAllAsync_UserWithReservedCharacters_SendsOneEscapedUserParameter()
    {
        await this.freeAgentClient.Mileages.GetAllAsync(userId: HostileQueryValue);

        this.ShouldHaveOnlyListQueryParameter("user", HostileQueryValue);
    }

    [TestMethod]
    public async Task MileagesGetAllAsync_UserUrl_SendsTheUrlAsOneEscapedValue()
    {
        const string user = "https://api.freeagent.com/v2/users/1";

        await this.freeAgentClient.Mileages.GetAllAsync(userId: user);

        this.messageHandler.LastRequest!.RequestUri!.Query.ShouldBe("?user=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fusers%2F1&per_page=100");
        this.ShouldHaveOnlyListQueryParameter("user", user);
    }

    public static IEnumerable<object[]> UrlFilterCalls =>
    [
        UrlRow("Notes.GetAllByProjectUrlAsync", (c, u) => c.Notes.GetAllByProjectUrlAsync(u), "project"),
        UrlRow("Notes.GetAllByContactUrlAsync", (c, u) => c.Notes.GetAllByContactUrlAsync(u), "contact"),
        UrlRow("Tasks.GetAllByProjectUrlAsync", (c, u) => c.Tasks.GetAllByProjectUrlAsync(u), "project"),
        UrlRow("Tasks.GetAllAsync", (c, u) => c.Tasks.GetAllAsync(project: u), "project"),
        UrlRow("Timeslips.GetAllAsync", (c, u) => c.Timeslips.GetAllAsync(user: u), "user"),
        UrlRow("Expenses.GetAllAsync", (c, u) => c.Expenses.GetAllAsync(project: u), "project"),
        UrlRow("Bills.GetAllByContactAsync", (c, u) => c.Bills.GetAllByContactAsync(u), "contact"),
        UrlRow("Invoices.GetAllByProjectAsync", (c, u) => c.Invoices.GetAllByProjectAsync(u), "project"),
        UrlRow("CreditNotes.GetAllAsync", (c, u) => c.CreditNotes.GetAllAsync(contact: u), "contact"),
        UrlRow("RecurringInvoices.GetAllByContactAsync", (c, u) => c.RecurringInvoices.GetAllByContactAsync(u), "contact"),
        UrlRow("Projects.GetByContactAsync", (c, u) => c.Projects.GetByContactAsync(u), "contact"),
    ];

    [TestMethod]
    [DynamicData(nameof(UrlFilterCalls))]
    public async Task UrlFilter_UrlWithEscapedCharacters_KeepsItsEscaping(string resource, Func<FreeAgentClient, Uri, Task> call, string parameterName)
    {
        // Arrange: Uri.ToString() would turn the %20 back into a space; AbsoluteUri keeps it.
        Uri url = new("https://api.freeagent.com/v2/items/a%20b");

        // Act
        await call(this.freeAgentClient, url);

        // Assert
        this.LastQuery().GetValues(parameterName).ShouldBe(["https://api.freeagent.com/v2/items/a%20b"], resource);
    }

    private static object[] UrlRow(string resource, Func<FreeAgentClient, Uri, Task> call, string parameterName)
        => [resource, call, parameterName];

    /// <summary>
    /// An identifier that, if not escaped, would leave its path segment, start a query or start a fragment.
    /// </summary>
    private const string HostilePathSegment = "a/b?c#d";

    /// <summary>
    /// The form <see cref="HostilePathSegment"/> must take on the wire.
    /// </summary>
    private const string EscapedPathSegment = "a%2Fb%3Fc%23d";

    public static IEnumerable<object[]> PathSegmentCalls =>
    [
        Row("Attachments", (c, s) => c.Attachments.GetByIdAsync(s), "/v2/attachments/{0}"),
        Row("BankAccounts", (c, s) => c.BankAccounts.GetByIdAsync(s), "/v2/bank_accounts/{0}"),
        Row("BankFeeds", (c, s) => c.BankFeeds.GetByIdAsync(s), "/v2/bank_feeds/{0}"),
        Row("BankTransactionExplanations", (c, s) => c.BankTransactionExplanations.GetByIdAsync(s), "/v2/bank_transaction_explanations/{0}"),
        Row("BankTransactions", (c, s) => c.BankTransactions.GetByIdAsync(s), "/v2/bank_transactions/{0}"),
        Row("Bills", (c, s) => c.Bills.GetByIdAsync(s), "/v2/bills/{0}"),
        Row("CapitalAssets", (c, s) => c.CapitalAssets.GetByIdAsync(s), "/v2/capital_assets/{0}"),
        Row("CapitalAssetTypes", (c, s) => c.CapitalAssetTypes.GetByIdAsync(s), "/v2/capital_asset_types/{0}"),
        Row("Categories", (c, s) => c.Categories.GetByNominalCodeAsync(s), "/v2/categories/{0}", "nominalCode"),
        Row("Contacts", (c, s) => c.Contacts.GetByIdAsync(s), "/v2/contacts/{0}"),
        Row("CreditNoteReconciliations", (c, s) => c.CreditNoteReconciliations.GetByIdAsync(s), "/v2/credit_note_reconciliations/{0}"),
        Row("CreditNotes", (c, s) => c.CreditNotes.GetByIdAsync(s), "/v2/credit_notes/{0}"),
        Row("EstimateItems", (c, s) => new EstimateItems(c).DeleteAsync(s), "/v2/estimate_items/{0}"),
        Row("Estimates", (c, s) => c.Estimates.GetByIdAsync(s), "/v2/estimates/{0}"),
        Row("Expenses", (c, s) => c.Expenses.GetByIdAsync(s), "/v2/expenses/{0}"),
        Row("HirePurchases", (c, s) => c.HirePurchases.GetByIdAsync(s), "/v2/hire_purchases/{0}"),
        Row("Invoices", (c, s) => c.Invoices.GetByIdAsync(s), "/v2/invoices/{0}"),
        Row("JournalSets", (c, s) => c.JournalSets.GetByIdAsync(s), "/v2/journal_sets/{0}"),
        Row("Mileages", (c, s) => c.Mileages.GetByIdAsync(s), "/v2/mileages/{0}"),
        Row("Notes", (c, s) => c.Notes.GetByIdAsync(s), "/v2/notes/{0}"),
        Row("Payroll", (c, s) => c.Payroll.MarkPaymentAsPaidAsync(2024, s), "/v2/payroll/2024/payments/{0}/mark_as_paid", "paymentDate"),
        Row("PriceListItems", (c, s) => c.PriceListItems.GetByIdAsync(s), "/v2/price_list_items/{0}"),
        Row("Projects", (c, s) => c.Projects.DeleteAsync(s), "/v2/projects/{0}"),
        Row("Properties", (c, s) => c.Properties.GetByIdAsync(s), "/v2/properties/{0}"),
        Row("RecurringInvoices", (c, s) => c.RecurringInvoices.GetByIdAsync(s), "/v2/recurring_invoices/{0}"),
        Row("SalesTaxPeriods", (c, s) => c.SalesTaxPeriods.GetByIdAsync(s), "/v2/sales_tax_periods/{0}"),
        Row("SelfAssessmentReturns", (c, s) => c.SelfAssessmentReturns.GetAllAsync(s), "/v2/users/{0}/self_assessment_returns", "userId"),
        Row("StockItems", (c, s) => c.StockItems.GetByIdAsync(s), "/v2/stock_items/{0}"),
        Row("Tasks", (c, s) => c.Tasks.GetByIdAsync(s), "/v2/tasks/{0}"),
        Row("Timeslips", (c, s) => c.Timeslips.GetByIdAsync(s), "/v2/timeslips/{0}"),
        Row("Transactions", (c, s) => c.Transactions.GetByIdAsync(s), "/v2/accounting/transactions/{0}"),
        Row("Users", (c, s) => c.Users.GetByIdAsync(s), "/v2/users/{0}", "userId"),
        Row("VatReturns.GetByIdAsync", (c, s) => c.VatReturns.GetByIdAsync(s), "/v2/vat_returns/{0}"),
        Row("VatReturns.MarkPaymentAsPaidAsync", (c, s) => c.VatReturns.MarkPaymentAsPaidAsync(s, s), "/v2/vat_returns/{0}/payments/{0}/mark_as_paid", "periodEndsOn"),
        Row("Webhooks", (c, s) => c.Webhooks.GetByIdAsync(s), "/v2/webhooks/{0}"),
    ];

    [TestMethod]
    [DynamicData(nameof(PathSegmentCalls))]
    public async Task PathSegment_IdWithReservedCharacters_StaysWithinOneEscapedPathSegment(
        string resource, Func<FreeAgentClient, string, Task> call, string expectedPathFormat, string parameterName)
    {
        // Act: the empty response body makes most of these methods throw after the request is sent,
        // which does not matter here; only the request URI is checked.
        try
        {
            await call(this.freeAgentClient, HostilePathSegment);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException)
        {
        }

        // Assert
        Uri requestUri = this.messageHandler.LastRequest.ShouldNotBeNull($"{resource} sent no request.").RequestUri.ShouldNotBeNull();
        requestUri.AbsolutePath.ShouldBe(string.Format(expectedPathFormat, EscapedPathSegment), resource);
        // A method that reads through ClientBase.ExecuteRequestAndFollowLinksAsync asks for 100 items per page;
        // nothing else may reach the query string.
        requestUri.Query.ShouldBeOneOf([string.Empty, "?per_page=100"], resource);
        requestUri.Fragment.ShouldBeEmpty(resource);
    }

    [TestMethod]
    [DynamicData(nameof(PathSegmentCalls))]
    public async Task PathSegment_NullId_ThrowsNamingThePublicParameterWithoutSendingARequest(
        string resource, Func<FreeAgentClient, string, Task> call, string expectedPathFormat, string parameterName)
    {
        _ = expectedPathFormat;

        // Act
        Exception exception = await Should.ThrowAsync<Exception>(() => call(this.freeAgentClient, null!), resource);

        // Assert: SalesTaxPeriods and CapitalAssetTypes throw ArgumentException; the rest throw ArgumentNullException.
        exception.ShouldBeAssignableTo<ArgumentException>(resource)!.ParamName.ShouldBe(parameterName, resource);
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    private static object[] Row(string resource, Func<FreeAgentClient, string, Task> call, string expectedPathFormat, string parameterName = "id")
        => [resource, call, expectedPathFormat, parameterName];

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private NameValueCollection LastQuery()
    {
        Uri requestUri = this.messageHandler.LastRequest.ShouldNotBeNull().RequestUri.ShouldNotBeNull();
        requestUri.Fragment.ShouldBeEmpty();
        return HttpUtility.ParseQueryString(requestUri.Query);
    }

    private void ShouldHaveSingleQueryParameter(string name, string expectedValue)
    {
        string[]? values = this.LastQuery().GetValues(name);
        values.ShouldNotBeNull($"Expected query parameter '{name}'.");
        values.ShouldBe([expectedValue]);
    }

    private void ShouldHaveOnlyQueryParameter(string name, string expectedValue)
    {
        NameValueCollection query = this.LastQuery();
        query.AllKeys.ShouldBe([name]);
        query.GetValues(name).ShouldBe([expectedValue]);
    }

    /// <summary>
    /// Checks the first request of a list: it has the given parameter, once, and the <c>per_page=100</c> that
    /// <see cref="ClientBase.ExecuteRequestAndFollowLinksAsync{T}"/> adds, once, and nothing else. A value that
    /// escaped its parameter could add a second <c>per_page</c>.
    /// </summary>
    private void ShouldHaveOnlyListQueryParameter(string name, string expectedValue)
    {
        NameValueCollection query = this.LastQuery();
        query.AllKeys.ShouldBe([name, "per_page"]);
        query.GetValues(name).ShouldBe([expectedValue]);
        query.GetValues("per_page").ShouldBe(["100"]);
    }
}

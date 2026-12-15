// <copyright file="GetPageAsyncTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Covers the <c>GetPageAsync</c> methods of the resource classes: the exact query each sends, that it sends the
/// same filters as the resource's list method, that it maps the page, and that it is not cached.
/// </summary>
[TestClass]
public class GetPageAsyncTests
{
    private const string UpdatedSinceQuery = "2025-03-15T09%3A30%3A00.000Z";
    private const string EscapedProject = "https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fprojects%2F1";
    private const string EscapedContact = "https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fcontacts%2F2";

    private static readonly DateOnly FromDate = new(2025, 1, 1);
    private static readonly DateOnly ToDate = new(2025, 1, 31);
    private static readonly DateTimeOffset UpdatedSince = new(2025, 3, 15, 10, 30, 0, TimeSpan.FromHours(1));
    private static readonly Uri Project = new("https://api.freeagent.com/v2/projects/1");
    private static readonly Uri Contact = new("https://api.freeagent.com/v2/contacts/2");
    private static readonly Uri BankAccount = new("https://api.freeagent.com/v2/bank_accounts/1");
    private static readonly Uri BankTransaction = new("https://api.freeagent.com/v2/bank_transactions/2");
    private static readonly Uri User = new("https://api.freeagent.com/v2/users/1");
    private static readonly Uri TaskUri = new("https://api.freeagent.com/v2/tasks/3");

    private MemoryCache cache = null!;
    private TestHttpMessageHandler messageHandler = null!;
    private HttpClient httpClient = null!;
    private FreeAgentClient freeAgentClient = null!;

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.messageHandler = new TestHttpMessageHandler();
        this.httpClient = new HttpClient(this.messageHandler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);

        this.freeAgentClient = new FreeAgentClient(new FreeAgentOptionsBuilder().Build(), this.cache, httpClientFactory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(this.freeAgentClient, httpClientFactory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.httpClient.Dispose();
        this.messageHandler.Dispose();
        this.cache.Dispose();
    }

    [TestMethod]
    public async Task Expenses_GetPageAsync_SendsTheFiltersAndPageAndMapsTheItems()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"expenses":[{"description":"E1"},{"description":"E2"}]}""", totalCount: 52, hasNext: true);

        // Act
        FreeAgentPage<Domain.Expense> page = await this.freeAgentClient.Expenses.GetPageAsync(2, 50, "recent", FromDate, ToDate, UpdatedSince, Project);

        // Assert
        this.ShouldHaveSentOnly($"/v2/expenses?view=recent&from_date=2025-01-01&to_date=2025-01-31&updated_since={UpdatedSinceQuery}&project={EscapedProject}&page=2&per_page=50");
        page.Items.Select(item => item.Description).ShouldBe(["E1", "E2"]);
        page.ShouldSatisfyAllConditions(
            () => page.Page.ShouldBe(2),
            () => page.PerPage.ShouldBe(50),
            () => page.TotalCount.ShouldBe(52),
            () => page.HasNextPage.ShouldBeTrue());

        await this.ShouldSendTheSameFiltersAsTheListMethodAsync(() => this.freeAgentClient.Expenses.GetAllAsync("recent", FromDate, ToDate, UpdatedSince, Project));
    }

    [TestMethod]
    public async Task Expenses_GetPageAsync_NoFilters_SendsOnlyThePage()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"expenses":null}""");

        // Act
        FreeAgentPage<Domain.Expense> page = await this.freeAgentClient.Expenses.GetPageAsync(1, 100);

        // Assert
        this.ShouldHaveSentOnly("/v2/expenses?page=1&per_page=100");
        page.Items.ShouldBeEmpty();
        page.TotalCount.ShouldBeNull();
        page.HasNextPage.ShouldBeFalse();
    }

    [TestMethod]
    public async Task Expenses_GetPageAsync_IsNotCached()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"expenses":[{"description":"E1"}]}""");

        // Act
        await this.freeAgentClient.Expenses.GetPageAsync(1, 10);
        await this.freeAgentClient.Expenses.GetPageAsync(1, 10);

        // Assert
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    [DataRow(0, 10)]
    [DataRow(1, 0)]
    [DataRow(1, 101)]
    public async Task Expenses_GetPageAsync_PageOrPerPageOutOfRange_ThrowsAndSendsNothing(int page, int perPage)
    {
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => this.freeAgentClient.Expenses.GetPageAsync(page, perPage));

        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task BankTransactions_GetPageAsync_SendsTheFiltersAndPageAndMapsTheItems()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"bank_transactions":[{"description":"T1"}]}""", totalCount: 301, hasNext: true);

        // Act
        FreeAgentPage<Domain.BankTransaction> page = await this.freeAgentClient.BankTransactions.GetPageAsync(BankAccount, 3, 100, "unexplained", FromDate, ToDate, UpdatedSince, lastUploadedOnly: true);

        // Assert
        this.ShouldHaveSentOnly($"/v2/bank_transactions?view=unexplained&bank_account=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fbank_accounts%2F1&from_date=2025-01-01&to_date=2025-01-31&updated_since={UpdatedSinceQuery}&last_uploaded=true&page=3&per_page=100");
        page.Items.Select(item => item.Description).ShouldBe(["T1"]);
        page.TotalCount.ShouldBe(301);
        page.HasNextPage.ShouldBeTrue();

        await this.ShouldSendTheSameFiltersAsTheListMethodAsync(() => this.freeAgentClient.BankTransactions.GetAllAsync(BankAccount, "unexplained", FromDate, ToDate, UpdatedSince, lastUploadedOnly: true));
    }

    [TestMethod]
    public async Task BankTransactions_GetPageAsync_DefaultView_SendsAll()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"bank_transactions":[]}""");

        // Act
        await this.freeAgentClient.BankTransactions.GetPageAsync(BankAccount, 1, 25);

        // Assert
        this.ShouldHaveSentOnly("/v2/bank_transactions?view=all&bank_account=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fbank_accounts%2F1&page=1&per_page=25");
    }

    [TestMethod]
    public async Task BankTransactions_GetPageAsync_NullBankAccount_ThrowsAndSendsNothing()
    {
        ArgumentNullException exception = await Should.ThrowAsync<ArgumentNullException>(() => this.freeAgentClient.BankTransactions.GetPageAsync(null!, 1, 25));

        exception.ParamName.ShouldBe("bankAccountUri");
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task BankTransactionExplanations_GetPageAsync_SendsTheFiltersAndPageAndMapsTheItems()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"bank_transaction_explanations":[{"description":"X1"}]}""", totalCount: 1);

        // Act
        FreeAgentPage<Domain.BankTransactionExplanation> page = await this.freeAgentClient.BankTransactionExplanations.GetPageAsync(1, 25, BankAccount, BankTransaction, FromDate, ToDate, UpdatedSince);

        // Assert
        this.ShouldHaveSentOnly($"/v2/bank_transaction_explanations?bank_account=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fbank_accounts%2F1&bank_transaction=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fbank_transactions%2F2&from_date=2025-01-01&to_date=2025-01-31&updated_since={UpdatedSinceQuery}&page=1&per_page=25");
        page.Items.Select(item => item.Description).ShouldBe(["X1"]);
        page.TotalCount.ShouldBe(1);
        page.HasNextPage.ShouldBeFalse();

        await this.ShouldSendTheSameFiltersAsTheListMethodAsync(() => this.freeAgentClient.BankTransactionExplanations.GetAllAsync(BankAccount, BankTransaction, FromDate, ToDate, UpdatedSince));
    }

    [TestMethod]
    public async Task Bills_GetPageAsync_SendsTheFiltersAndPageAndMapsTheItems()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"bills":[{"reference":"B1"},{"reference":"B2"}]}""", totalCount: 12, hasNext: true);

        // Act
        FreeAgentPage<Domain.Bill> page = await this.freeAgentClient.Bills.GetPageAsync(1, 10, "open", nestedBillItems: true, UpdatedSince, FromDate, ToDate);

        // Assert
        this.ShouldHaveSentOnly($"/v2/bills?view=open&nested_bill_items=true&updated_since={UpdatedSinceQuery}&from_date=2025-01-01&to_date=2025-01-31&page=1&per_page=10");
        page.Items.Select(item => item.Reference).ShouldBe(["B1", "B2"]);
        page.TotalCount.ShouldBe(12);
        page.HasNextPage.ShouldBeTrue();

        await this.ShouldSendTheSameFiltersAsTheListMethodAsync(() => this.freeAgentClient.Bills.GetAllAsync("open", nestedBillItems: true, UpdatedSince, FromDate, ToDate));
    }

    [TestMethod]
    public async Task Bills_GetPageAsync_Contact_SendsTheContactParameterOfGetAllByContactAsync()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"bills":[{"reference":"B1"}]}""");

        // Act
        await this.freeAgentClient.Bills.GetAllByContactAsync(Contact);
        await this.freeAgentClient.Bills.GetPageAsync(2, 10, contact: Contact);

        // Assert
        this.messageHandler.GetRequest(0)!.RequestUri!.PathAndQuery.ShouldBe($"/v2/bills?contact={EscapedContact}&per_page=100");
        this.messageHandler.GetRequest(1)!.RequestUri!.PathAndQuery.ShouldBe($"/v2/bills?view=all&contact={EscapedContact}&page=2&per_page=10");
    }

    [TestMethod]
    public async Task Bills_GetPageAsync_Project_SendsTheProjectParameterOfGetAllByProjectAsync()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"bills":[{"reference":"B1"}]}""");

        // Act
        await this.freeAgentClient.Bills.GetAllByProjectAsync(Project);
        await this.freeAgentClient.Bills.GetPageAsync(1, 5, view: "open", project: Project);

        // Assert
        this.messageHandler.GetRequest(0)!.RequestUri!.PathAndQuery.ShouldBe($"/v2/bills?project={EscapedProject}&per_page=100");
        this.messageHandler.GetRequest(1)!.RequestUri!.PathAndQuery.ShouldBe($"/v2/bills?view=open&project={EscapedProject}&page=1&per_page=5");
    }

    [TestMethod]
    public async Task Bills_GetPageAsync_ContactAndProject_ThrowsAndSendsNothing()
    {
        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => this.freeAgentClient.Bills.GetPageAsync(1, 10, contact: Contact, project: Project));

        exception.ParamName.ShouldBe("project");
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task Bills_GetPageAsync_RelativeContact_ThrowsAndSendsNothing()
    {
        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => this.freeAgentClient.Bills.GetPageAsync(1, 10, contact: new Uri("v2/contacts/2", UriKind.Relative)));

        exception.ParamName.ShouldBe("contact");
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task Invoices_GetPageAsync_SendsTheFiltersAndPageAndMapsTheItems()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"invoices":[{"reference":"I1"}]}""", totalCount: 61);

        // Act
        FreeAgentPage<Domain.Invoice> page = await this.freeAgentClient.Invoices.GetPageAsync(4, 20, "open", UpdatedSince, "-updated_at", nestedInvoiceItems: true);

        // Assert
        this.ShouldHaveSentOnly($"/v2/invoices?view=open&updated_since={UpdatedSinceQuery}&sort=-updated_at&nested_invoice_items=true&page=4&per_page=20");
        page.Items.Select(item => item.Reference).ShouldBe(["I1"]);
        page.TotalCount.ShouldBe(61);
        page.HasNextPage.ShouldBeFalse();

        await this.ShouldSendTheSameFiltersAsTheListMethodAsync(() => this.freeAgentClient.Invoices.GetAllAsync("open", UpdatedSince, "-updated_at", nestedInvoiceItems: true));
    }

    [TestMethod]
    public async Task Invoices_GetPageAsync_Contact_SendsTheContactParameterOfGetAllByContactAsync()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"invoices":[{"reference":"I1"}]}""");

        // Act
        await this.freeAgentClient.Invoices.GetAllByContactAsync(Contact);
        await this.freeAgentClient.Invoices.GetPageAsync(1, 10, contact: Contact);

        // Assert
        this.messageHandler.GetRequest(0)!.RequestUri!.PathAndQuery.ShouldBe($"/v2/invoices?contact={EscapedContact}&per_page=100");
        this.messageHandler.GetRequest(1)!.RequestUri!.PathAndQuery.ShouldBe($"/v2/invoices?view=all&contact={EscapedContact}&page=1&per_page=10");
    }

    [TestMethod]
    public async Task Invoices_GetPageAsync_Project_SendsTheProjectParameterOfGetAllByProjectAsync()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"invoices":[{"reference":"I1"}]}""");

        // Act
        await this.freeAgentClient.Invoices.GetAllByProjectAsync(Project);
        await this.freeAgentClient.Invoices.GetPageAsync(3, 10, project: Project);

        // Assert
        this.messageHandler.GetRequest(0)!.RequestUri!.PathAndQuery.ShouldBe($"/v2/invoices?project={EscapedProject}&per_page=100");
        this.messageHandler.GetRequest(1)!.RequestUri!.PathAndQuery.ShouldBe($"/v2/invoices?view=all&project={EscapedProject}&page=3&per_page=10");
    }

    [TestMethod]
    public async Task Invoices_GetPageAsync_ContactAndProject_ThrowsAndSendsNothing()
    {
        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => this.freeAgentClient.Invoices.GetPageAsync(1, 10, contact: Contact, project: Project));

        exception.ParamName.ShouldBe("project");
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task Timeslips_GetPageAsync_SendsTheFiltersAndPageAndMapsTheItems()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"timeslips":[{"comment":"S1"}]}""", totalCount: 100, hasNext: false);

        // Act
        FreeAgentPage<Domain.Timeslip> page = await this.freeAgentClient.Timeslips.GetPageAsync(1, 100, "2025-01-01", "2025-01-31", UpdatedSince, "unbilled", nested: true, User, TaskUri, Project);

        // Assert
        this.ShouldHaveSentOnly($"/v2/timeslips?from_date=2025-01-01&to_date=2025-01-31&updated_since={UpdatedSinceQuery}&view=unbilled&nested=true&user=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fusers%2F1&task=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Ftasks%2F3&project={EscapedProject}&page=1&per_page=100");
        page.Items.Select(item => item.Comment).ShouldBe(["S1"]);
        page.TotalCount.ShouldBe(100);
        page.HasNextPage.ShouldBeFalse();

        await this.ShouldSendTheSameFiltersAsTheListMethodAsync(() => this.freeAgentClient.Timeslips.GetAllAsync("2025-01-01", "2025-01-31", UpdatedSince, "unbilled", nested: true, User, TaskUri, Project));
    }

    private static HttpResponseMessage Page(string json, int? totalCount = null, bool hasNext = false)
    {
        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

        if (totalCount is int count)
        {
            response.Headers.TryAddWithoutValidation("X-Total-Count", count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (hasNext)
        {
            // Never followed by GetPageAsync; the test handler would answer it with the same page.
            response.Headers.Add("Link", "<https://api.freeagent.com/v2/next-page?page=99>; rel=\"next\"");
        }

        return response;
    }

    private void ShouldHaveSentOnly(string expectedPathAndQuery)
    {
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
        this.messageHandler.LastRequest!.RequestUri!.PathAndQuery.ShouldBe(expectedPathAndQuery);
    }

    /// <summary>
    /// Calls the list method with the same filters as the page request already sent, and checks that its first
    /// request has the same query, apart from <c>page</c> and <c>per_page</c>.
    /// </summary>
    private async Task ShouldSendTheSameFiltersAsTheListMethodAsync(Func<Task> listCall)
    {
        string pageQuery = this.messageHandler.LastRequest!.RequestUri!.PathAndQuery;
        this.messageHandler.Reset();

        // The page response has a next link that would make the list method loop; answer with no link.
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };

        await listCall();

        string listQuery = this.messageHandler.GetRequest(0)!.RequestUri!.PathAndQuery;
        WithoutPaging(listQuery).ShouldBe(WithoutPaging(pageQuery));
        listQuery.ShouldEndWith("per_page=100");
    }

    private static string WithoutPaging(string pathAndQuery)
    {
        string[] parts = pathAndQuery.Split('?', 2);
        IEnumerable<string> parameters = parts.Length == 2
            ? parts[1].Split('&').Where(p => !p.StartsWith("page=", StringComparison.Ordinal) && !p.StartsWith("per_page=", StringComparison.Ordinal))
            : [];
        return parts[0] + "?" + string.Join("&", parameters);
    }
}

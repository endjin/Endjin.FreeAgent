// <copyright file="GetAllAsyncEnumerableTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Covers the <c>GetAllAsyncEnumerable</c> methods of the resource classes: that each sends the same filters as
/// the resource's list method, yields the items of every page, requests a page only when it is reached, and is not cached.
/// </summary>
[TestClass]
public class GetAllAsyncEnumerableTests
{
    private const string EscapedProject = "https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fprojects%2F1";
    private const string EscapedContact = "https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fcontacts%2F2";
    private const string SecondPage = "v2/next-page?page=2";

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
    public async Task Expenses_GetAllAsyncEnumerable_SendsTheFiltersOfTheListMethodAndYieldsEveryPage() =>
        await this.ShouldMatchTheListMethodAsync(
            "expenses",
            "description",
            () => this.freeAgentClient.Expenses.GetAllAsyncEnumerable("recent", FromDate, ToDate, UpdatedSince, Project),
            () => this.freeAgentClient.Expenses.GetAllAsync("recent", FromDate, ToDate, UpdatedSince, Project),
            item => item.Description);

    [TestMethod]
    public async Task BankTransactions_GetAllAsyncEnumerable_SendsTheFiltersOfTheListMethodAndYieldsEveryPage() =>
        await this.ShouldMatchTheListMethodAsync(
            "bank_transactions",
            "description",
            () => this.freeAgentClient.BankTransactions.GetAllAsyncEnumerable(BankAccount, "unexplained", FromDate, ToDate, UpdatedSince, lastUploadedOnly: true),
            () => this.freeAgentClient.BankTransactions.GetAllAsync(BankAccount, "unexplained", FromDate, ToDate, UpdatedSince, lastUploadedOnly: true),
            item => item.Description);

    [TestMethod]
    public async Task BankTransactionExplanations_GetAllAsyncEnumerable_SendsTheFiltersOfTheListMethodAndYieldsEveryPage() =>
        await this.ShouldMatchTheListMethodAsync(
            "bank_transaction_explanations",
            "description",
            () => this.freeAgentClient.BankTransactionExplanations.GetAllAsyncEnumerable(BankAccount, BankTransaction, FromDate, ToDate, UpdatedSince),
            () => this.freeAgentClient.BankTransactionExplanations.GetAllAsync(BankAccount, BankTransaction, FromDate, ToDate, UpdatedSince),
            item => item.Description);

    [TestMethod]
    public async Task Bills_GetAllAsyncEnumerable_SendsTheFiltersOfTheListMethodAndYieldsEveryPage() =>
        await this.ShouldMatchTheListMethodAsync(
            "bills",
            "reference",
            () => this.freeAgentClient.Bills.GetAllAsyncEnumerable("open", nestedBillItems: true, UpdatedSince, FromDate, ToDate),
            () => this.freeAgentClient.Bills.GetAllAsync("open", nestedBillItems: true, UpdatedSince, FromDate, ToDate),
            item => item.Reference);

    [TestMethod]
    public async Task Invoices_GetAllAsyncEnumerable_SendsTheFiltersOfTheListMethodAndYieldsEveryPage() =>
        await this.ShouldMatchTheListMethodAsync(
            "invoices",
            "reference",
            () => this.freeAgentClient.Invoices.GetAllAsyncEnumerable("open", UpdatedSince, "-updated_at", nestedInvoiceItems: true),
            () => this.freeAgentClient.Invoices.GetAllAsync("open", UpdatedSince, "-updated_at", nestedInvoiceItems: true),
            item => item.Reference);

    [TestMethod]
    [DataRow(null)]
    [DataRow(true)]
    public async Task Timeslips_GetAllAsyncEnumerable_SendsTheFiltersOfTheListMethodAndYieldsEveryPage(bool? nested) =>
        await this.ShouldMatchTheListMethodAsync(
            "timeslips",
            "comment",
            () => this.freeAgentClient.Timeslips.GetAllAsyncEnumerable("2025-01-01", "2025-01-31", UpdatedSince, "unbilled", nested, User, TaskUri, Project),
            () => this.freeAgentClient.Timeslips.GetAllAsync("2025-01-01", "2025-01-31", UpdatedSince, "unbilled", nested, User, TaskUri, Project),
            item => item.Comment);

    [TestMethod]
    public async Task Timeslips_GetAllAsyncEnumerable_Nested_FillsTheNestedResources()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"timeslips":[{"user":{"url":"https://api.freeagent.com/v2/users/1","first_name":"Ada"},"comment":"S1"}]}""");

        // Act
        List<Domain.Timeslip> timeslips = await ToListAsync(this.freeAgentClient.Timeslips.GetAllAsyncEnumerable(nested: true));

        // Assert
        Domain.Timeslip timeslip = timeslips.ShouldHaveSingleItem();
        timeslip.User.ShouldBe(User);
        timeslip.UserEntry.ShouldNotBeNull().FirstName.ShouldBe("Ada");
    }

    [TestMethod]
    public async Task Bills_GetAllAsyncEnumerable_ContactOrProject_SendsIt()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"bills":[]}""");

        // Act
        await ToListAsync(this.freeAgentClient.Bills.GetAllAsyncEnumerable(contact: Contact));
        await ToListAsync(this.freeAgentClient.Bills.GetAllAsyncEnumerable(project: Project));

        // Assert
        this.SentPaths().ShouldBe([$"/v2/bills?view=all&contact={EscapedContact}&per_page=100", $"/v2/bills?view=all&project={EscapedProject}&per_page=100"]);
    }

    [TestMethod]
    public async Task Invoices_GetAllAsyncEnumerable_ContactOrProject_SendsIt()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"invoices":[]}""");

        // Act
        await ToListAsync(this.freeAgentClient.Invoices.GetAllAsyncEnumerable(contact: Contact));
        await ToListAsync(this.freeAgentClient.Invoices.GetAllAsyncEnumerable(project: Project));

        // Assert
        this.SentPaths().ShouldBe([$"/v2/invoices?view=all&contact={EscapedContact}&per_page=100", $"/v2/invoices?view=all&project={EscapedProject}&per_page=100"]);
    }

    [TestMethod]
    public void GetAllAsyncEnumerable_InvalidArguments_ThrowsBeforeTheEnumerationStarts()
    {
        // The stream is never enumerated: the call itself must throw.
        Should.Throw<ArgumentException>(() => { this.freeAgentClient.Bills.GetAllAsyncEnumerable(contact: Contact, project: Project); }).ParamName.ShouldBe("project");
        Should.Throw<ArgumentException>(() => { this.freeAgentClient.Invoices.GetAllAsyncEnumerable(contact: Contact, project: Project); }).ParamName.ShouldBe("project");
        Should.Throw<ArgumentNullException>(() => { this.freeAgentClient.BankTransactions.GetAllAsyncEnumerable(null!); }).ParamName.ShouldBe("bankAccountUri");
        Should.Throw<ArgumentException>(() => { this.freeAgentClient.Expenses.GetAllAsyncEnumerable(project: new Uri("v2/projects/1", UriKind.Relative)); });

        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task GetAllAsyncEnumerable_RequestsAPageOnlyWhenItIsReached()
    {
        // Arrange
        this.SetupTwoPages("""{"invoices":[{"reference":"P1-A"},{"reference":"P1-B"}]}""", """{"invoices":[{"reference":"P2-A"}]}""");
        List<(string? Reference, int Requests)> seen = [];

        // Act
        IAsyncEnumerable<Domain.Invoice> invoices = this.freeAgentClient.Invoices.GetAllAsyncEnumerable();
        this.messageHandler.ShouldNotHaveBeenCalled();

        await foreach (Domain.Invoice invoice in invoices)
        {
            seen.Add((invoice.Reference, this.messageHandler.CallCount));
        }

        // Assert
        seen.ShouldBe([("P1-A", 1), ("P1-B", 1), ("P2-A", 2)]);
    }

    [TestMethod]
    public async Task GetAllAsyncEnumerable_StoppedEarly_DoesNotRequestTheNextPage()
    {
        // Arrange
        this.SetupTwoPages("""{"invoices":[{"reference":"P1"}]}""", """{"invoices":[{"reference":"P2"}]}""");

        // Act
        await foreach (Domain.Invoice invoice in this.freeAgentClient.Invoices.GetAllAsyncEnumerable())
        {
            invoice.Reference.ShouldBe("P1");
            break;
        }

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAllAsyncEnumerable_PageWithoutItems_ContinuesWithTheNextPage()
    {
        // Arrange
        this.SetupTwoPages("""{"expenses":null}""", """{"expenses":[{"description":"P2"}]}""");

        // Act
        List<Domain.Expense> expenses = await ToListAsync(this.freeAgentClient.Expenses.GetAllAsyncEnumerable());

        // Assert
        expenses.Select(item => item.Description).ShouldBe(["P2"]);
    }

    [TestMethod]
    public async Task GetAllAsyncEnumerable_IsNotCachedAndDoesNotFillTheListMethodsCache()
    {
        // Arrange
        this.messageHandler.Response = Page("""{"invoices":[{"reference":"I1"}]}""");
        IAsyncEnumerable<Domain.Invoice> invoices = this.freeAgentClient.Invoices.GetAllAsyncEnumerable();

        // Act
        await ToListAsync(invoices);
        await ToListAsync(invoices);
        await this.freeAgentClient.Invoices.GetAllAsync();

        // Assert
        this.messageHandler.ShouldHaveBeenCalledTimes(3);
    }

    [TestMethod]
    public async Task GetAllAsyncEnumerable_LaterPageFails_ThrowsAfterYieldingTheEarlierItems()
    {
        // Arrange
        this.SetupTwoPages("""{"invoices":[{"reference":"P1"}]}""", "{}", HttpStatusCode.NotFound);
        List<string?> seen = [];

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(async () =>
        {
            await foreach (Domain.Invoice invoice in this.freeAgentClient.Invoices.GetAllAsyncEnumerable())
            {
                seen.Add(invoice.Reference);
            }
        });

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        seen.ShouldBe(["P1"]);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task GetAllAsyncEnumerable_CancelledBetweenPages_ThrowsAndRequestsNoMorePages(bool passTokenToMethod)
    {
        // Arrange
        this.SetupTwoPages("""{"invoices":[{"reference":"P1"}]}""", """{"invoices":[{"reference":"P2"}]}""");
        using CancellationTokenSource source = new();
        IAsyncEnumerable<Domain.Invoice> invoices = this.freeAgentClient.Invoices.GetAllAsyncEnumerable(cancellationToken: passTokenToMethod ? source.Token : default);
        List<string?> seen = [];

        // Act
        await Should.ThrowAsync<OperationCanceledException>(async () =>
        {
            await foreach (Domain.Invoice invoice in invoices.WithCancellation(passTokenToMethod ? default : source.Token))
            {
                seen.Add(invoice.Reference);
                source.Cancel();
            }
        });

        // Assert
        seen.ShouldBe(["P1"]);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    private static async Task<List<T>> ToListAsync<T>(IAsyncEnumerable<T> items)
    {
        List<T> list = [];
        await foreach (T item in items)
        {
            list.Add(item);
        }

        return list;
    }

    private static HttpResponseMessage Page(string json, bool hasNext = false, HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        HttpResponseMessage response = new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

        if (hasNext)
        {
            response.Headers.Add("Link", $"<https://api.freeagent.com/{SecondPage}>; rel=\"next\"");
        }

        return response;
    }

    private void SetupTwoPages(string first, string second, HttpStatusCode secondStatusCode = HttpStatusCode.OK)
    {
        this.messageHandler.Response = Page(first, hasNext: true);
        this.messageHandler.SetupResponse(SecondPage, Page(second, statusCode: secondStatusCode));
    }

    private List<string> SentPaths() => [.. this.messageHandler.ReceivedRequests.Select(request => request.RequestUri!.PathAndQuery)];

    /// <summary>
    /// Reads the same two-page list with the stream and with the list method, and checks that both send the same
    /// requests and return the same items.
    /// </summary>
    private async Task ShouldMatchTheListMethodAsync<T>(
        string listName,
        string propertyName,
        Func<IAsyncEnumerable<T>> stream,
        Func<Task<IEnumerable<T>>> list,
        Func<T, string?> select)
    {
        // Arrange
        this.SetupTwoPages(
            $$"""{"{{listName}}":[{"{{propertyName}}":"P1-A"},{"{{propertyName}}":"P1-B"}]}""",
            $$"""{"{{listName}}":[{"{{propertyName}}":"P2-A"}]}""");

        // Act
        List<T> streamed = await ToListAsync(stream());
        List<string> streamPaths = this.SentPaths();
        List<T> listed = [.. await list()];
        List<string> listPaths = [.. this.SentPaths().Skip(streamPaths.Count)];

        // Assert
        streamed.Select(select).ShouldBe(["P1-A", "P1-B", "P2-A"]);
        streamed.Select(select).ShouldBe(listed.Select(select));
        streamPaths.Count.ShouldBe(2);
        streamPaths.ShouldBe(listPaths);
    }
}

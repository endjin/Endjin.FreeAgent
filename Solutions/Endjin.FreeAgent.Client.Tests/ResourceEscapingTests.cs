// <copyright file="ResourceEscapingTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Specialized;
using System.Net;
using System.Text;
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

        this.ShouldHaveOnlyQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task ContactsGetAllAsync_SortWithReservedCharacters_SendsOneEscapedSortParameter()
    {
        await this.freeAgentClient.Contacts.GetAllAsync(view: "all", sort: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("sort", HostileQueryValue);
        this.ShouldNotHaveQueryParameter("per_page");
    }

    [TestMethod]
    public async Task ContactsGetAllAsync_DescendingSort_ReachesTheWireUnchanged()
    {
        await this.freeAgentClient.Contacts.GetAllAsync(view: "all", sort: "-updated_at");

        this.messageHandler.LastRequest!.RequestUri!.Query.ShouldBe("?view=all&sort=-updated_at");
    }

    [TestMethod]
    public async Task TasksGetAllAsync_ViewAndSortWithReservedCharacters_SendsOneEscapedParameterEach()
    {
        await this.freeAgentClient.Tasks.GetAllAsync(view: HostileQueryValue, sort: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("view", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("sort", HostileQueryValue);
        this.ShouldNotHaveQueryParameter("per_page");
    }

    [TestMethod]
    public async Task TasksGetAllAsync_DescendingSort_ReachesTheWireUnchanged()
    {
        await this.freeAgentClient.Tasks.GetAllAsync(sort: "-updated_at");

        this.messageHandler.LastRequest!.RequestUri!.Query.ShouldBe("?sort=-updated_at");
    }

    [TestMethod]
    public async Task TasksGetAllByProjectUrlAsync_ProjectUrlWithQuerySeparators_SendsOneEscapedProjectParameter()
    {
        Uri project = new("https://api.freeagent.com/v2/projects/1&per_page=1");

        await this.freeAgentClient.Tasks.GetAllByProjectUrlAsync(project);

        this.ShouldHaveOnlyQueryParameter("project", project.ToString());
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
        this.ShouldNotHaveQueryParameter("per_page");
    }

    [TestMethod]
    public async Task TimeslipsGetAllAsync_UpdatedSinceWithPositiveOffset_KeepsThePlusSign()
    {
        DateTimeOffset updatedSince = new(2024, 1, 15, 10, 30, 0, TimeSpan.FromHours(1));

        await this.freeAgentClient.Timeslips.GetAllAsync(updatedSince: updatedSince);

        this.ShouldHaveOnlyQueryParameter("updated_since", "2024-01-15T10:30:00.0000000+01:00");
    }

    [TestMethod]
    public async Task UsersGetAllUsersAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.Users.GetAllUsersAsync(view: HostileQueryValue);

        this.ShouldHaveOnlyQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task InvoicesGetAllAsync_ViewAndSortWithReservedCharacters_SendsOneEscapedParameterEach()
    {
        await this.freeAgentClient.Invoices.GetAllAsync(view: HostileQueryValue, sort: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("view", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("sort", HostileQueryValue);
        this.ShouldNotHaveQueryParameter("per_page");
    }

    [TestMethod]
    public async Task RecurringInvoicesGetAllAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.RecurringInvoices.GetAllAsync(view: HostileQueryValue);

        this.ShouldHaveOnlyQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task EstimatesGetAllByStatusAsync_StatusWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.Estimates.GetAllByStatusAsync(HostileQueryValue);

        this.ShouldHaveOnlyQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task CreditNotesGetAllAsync_ViewAndSortWithReservedCharacters_SendsOneEscapedParameterEach()
    {
        await this.freeAgentClient.CreditNotes.GetAllAsync(view: HostileQueryValue, sort: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("view", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("sort", HostileQueryValue);
        this.ShouldNotHaveQueryParameter("per_page");
    }

    [TestMethod]
    public async Task NotesGetAllByProjectUrlAsync_ProjectUrlWithQuerySeparators_SendsOneEscapedProjectParameter()
    {
        Uri project = new("https://api.freeagent.com/v2/projects/1&per_page=1");

        await this.freeAgentClient.Notes.GetAllByProjectUrlAsync(project);

        this.ShouldHaveOnlyQueryParameter("project", project.ToString());
    }

    [TestMethod]
    public async Task NotesGetAllByContactUrlAsync_ContactUrlWithQuerySeparators_SendsOneEscapedContactParameter()
    {
        Uri contact = new("https://api.freeagent.com/v2/contacts/1&per_page=1");

        await this.freeAgentClient.Notes.GetAllByContactUrlAsync(contact);

        this.ShouldHaveOnlyQueryParameter("contact", contact.ToString());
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

        this.ShouldHaveOnlyQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task BankTransactionsGetAllAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        Uri bankAccount = new("https://api.freeagent.com/v2/bank_accounts/1");

        await this.freeAgentClient.BankTransactions.GetAllAsync(bankAccount, view: HostileQueryValue);

        this.ShouldHaveSingleQueryParameter("view", HostileQueryValue);
        this.ShouldHaveSingleQueryParameter("bank_account", bankAccount.ToString());
        this.ShouldNotHaveQueryParameter("per_page");
    }

    [TestMethod]
    public async Task BillsGetAllAsync_ViewWithReservedCharacters_SendsOneEscapedViewParameter()
    {
        await this.freeAgentClient.Bills.GetAllAsync(view: HostileQueryValue);

        this.ShouldHaveOnlyQueryParameter("view", HostileQueryValue);
    }

    [TestMethod]
    public async Task MileagesGetAllAsync_UserWithReservedCharacters_SendsOneEscapedUserParameter()
    {
        await this.freeAgentClient.Mileages.GetAllAsync(userId: HostileQueryValue);

        this.ShouldHaveOnlyQueryParameter("user", HostileQueryValue);
    }

    [TestMethod]
    public async Task MileagesGetAllAsync_UserUrl_SendsTheUrlAsOneEscapedValue()
    {
        const string user = "https://api.freeagent.com/v2/users/1";

        await this.freeAgentClient.Mileages.GetAllAsync(userId: user);

        this.messageHandler.LastRequest!.RequestUri!.Query.ShouldBe("?user=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fusers%2F1");
        this.ShouldHaveOnlyQueryParameter("user", user);
    }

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

    private void ShouldNotHaveQueryParameter(string name)
    {
        this.LastQuery().GetValues(name).ShouldBeNull();
    }

    private void ShouldHaveOnlyQueryParameter(string name, string expectedValue)
    {
        NameValueCollection query = this.LastQuery();
        query.AllKeys.ShouldBe([name]);
        query.GetValues(name).ShouldBe([expectedValue]);
    }
}

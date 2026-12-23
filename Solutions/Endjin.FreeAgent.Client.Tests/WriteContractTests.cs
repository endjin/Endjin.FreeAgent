// <copyright file="WriteContractTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;

using Endjin.FreeAgent.Domain;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Sends the examples in the FreeAgent docs through the client, and compares the requests with the examples. The
/// expected names and values come from the docs and not from the SDK, so a wrong name in the SDK makes a test fail.
/// </summary>
[TestClass]
public class WriteContractTests
{
    private readonly CapturingHandler handler = new();
    private MemoryCache cache = null!;
    private HttpClient httpClient = null!;
    private FreeAgentClient client = null!;

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.httpClient = new HttpClient(this.handler, false);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);
        this.client = new FreeAgentClient(new FreeAgentOptionsBuilder().Build(), this.cache, factory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(this.client, factory).ConfigureAwait(false);
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.httpClient.Dispose();
        this.handler.Dispose();
        this.cache.Dispose();
    }

    [TestMethod]
    [DataRow("BankAccounts", "bank_accounts", "bank_account", typeof(BankAccount))]
    [DataRow("BankTransactionExplanations", "bank_transaction_explanations", "bank_transaction_explanation", typeof(BankTransactionExplanation))]
    [DataRow("Bills", "bills", "bill", typeof(Bill))]
    [DataRow("Contacts", "contacts", "contact", typeof(Contact))]
    [DataRow("CreditNotes", "credit_notes", "credit_note", typeof(CreditNote))]
    [DataRow("Estimates", "estimates", "estimate", typeof(Estimate))]
    [DataRow("Expenses", "expenses", "expense", typeof(Expense))]
    [DataRow("Invoices", "invoices", "invoice", typeof(Invoice))]
    [DataRow("JournalSets", "journal_sets", "journal_set", typeof(JournalSet))]
    [DataRow("PriceListItems", "price_list_items", "price_list_item", typeof(PriceListItem))]
    [DataRow("Projects", "projects", "project", typeof(Project))]
    [DataRow("Properties", "properties", "property", typeof(Property))]
    [DataRow("SalesTaxPeriods", "sales_tax_periods", "sales_tax_period", typeof(SalesTaxPeriod))]
    [DataRow("Tasks", "tasks", "task", typeof(TaskItem))]
    [DataRow("Timeslips", "timeslips", "timeslip", typeof(Timeslip))]
    [DataRow("Users", "users", "user", typeof(User))]
    public async Task CreateAsync_DocumentedExample_IsSentAsDocumented(string service, string page, string root, Type type)
    {
        // Arrange
        string markdown = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "docs", page + ".md"))).ReplaceLineEndings("\n");
        int start = markdown.IndexOf($"GET https://api.freeagent.com/v2/{page}/:id\n", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(-1);
        int json = markdown.IndexOf("```json\n", start, StringComparison.Ordinal) + "```json\n".Length;
        using JsonDocument example = JsonDocument.Parse(markdown[json..markdown.IndexOf("```", json, StringComparison.Ordinal)], new JsonDocumentOptions { AllowTrailingCommas = true });
        JsonElement expected = example.RootElement.GetProperty(root);
        object resource = expected.Deserialize(type, SharedJsonOptions.Instance)!;
        object target = typeof(FreeAgentClient).GetProperty(service)!.GetValue(this.client)!;
        MethodInfo create = target.GetType().GetMethod("CreateAsync", [type, typeof(CancellationToken)])!;

        // Act
        try
        {
            await (Task)create.Invoke(target, [resource, CancellationToken.None])!;
        }
        catch (JsonException)
        {
            // The empty answer lacks the required properties of some resources. Only the request matters here.
        }

        // Assert
        this.handler.Method.ShouldBe(HttpMethod.Post);
        this.handler.PathAndQuery.ShouldBe(page == "tasks" ? "/v2/tasks?project=1" : $"/v2/{page}");
        using JsonDocument body = JsonDocument.Parse(this.handler.Body!);
        body.RootElement.EnumerateObject().Select(x => x.Name).ShouldBe([root]);
        List<string> problems = [];
        DocumentationVerificationTests.Compare(expected, body.RootElement.GetProperty(root), "$", problems);
        problems.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task ListFilters_AreSentAsDocumented()
    {
        await this.client.CreditNotes.GetAllByStatusAsync("open");
        this.handler.PathAndQuery.ShouldBe("/v2/credit_notes?view=open&per_page=100");
        await this.client.CreditNotes.GetAllByContactAsync(new Uri("https://api.freeagent.com/v2/contacts/1"));
        this.handler.PathAndQuery.ShouldBe("/v2/credit_notes?contact=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fcontacts%2F1&per_page=100");
        await this.client.CreditNotes.GetAllByProjectAsync(new Uri("https://api.freeagent.com/v2/projects/1"));
        this.handler.PathAndQuery.ShouldBe("/v2/credit_notes?project=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fprojects%2F1&per_page=100");
        await this.client.BankFeeds.GetAllAsync();
        this.handler.PathAndQuery.ShouldBe("/v2/bank_feeds?per_page=100");
        await this.client.RecurringInvoices.GetAllAsync("active");
        this.handler.PathAndQuery.ShouldBe("/v2/recurring_invoices?view=active&per_page=100");
        await this.client.RecurringInvoices.GetAllByContactAsync(new Uri("https://api.freeagent.com/v2/contacts/1"));
        this.handler.PathAndQuery.ShouldBe("/v2/recurring_invoices?contact=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fcontacts%2F1&per_page=100");
    }

    [TestMethod]
    public async Task EmailsAndReports_AreSentAsDocumented()
    {
        InvoiceEmail email = new() { To = "a@example.com", Subject = "s", Body = "b" };
        await this.client.Invoices.SendEmailAsync("1", email);
        this.handler.PathAndQuery.ShouldBe("/v2/invoices/1/send_email");
        this.handler.Body.ShouldBe("""{"invoice":{"email":{"to":"a@example.com","subject":"s","body":"b"}}}""");

        await this.client.CreditNotes.SendEmailAsync("1", email);
        this.handler.PathAndQuery.ShouldBe("/v2/credit_notes/1/send_email");
        this.handler.Body.ShouldBe("""{"credit_note":{"email":{"to":"a@example.com","subject":"s","body":"b"}}}""");

        await this.client.CashFlowReports.GetAsync(new DateOnly(2019, 7, 1), new DateOnly(2019, 9, 30));
        this.handler.PathAndQuery.ShouldBe("/v2/cashflow?from_date=2019-07-01&to_date=2019-09-30");
    }

    /// <summary>
    /// Records the last request, and answers it with an empty resource under every root name that the tests use.
    /// </summary>
    private sealed class CapturingHandler : HttpMessageHandler
    {
        private static readonly string Answer = "{" + string.Join(",", ((string[])
        [
            "bank_account", "bank_transaction_explanation", "bill", "contact", "credit_note", "estimate", "expense", "invoice", "journal_set",
            "price_list_item", "project", "property", "sales_tax_period", "task", "timeslip", "user", "cashflow",
        ]).Select(x => $"\"{x}\":{{}}")) + "}";

        public HttpMethod? Method { get; private set; }

        public string? PathAndQuery { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Method = request.Method;
            this.PathAndQuery = request.RequestUri!.PathAndQuery;
            this.Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer, Encoding.UTF8, "application/json") };
        }
    }
}

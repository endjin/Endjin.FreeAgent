// <copyright file="ItemCollectionWriteTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks the request bodies sent for records with nested item collections. An empty collection is left
/// out, because FreeAgent might read an empty item array as a request to remove every item.
/// </summary>
/// <remarks>
/// The expected bodies for a fetch-then-update and for a create with items are the bodies the client sent at
/// b85e018, before missing collections were read as empty.
/// </remarks>
[TestClass]
public class ItemCollectionWriteTests
{
    private const string BillUrl = "https://api.freeagent.com/v2/bills/1";
    private const string EstimateUrl = "https://api.freeagent.com/v2/estimates/1";
    private const string JournalSetUrl = "https://api.freeagent.com/v2/journal_sets/1";
    private const string JournalEntryJson = """{"category":"https://api.freeagent.com/v2/categories/1","debit_value":1.0,"description":"I"}""";

    [TestMethod]
    public async Task BillsUpdateAsync_FetchedWithoutItems_OmitsBillItems()
    {
        string body = await WriteBody(
            $$$"""{"bill":{"url":"{{{BillUrl}}}","reference":"R"}}""",
            async (client, cache) =>
            {
                Bills bills = new(client, cache);
                Bill bill = await bills.GetByIdAsync("1").ConfigureAwait(false);
                await bills.UpdateAsync("1", bill with { Reference = "S" }).ConfigureAwait(false);
            }).ConfigureAwait(false);

        body.ShouldBe($$$"""{"bill":{"url":"{{{BillUrl}}}","reference":"S"}}""");
    }

    [TestMethod]
    public async Task BillsUpdateAsync_FetchedWithEmptyItems_OmitsBillItems()
    {
        string body = await WriteBody(
            $$$"""{"bill":{"url":"{{{BillUrl}}}","reference":"R","bill_items":[]}}""",
            async (client, cache) =>
            {
                Bills bills = new(client, cache);
                await bills.UpdateAsync("1", await bills.GetByIdAsync("1").ConfigureAwait(false)).ConfigureAwait(false);
            }).ConfigureAwait(false);

        body.ShouldBe($$$"""{"bill":{"url":"{{{BillUrl}}}","reference":"R"}}""");
    }

    [TestMethod]
    public async Task BillsUpdateAsync_FetchedWithItems_SendsBillItems()
    {
        string body = await WriteBody(
            $$$"""{"bill":{"url":"{{{BillUrl}}}","reference":"R","bill_items":[{"description":"I"}]}}""",
            async (client, cache) =>
            {
                Bills bills = new(client, cache);
                await bills.UpdateAsync("1", await bills.GetByIdAsync("1").ConfigureAwait(false)).ConfigureAwait(false);
            }).ConfigureAwait(false);

        body.ShouldBe($$$"""{"bill":{"url":"{{{BillUrl}}}","reference":"R","bill_items":[{"description":"I"}]}}""");
    }

    [TestMethod]
    public async Task BillsCreateAsync_WithItems_SendsBillItems()
    {
        string body = await WriteBody(
            $$$"""{"bill":{"url":"{{{BillUrl}}}"}}""",
            (client, cache) => new Bills(client, cache).CreateAsync(new Bill { Reference = "R", BillItems = [new BillItem { Description = "I" }] })).ConfigureAwait(false);

        body.ShouldBe("""{"bill":{"reference":"R","bill_items":[{"description":"I"}]}}""");
    }

    [TestMethod]
    public async Task BillsCreateAsync_WithoutItems_OmitsBillItems()
    {
        string body = await WriteBody(
            $$$"""{"bill":{"url":"{{{BillUrl}}}"}}""",
            (client, cache) => new Bills(client, cache).CreateAsync(new Bill { Reference = "R" })).ConfigureAwait(false);

        body.ShouldBe("""{"bill":{"reference":"R"}}""");
    }

    [TestMethod]
    public async Task EstimatesUpdateAsync_FetchedWithoutItems_OmitsEstimateItems()
    {
        string body = await WriteBody(
            $$$"""{"estimate":{"url":"{{{EstimateUrl}}}","reference":"R"}}""",
            async (client, cache) =>
            {
                Estimates estimates = new(client, cache);
                await estimates.UpdateAsync("1", await estimates.GetByIdAsync("1").ConfigureAwait(false)).ConfigureAwait(false);
            }).ConfigureAwait(false);

        body.ShouldBe($$$"""{"estimate":{"url":"{{{EstimateUrl}}}","reference":"R"}}""");
    }

    [TestMethod]
    public async Task EstimatesUpdateAsync_FetchedWithItems_SendsEstimateItems()
    {
        string body = await WriteBody(
            $$$"""{"estimate":{"url":"{{{EstimateUrl}}}","reference":"R","estimate_items":[{"description":"I"}]}}""",
            async (client, cache) =>
            {
                Estimates estimates = new(client, cache);
                await estimates.UpdateAsync("1", await estimates.GetByIdAsync("1").ConfigureAwait(false)).ConfigureAwait(false);
            }).ConfigureAwait(false);

        body.ShouldBe($$$"""{"estimate":{"url":"{{{EstimateUrl}}}","reference":"R","estimate_items":[{"description":"I"}]}}""");
    }

    [TestMethod]
    public async Task EstimatesCreateAsync_WithItems_SendsEstimateItems()
    {
        string body = await WriteBody(
            $$$"""{"estimate":{"url":"{{{EstimateUrl}}}"}}""",
            (client, cache) => new Estimates(client, cache).CreateAsync(new Estimate { Reference = "R", EstimateItems = [new EstimateItem { Description = "I" }] })).ConfigureAwait(false);

        body.ShouldBe("""{"estimate":{"reference":"R","estimate_items":[{"description":"I"}]}}""");
    }

    [TestMethod]
    public async Task EstimatesCreateAsync_WithoutItems_OmitsEstimateItems()
    {
        string body = await WriteBody(
            $$$"""{"estimate":{"url":"{{{EstimateUrl}}}"}}""",
            (client, cache) => new Estimates(client, cache).CreateAsync(new Estimate { Reference = "R" })).ConfigureAwait(false);

        body.ShouldBe("""{"estimate":{"reference":"R"}}""");
    }

    [TestMethod]
    public async Task JournalSetsUpdateAsync_FetchedWithoutEntries_OmitsJournalEntries()
    {
        string body = await WriteBody(
            $$$"""{"journal_set":{"url":"{{{JournalSetUrl}}}","description":"R"}}""",
            async (client, cache) =>
            {
                JournalSets journalSets = new(client, cache);
                await journalSets.UpdateAsync("1", await journalSets.GetByIdAsync("1").ConfigureAwait(false)).ConfigureAwait(false);
            }).ConfigureAwait(false);

        body.ShouldBe($$$"""{"journal_set":{"url":"{{{JournalSetUrl}}}","description":"R"}}""");
    }

    [TestMethod]
    public async Task JournalSetsUpdateAsync_FetchedWithNullEntries_OmitsJournalEntries()
    {
        string body = await WriteBody(
            $$$"""{"journal_set":{"url":"{{{JournalSetUrl}}}","description":"R","journal_entries":null}}""",
            async (client, cache) =>
            {
                JournalSets journalSets = new(client, cache);
                await journalSets.UpdateAsync("1", await journalSets.GetByIdAsync("1").ConfigureAwait(false)).ConfigureAwait(false);
            }).ConfigureAwait(false);

        body.ShouldBe($$$"""{"journal_set":{"url":"{{{JournalSetUrl}}}","description":"R"}}""");
    }

    [TestMethod]
    public async Task JournalSetsUpdateAsync_FetchedWithEntries_SendsJournalEntries()
    {
        string body = await WriteBody(
            $$$"""{"journal_set":{"url":"{{{JournalSetUrl}}}","description":"R","journal_entries":[{{{JournalEntryJson}}}]}}""",
            async (client, cache) =>
            {
                JournalSets journalSets = new(client, cache);
                await journalSets.UpdateAsync("1", await journalSets.GetByIdAsync("1").ConfigureAwait(false)).ConfigureAwait(false);
            }).ConfigureAwait(false);

        body.ShouldBe($$$"""{"journal_set":{"url":"{{{JournalSetUrl}}}","description":"R","journal_entries":[{{{JournalEntryJson}}}]}}""");
    }

    [TestMethod]
    public async Task JournalSetsCreateAsync_WithEntries_SendsJournalEntries()
    {
        string body = await WriteBody(
            $$$"""{"journal_set":{"url":"{{{JournalSetUrl}}}","description":"R"}}""",
            (client, cache) => new JournalSets(client, cache).CreateAsync(new JournalSet
            {
                Description = "R",
                JournalEntries = [new JournalEntry { Category = new Uri("https://api.freeagent.com/v2/categories/1"), DebitValue = 1.0m, Description = "I" }],
            })).ConfigureAwait(false);

        body.ShouldBe($$$"""{"journal_set":{"description":"R","journal_entries":[{{{JournalEntryJson}}}]}}""");
    }

    [TestMethod]
    public async Task JournalSetsCreateAsync_WithoutEntries_OmitsJournalEntries()
    {
        string body = await WriteBody(
            $$$"""{"journal_set":{"url":"{{{JournalSetUrl}}}","description":"R"}}""",
            (client, cache) => new JournalSets(client, cache).CreateAsync(new JournalSet { Description = "R" })).ConfigureAwait(false);

        body.ShouldBe("""{"journal_set":{"description":"R"}}""");
    }

    [TestMethod]
    public void Serialize_EmptyItemCollections_OmitsThemWithBothSharedOptions()
    {
        // Arrange
        object[] records =
        [
            new Bill { Reference = "R", BillItems = [] },
            new Estimate { Reference = "R", EstimateItems = [] },
            new JournalSet { Description = "R", JournalEntries = [] },
            new Invoice { Reference = "R", InvoiceItems = [] },
            new CreditNote { Reference = "R", CreditNoteItems = [] },
        ];

        foreach (JsonSerializerOptions options in new[] { SharedJsonOptions.SourceGenOptions, SharedJsonOptions.Instance })
        {
            foreach (object record in records)
            {
                // Act
                string json = JsonSerializer.Serialize(record, record.GetType(), options);

                // Assert
                json.ShouldNotContain("_items", customMessage: json);
                json.ShouldNotContain("journal_entries", customMessage: json);
            }
        }
    }

    [TestMethod]
    public void Serialize_ItemCollectionsWithItems_WritesThemWithBothSharedOptions()
    {
        // Arrange
        object[] records =
        [
            new Invoice { Reference = "R", InvoiceItems = [new InvoiceItem { Description = "I" }] },
            new CreditNote { Reference = "R", CreditNoteItems = [new CreditNoteItem { Description = "I" }] },
        ];

        foreach (JsonSerializerOptions options in new[] { SharedJsonOptions.SourceGenOptions, SharedJsonOptions.Instance })
        {
            foreach (object record in records)
            {
                // Act
                string json = JsonSerializer.Serialize(record, record.GetType(), options);

                // Assert
                json.ShouldContain("_items\":[{\"description\":\"I\"", customMessage: json);
            }
        }
    }

    [TestMethod]
    public void EmptyItemCollections_CoversEveryCollectionOfDestroyableItems()
    {
        // Arrange: an item type with a _destroy property is a nested item that FreeAgent edits through its parent.
        List<(Type, string)> itemCollections = [.. typeof(Bill).Assembly.GetTypes()
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(property => ElementType(property.PropertyType) is Type element
                    && element.GetProperties().Any(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name == "_destroy"))
                .Select(property => (type, property.GetCustomAttribute<JsonPropertyNameAttribute>()!.Name)))];

        // Assert
        itemCollections.ShouldNotBeEmpty();
        itemCollections.ShouldAllBe(property => EmptyItemCollections.Properties.Contains(property));
    }

    private static Type? ElementType(Type type) =>
        type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type) && type.IsGenericType ? type.GetGenericArguments()[0] : null;

    private static async Task<string> WriteBody(string responseJson, Func<FreeAgentClient, MemoryCache, Task> act)
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        using TestHttpMessageHandler handler = new();
        using HttpClient httpClient = new(handler);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(httpClient);
        FreeAgentClient client = new(new FreeAgentOptionsBuilder().Build(), cache, factory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(client, factory).ConfigureAwait(false);
        handler.Response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(responseJson, Encoding.UTF8, "application/json") };

        await act(client, cache).ConfigureAwait(false);

        HttpRequestMessage write = handler.ReceivedRequests.Last(request => request.Method != HttpMethod.Get);
        return await write.Content!.ReadAsStringAsync().ConfigureAwait(false);
    }

    [TestMethod]
    public void JournalEntry_PartialUpdateAndDelete_SendOnlyWhatIsSet()
    {
        // Arrange
        Uri url = new("https://api.freeagent.com/v2/journal_entries/1");

        // Act and assert: the documented examples in Docs/journal_sets.md
        System.Text.Json.JsonSerializer.Serialize(new JournalEntry { Url = url, Destroy = true }, SharedJsonOptions.SourceGenOptions)
            .ShouldBe("""{"url":"https://api.freeagent.com/v2/journal_entries/1","_destroy":true}""");
        System.Text.Json.JsonSerializer.Serialize(new JournalEntry { Url = url, DebitValue = 5m }, SharedJsonOptions.SourceGenOptions)
            .ShouldBe("""{"url":"https://api.freeagent.com/v2/journal_entries/1","debit_value":5}""");
    }
}
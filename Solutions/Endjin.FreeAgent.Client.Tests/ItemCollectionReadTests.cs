// <copyright file="ItemCollectionReadTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections;
using System.Net;
using System.Text;
using System.Text.Json;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that a nested item collection that is missing or <c>null</c> in a response is read as an empty
/// collection, never <see langword="null"/> and never an error.
/// </summary>
[TestClass]
public class ItemCollectionReadTests
{
    /// <summary>
    /// Gets each record type with a nested item collection, its JSON name, and a function that reads the collection.
    /// </summary>
    public static IEnumerable<object[]> ItemCollections =>
    [
        [typeof(Bill), "bill_items", (Func<object, IEnumerable?>)(r => ((Bill)r).BillItems)],
        [typeof(CreditNote), "credit_note_items", (Func<object, IEnumerable?>)(r => ((CreditNote)r).CreditNoteItems)],
        [typeof(Estimate), "estimate_items", (Func<object, IEnumerable?>)(r => ((Estimate)r).EstimateItems)],
        [typeof(Invoice), "invoice_items", (Func<object, IEnumerable?>)(r => ((Invoice)r).InvoiceItems)],
        [typeof(JournalSet), "journal_entries", (Func<object, IEnumerable?>)(r => ((JournalSet)r).JournalEntries)],
        [typeof(RecurringInvoice), "invoice_items", (Func<object, IEnumerable?>)(r => ((RecurringInvoice)r).InvoiceItems)],
    ];

    [TestMethod]
    [DynamicData(nameof(ItemCollections))]
    public void Deserialize_ItemCollectionMissing_ReadsAnEmptyCollection(Type type, string jsonName, Func<object, IEnumerable?> items)
    {
        foreach (JsonSerializerOptions options in new[] { SharedJsonOptions.SourceGenOptions, SharedJsonOptions.Instance })
        {
            // Act
            object record = JsonSerializer.Deserialize("""{"reference":"R","description":"R"}""", type, options)!;

            // Assert
            items(record).ShouldNotBeNull($"{type.Name}.{jsonName}");
            items(record)!.Cast<object>().ShouldBeEmpty();
        }
    }

    [TestMethod]
    [DynamicData(nameof(ItemCollections))]
    public void Deserialize_ItemCollectionNull_ReadsAnEmptyCollection(Type type, string jsonName, Func<object, IEnumerable?> items)
    {
        foreach (JsonSerializerOptions options in new[] { SharedJsonOptions.SourceGenOptions, SharedJsonOptions.Instance })
        {
            // Act
            object record = JsonSerializer.Deserialize($$"""{"reference":"R","description":"R","{{jsonName}}":null}""", type, options)!;

            // Assert
            items(record).ShouldNotBeNull($"{type.Name}.{jsonName}");
            items(record)!.Cast<object>().ShouldBeEmpty();
        }
    }

    [TestMethod]
    [DynamicData(nameof(ItemCollections))]
    public void Deserialize_ItemCollectionWithAnItem_ReadsTheItem(Type type, string jsonName, Func<object, IEnumerable?> items)
    {
        foreach (JsonSerializerOptions options in new[] { SharedJsonOptions.SourceGenOptions, SharedJsonOptions.Instance })
        {
            // Act
            object record = JsonSerializer.Deserialize($$"""{"reference":"R","description":"R","{{jsonName}}":[{"description":"I","category":"https://api.freeagent.com/v2/categories/1","debit_value":1.0}]}""", type, options)!;

            // Assert
            items(record)!.Cast<object>().Count().ShouldBe(1, $"{type.Name}.{jsonName}");
        }
    }

    [TestMethod]
    public void Construct_ItemCollectionSetToNull_IsEmpty()
    {
        // Act
        Invoice invoice = new() { InvoiceItems = null! };
        CreditNote creditNote = new() { CreditNoteItems = null! };
        RecurringInvoice recurringInvoice = new() { InvoiceItems = null! };

        // Assert
        invoice.InvoiceItems.ShouldBeEmpty();
        creditNote.CreditNoteItems.ShouldBeEmpty();
        recurringInvoice.InvoiceItems.ShouldBeEmpty();
        new Invoice().InvoiceItems.ShouldBeEmpty();
        new CreditNote().CreditNoteItems.ShouldBeEmpty();
        new RecurringInvoice().InvoiceItems.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task BillsUpdateAsync_FetchedWithNullItems_ReadsThemAsEmptyAndOmitsThem()
    {
        // Arrange
        using MemoryCache cache = new(new MemoryCacheOptions());
        using TestHttpMessageHandler handler = new();
        using HttpClient httpClient = new(handler);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(httpClient);
        FreeAgentClient client = new(new FreeAgentOptionsBuilder().Build(), cache, factory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(client, factory).ConfigureAwait(false);
        handler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"bill":{"url":"https://api.freeagent.com/v2/bills/1","reference":"R","bill_items":null}}""", Encoding.UTF8, "application/json"),
        };
        Bills bills = new(client, cache);

        // Act
        Bill bill = await bills.GetByIdAsync("1").ConfigureAwait(false);
        await bills.UpdateAsync("1", bill).ConfigureAwait(false);

        // Assert
        bill.BillItems.IsDefault.ShouldBeFalse();
        bill.BillItems.ShouldBeEmpty();
        HttpRequestMessage write = handler.ReceivedRequests.Last(request => request.Method != HttpMethod.Get);
        (await write.Content!.ReadAsStringAsync().ConfigureAwait(false)).ShouldBe("""{"bill":{"url":"https://api.freeagent.com/v2/bills/1","reference":"R"}}""");
    }
}

// <copyright file="PartialUpdateTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

[TestClass]
public class PartialUpdateTests
{
    [TestMethod]
    public void Create_ForeignCurrencyExpense_DoesNotSendTheOldConvertedValue()
    {
        // Arrange
        Expense original = Read<Expense>("""{"url":"https://api.freeagent.com/v2/expenses/1","currency":"USD","gross_value":"-10.00","native_gross_value":"-8.00"}""");

        // Act and assert
        Body("expense", original, original with { GrossValue = -20m }).ShouldBe("""{"expense":{"gross_value":-20}}""");
    }

    [TestMethod]
    public void Create_ValueRemoved_SendsNull()
    {
        // Arrange
        Project original = Read<Project>("""{"name":"Build","contact":"https://api.freeagent.com/v2/contacts/1","status":"Active","currency":"GBP","budget_units":"Hours","ends_on":"2026-01-31"}""");

        // Act and assert
        Body("project", original, original with { EndsOn = null, Name = "Test" }).ShouldBe("""{"project":{"name":"Test","ends_on":null}}""");
    }

    [TestMethod]
    public void Create_NothingChanged_ReturnsNull()
    {
        // Arrange
        Invoice original = Read<Invoice>("""{"reference":"1","invoice_items":[{"description":"a","price":"1.0"}]}""");

        // Act and assert
        ResourceChanges.Create("invoice", original, original with { InvoiceItems = [.. original.InvoiceItems] }).ShouldBeNull();
    }

    [TestMethod]
    public void Create_Items_AreSentIfTheyChangeAndCannotBeLeftOut()
    {
        // Arrange
        Invoice original = Read<Invoice>("""{"reference":"1","invoice_items":[{"url":"https://api.freeagent.com/v2/invoice_items/1","description":"a"}]}""");

        // Act and assert
        Body("invoice", original, original with { InvoiceItems = [original.InvoiceItems[0] with { Description = "b" }] })
            .ShouldBe("""{"invoice":{"invoice_items":[{"url":"https://api.freeagent.com/v2/invoice_items/1","description":"b"}]}}""");
        Should.Throw<ArgumentException>(() => ResourceChanges.Create("invoice", original, original with { InvoiceItems = [] }));
    }

    [TestMethod]
    public void Create_TrackingGroupLabelsEmptied_SendsAnEmptyList() =>
        Body("expense", new Expense(), new Expense { TrackingGroupLabels = [] }).ShouldBe("""{"expense":{"tracking_group_labels":[]}}""");

    [TestMethod]
    public void CategoryUpdateRequest_WithoutADescription_DoesNotBlankIt() =>
        JsonSerializer.Serialize(new CategoryUpdateRequest { AllowableForTax = true }, SharedJsonOptions.SourceGenOptions).ShouldBe("""{"allowable_for_tax":true}""");

    [TestMethod]
    public async Task UpdateAsync_SendsOnlyTheChangesAndNoRequestWithoutThem()
    {
        // Arrange
        using MemoryCache cache = new(new MemoryCacheOptions());
        using TestHttpMessageHandler handler = new()
        {
            Response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"expense":{"description":"new"}}""", Encoding.UTF8, "application/json") },
        };
        using HttpClient httpClient = new(handler);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(httpClient);
        FreeAgentClient client = new(new FreeAgentOptionsBuilder().Build(), cache, factory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(client, factory);
        Expense original = new() { Description = "old", ReceiptReference = "7" };

        // Act
        Expense result = await client.Expenses.UpdateAsync("1", original, original with { Description = "new" });

        // Assert
        result.Description.ShouldBe("new");
        HttpRequestMessage request = handler.LastRequest!;
        request.Method.ShouldBe(HttpMethod.Put);
        request.RequestUri!.AbsolutePath.ShouldBe("/v2/expenses/1");
        (await request.Content!.ReadAsStringAsync()).ShouldBe("""{"expense":{"description":"new"}}""");

        await client.Expenses.UpdateAsync("1", original, original);
        handler.LastRequest!.Method.ShouldBe(HttpMethod.Get);
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, SharedJsonOptions.Instance)!;

    private static string? Body<T>(string root, T original, T updated)
    {
        JsonObject? changes = ResourceChanges.Create(root, original, updated);
        return changes is null ? null : JsonSerializer.Serialize(changes, SharedJsonOptions.SourceGenOptions);
    }
}

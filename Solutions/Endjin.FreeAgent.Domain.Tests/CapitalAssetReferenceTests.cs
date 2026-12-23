// <copyright file="CapitalAssetReferenceTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Endjin.FreeAgent.Domain.Tests;

[TestClass]
public class CapitalAssetReferenceTests
{
    private static readonly Uri Asset = new("https://api.freeagent.com/v2/capital_assets/1");

    [TestMethod]
    public void Response_ContainsTheUrl_WhichConvertsToAUri()
    {
        // Act
        Expense expense = JsonSerializer.Deserialize<Expense>("""{"capital_asset":"https://api.freeagent.com/v2/capital_assets/1"}""")!;

        // Assert
        Uri? url = expense.CapitalAsset;
        url.ShouldBe(Asset);
        JsonSerializer.Serialize(new BillItem { CapitalAsset = Asset }).ShouldContain("\"capital_asset\":\"https://api.freeagent.com/v2/capital_assets/1\"");
    }

    [TestMethod]
    public void Request_WithADepreciationProfile_HasTheDocumentedForm()
    {
        // Arrange
        CapitalAssetReference asset = new() { DepreciationProfile = new() { Method = "straight_line", AssetLifeYears = 10, Frequency = "annually" } };
        const string expected = """{"depreciation_profile":{"method":"straight_line","asset_life_years":10,"frequency":"annually"}}""";

        // Act and assert
        CapitalAssetJson(new Expense { CapitalAsset = asset }).ShouldBe(expected);
        CapitalAssetJson(new BillItem { CapitalAsset = asset }).ShouldBe(expected);
        CapitalAssetJson(new BankTransactionExplanation { CapitalAsset = asset }).ShouldBe(expected);
        JsonSerializer.Deserialize<CapitalAssetReference>(expected).ShouldBe(asset);
    }

    [TestMethod]
    public void Null_IsNotSent()
    {
        // Act and assert
        JsonSerializer.Serialize(new Expense()).ShouldNotContain("capital_asset");
        JsonSerializer.Deserialize<Expense>("""{"capital_asset":null}""")!.CapitalAsset.ShouldBeNull();
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<Expense>("""{"capital_asset":5}"""));
    }

    [TestMethod]
    public void BankTransactionExplanation_ReadsTheReviewLockAndTransferAttributes()
    {
        // Act
        BankTransactionExplanation explanation = JsonSerializer.Deserialize<BankTransactionExplanation>(
            """
            {"marked_for_review":true,"is_locked":true,"locked_attributes":["dated_on","gross_value"],"locked_reason":"The VAT return is filed",
             "linked_transfer_explanation":"https://api.freeagent.com/v2/bank_transaction_explanation/125",
             "linked_transfer_account":"https://api.freeagent.com/v2/bank_accounts/2"}
            """)!;

        // Assert
        explanation.MarkedForReview.ShouldBe(true);
        explanation.IsLocked.ShouldBe(true);
        explanation.LockedAttributes.ShouldBe(["dated_on", "gross_value"]);
        explanation.LockedReason.ShouldBe("The VAT return is filed");
        explanation.LinkedTransferExplanation.ShouldBe(new Uri("https://api.freeagent.com/v2/bank_transaction_explanation/125"));
        explanation.LinkedTransferAccount.ShouldBe(new Uri("https://api.freeagent.com/v2/bank_accounts/2"));
    }

    private static string CapitalAssetJson<T>(T value)
    {
        // The client's options, which leave out null values.
        JsonSerializerOptions options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(value, options));
        return document.RootElement.GetProperty("capital_asset").GetRawText();
    }
}

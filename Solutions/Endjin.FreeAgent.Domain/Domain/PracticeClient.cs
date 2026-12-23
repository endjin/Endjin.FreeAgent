// <copyright file="PracticeClient.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents a client company of an accountancy practice.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/accountancy_practice_api">the FreeAgent API documentation</see>.
/// </remarks>
public record PracticeClient
{
    /// <summary>
    /// Gets the identifier of the client. Only in a list with minimal data.
    /// </summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Id { get; init; }

    /// <summary>
    /// Gets the name of the client.
    /// </summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the subdomain of the client, which <c>FreeAgentClient.ForClientCompany</c> needs.
    /// </summary>
    [JsonPropertyName("subdomain")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subdomain { get; init; }

    /// <summary>
    /// Gets the URI of the company.
    /// </summary>
    [JsonPropertyName("url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the URI of the account manager.
    /// </summary>
    [JsonPropertyName("account_manager")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? AccountManager { get; init; }

    /// <summary>
    /// Gets the type of company, such as <c>UkLimitedCompany</c>.
    /// </summary>
    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the status of the licence, such as <c>Active Licence</c>.
    /// </summary>
    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; init; }

    /// <summary>
    /// Gets the first line of the address.
    /// </summary>
    [JsonPropertyName("address1")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Address1 { get; init; }

    /// <summary>
    /// Gets the second line of the address.
    /// </summary>
    [JsonPropertyName("address2")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Address2 { get; init; }

    /// <summary>
    /// Gets the third line of the address.
    /// </summary>
    [JsonPropertyName("address3")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Address3 { get; init; }

    /// <summary>
    /// Gets the town.
    /// </summary>
    [JsonPropertyName("town")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Town { get; init; }

    /// <summary>
    /// Gets the region.
    /// </summary>
    [JsonPropertyName("region")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Region { get; init; }

    /// <summary>
    /// Gets the postcode.
    /// </summary>
    [JsonPropertyName("postcode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Postcode { get; init; }

    /// <summary>
    /// Gets the country.
    /// </summary>
    [JsonPropertyName("country")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Country { get; init; }

    /// <summary>
    /// Gets the email address of the client.
    /// </summary>
    [JsonPropertyName("contact_email")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ContactEmail { get; init; }

    /// <summary>
    /// Gets the telephone number of the client.
    /// </summary>
    [JsonPropertyName("contact_phone")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ContactPhone { get; init; }

    /// <summary>
    /// Gets the website of the client.
    /// </summary>
    [JsonPropertyName("website")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Website { get; init; }

    /// <summary>
    /// Gets the company registration number.
    /// </summary>
    [JsonPropertyName("company_registration_number")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CompanyRegistrationNumber { get; init; }

    /// <summary>
    /// Gets the date when the company started.
    /// </summary>
    [JsonPropertyName("company_start_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? CompanyStartDate { get; init; }

    /// <summary>
    /// Gets the end of the first accounting year.
    /// </summary>
    [JsonPropertyName("first_accounting_year_end")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? FirstAccountingYearEnd { get; init; }

    /// <summary>
    /// Gets the date when the company started to use FreeAgent.
    /// </summary>
    [JsonPropertyName("freeagent_start_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? FreeagentStartDate { get; init; }

    /// <summary>
    /// Gets a value indicating whether the Construction Industry Scheme is enabled.
    /// </summary>
    [JsonPropertyName("cis_enabled")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CisEnabled { get; init; }

    /// <summary>
    /// Gets the name of the sales tax, such as <c>VAT</c>.
    /// </summary>
    [JsonPropertyName("sales_tax_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SalesTaxName { get; init; }

    /// <summary>
    /// Gets the sales tax registration number.
    /// </summary>
    [JsonPropertyName("sales_tax_registration_number")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SalesTaxRegistrationNumber { get; init; }

    /// <summary>
    /// Gets the sales tax registration status, such as <c>Registered</c>.
    /// </summary>
    [JsonPropertyName("sales_tax_registration_status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SalesTaxRegistrationStatus { get; init; }

    /// <summary>
    /// Gets the date of the sales tax registration.
    /// </summary>
    [JsonPropertyName("sales_tax_effective_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? SalesTaxEffectiveDate { get; init; }

    /// <summary>
    /// Gets a value indicating whether the sales tax is a value added tax.
    /// </summary>
    [JsonPropertyName("sales_tax_is_value_added")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SalesTaxIsValueAdded { get; init; }

    /// <summary>
    /// Gets the VAT accounting basis at first, such as <c>Cash</c>.
    /// </summary>
    [JsonPropertyName("initial_vat_basis")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InitialVatBasis { get; init; }

    /// <summary>
    /// Gets the VAT flat rate scheme type.
    /// </summary>
    [JsonPropertyName("vat_frs_type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VatFrsType { get; init; }

    /// <summary>
    /// Gets a value indicating whether EC VAT reporting is enabled.
    /// </summary>
    [JsonPropertyName("ec_vat_reporting_enabled")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? EcVatReportingEnabled { get; init; }

    /// <summary>
    /// Gets the owner of the account.
    /// </summary>
    [JsonPropertyName("account_owner")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PracticeClientAccountOwner? AccountOwner { get; init; }

    /// <summary>
    /// Gets when the client was created.
    /// </summary>
    [JsonPropertyName("created_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>
    /// Gets when the client was last updated.
    /// </summary>
    [JsonPropertyName("updated_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? UpdatedAt { get; init; }
}

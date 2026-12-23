// <copyright file="IncomeTaxCalculation.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents a tax calculation from HMRC for a tax year under Making Tax Digital.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/mtd_income_tax_returns">the FreeAgent API documentation</see>.
/// </remarks>
public record IncomeTaxCalculation
{
    /// <summary>
    /// Gets the kind of calculation. <c>in_year</c> is an estimate; the other values are part of finalising the tax year.
    /// </summary>
    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the status: <c>partial</c>, <c>complete</c>, <c>errored</c> or <c>archived</c>.
    /// </summary>
    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; init; }

    /// <summary>
    /// Gets when HMRC made the calculation.
    /// </summary>
    [JsonPropertyName("timestamp")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? Timestamp { get; init; }

    /// <summary>
    /// Gets the total income tax and National Insurance contributions due.
    /// </summary>
    [JsonPropertyName("total_income_tax_and_nics_due")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TotalIncomeTaxAndNicsDue { get; init; }

    /// <summary>
    /// Gets the number of error messages from HMRC.
    /// </summary>
    [JsonPropertyName("error_count")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ErrorCount { get; init; }

    /// <summary>
    /// Gets the messages from HMRC.
    /// </summary>
    [JsonPropertyName("messages")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<IncomeTaxCalculationMessage>? Messages { get; init; }
}

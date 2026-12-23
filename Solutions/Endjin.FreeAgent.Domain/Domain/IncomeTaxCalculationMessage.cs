// <copyright file="IncomeTaxCalculationMessage.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents a message from HMRC about a tax calculation.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/mtd_income_tax_returns">the FreeAgent API documentation</see>.
/// </remarks>
public record IncomeTaxCalculationMessage
{
    /// <summary>
    /// Gets the identifier that HMRC gives the message.
    /// </summary>
    [JsonPropertyName("hmrc_reference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HmrcReference { get; init; }

    /// <summary>
    /// Gets the severity: <c>info</c>, <c>warning</c> or <c>error</c>.
    /// </summary>
    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the message.
    /// </summary>
    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; init; }
}

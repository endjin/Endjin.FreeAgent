// <copyright file="VatReturnBreakdown.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the boxes of a VAT return.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/vat_returns">the FreeAgent API documentation</see>.
/// </remarks>
public record VatReturnBreakdown
{
    /// <summary>
    /// Gets the title of the breakdown.
    /// </summary>
    [JsonPropertyName("title")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; init; }

    /// <summary>
    /// Gets the rows, one for each box.
    /// </summary>
    [JsonPropertyName("rows")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<VatReturnBreakdownRow>? Rows { get; init; }
}

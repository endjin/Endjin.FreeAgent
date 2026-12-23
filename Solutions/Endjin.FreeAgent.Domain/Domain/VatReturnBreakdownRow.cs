// <copyright file="VatReturnBreakdownRow.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents one box of a VAT return.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/vat_returns">the FreeAgent API documentation</see>.
/// </remarks>
public record VatReturnBreakdownRow
{
    /// <summary>
    /// Gets the name of the box.
    /// </summary>
    [JsonPropertyName("title")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; init; }

    /// <summary>
    /// Gets the value in the box.
    /// </summary>
    [JsonPropertyName("value")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Value { get; init; }

    /// <summary>
    /// Gets the identifier of the box, such as <c>vatDueSales</c>.
    /// </summary>
    [JsonPropertyName("key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Key { get; init; }

    /// <summary>
    /// Gets the number of the box.
    /// </summary>
    [JsonPropertyName("box_number")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BoxNumber { get; init; }
}

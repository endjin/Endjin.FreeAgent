// <copyright file="IncomeTaxReturnsRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root of a response with income tax returns.
/// </summary>
public record IncomeTaxReturnsRoot
{
    /// <summary>
    /// Gets the returns.
    /// </summary>
    [JsonPropertyName("income_tax_returns")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<IncomeTaxReturn>? IncomeTaxReturns { get; init; }
}

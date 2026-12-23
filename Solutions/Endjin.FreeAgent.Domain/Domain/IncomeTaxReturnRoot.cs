// <copyright file="IncomeTaxReturnRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root of a response with one income tax return.
/// </summary>
public record IncomeTaxReturnRoot
{
    /// <summary>
    /// Gets the return.
    /// </summary>
    [JsonPropertyName("income_tax_return")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IncomeTaxReturn? IncomeTaxReturn { get; init; }
}

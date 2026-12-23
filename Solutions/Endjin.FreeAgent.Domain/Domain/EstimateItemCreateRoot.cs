// <copyright file="EstimateItemCreateRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the request that adds an item to an existing estimate.
/// </summary>
/// <remarks>
/// FreeAgent expects the URL of the estimate next to the item, not inside it.
/// </remarks>
/// <seealso cref="Domain.EstimateItem"/>
public record EstimateItemCreateRoot
{
    /// <summary>
    /// Gets the URI of the estimate to add the item to.
    /// </summary>
    [JsonPropertyName("estimate")]
    public required Uri Estimate { get; init; }

    /// <summary>
    /// Gets the item to add.
    /// </summary>
    [JsonPropertyName("estimate_item")]
    public required EstimateItem EstimateItem { get; init; }
}

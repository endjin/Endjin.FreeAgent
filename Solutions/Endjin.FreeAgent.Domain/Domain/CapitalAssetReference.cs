// <copyright file="CapitalAssetReference.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Endjin.FreeAgent.Converters;

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the <c>capital_asset</c> attribute of a bank transaction explanation, bill item or expense that buys a
/// capital asset.
/// </summary>
/// <remarks>
/// <para>
/// FreeAgent uses two forms. A response contains the URL of the asset, in <see cref="Url"/>. A request that creates or
/// changes the asset contains its depreciation profile, in <see cref="DepreciationProfile"/>.
/// </para>
/// <para>
/// A <see cref="Uri"/> converts to and from this type, so code that uses only the URL needs no conversion:
/// <code>
/// Uri? asset = expense.CapitalAsset;
/// </code>
/// To set a depreciation profile:
/// <code>
/// Expense expense = new()
/// {
///     CapitalAsset = new() { DepreciationProfile = new() { Method = "straight_line", AssetLifeYears = 10, Frequency = "annually" } },
/// };
/// </code>
/// </para>
/// </remarks>
/// <seealso cref="CapitalAsset"/>
/// <seealso cref="CapitalAssetDepreciationSettings"/>
[JsonConverter(typeof(CapitalAssetReferenceJsonConverter))]
public sealed record CapitalAssetReference
{
    /// <summary>
    /// Gets the URI of the capital asset. FreeAgent sets it; it is ignored in requests.
    /// </summary>
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the depreciation profile to send. Responses do not contain it here: fetch the capital asset to read it.
    /// </summary>
    public CapitalAssetDepreciationSettings? DepreciationProfile { get; init; }

    /// <summary>
    /// Converts a URI to a reference to that capital asset.
    /// </summary>
    /// <param name="url">The URI.</param>
    public static implicit operator CapitalAssetReference?(Uri? url) => url is null ? null : new() { Url = url };

    /// <summary>
    /// Converts a reference to the URI of the capital asset.
    /// </summary>
    /// <param name="reference">The reference.</param>
    public static implicit operator Uri?(CapitalAssetReference? reference) => reference?.Url;
}

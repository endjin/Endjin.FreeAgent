// <copyright file="DepreciationProfiles.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for accessing depreciation profiles via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not in the FreeAgent documentation.</b> /v2/depreciation_profiles is not a documented endpoint.
/// FreeAgent documents a depreciation profile only as part of a capital asset: see <see cref="CapitalAssetDepreciationSettings"/>.
/// The endpoint might not exist, so test it with your own account before you depend on it.
/// </para>
/// <para>
/// This service class provides read-only access to FreeAgent depreciation profiles, which define
/// how capital assets depreciate over time. Depreciation profiles specify the rate and method
/// (e.g., straight-line, reducing balance) used to calculate asset depreciation for accounting
/// and tax purposes.
/// </para>
/// <para>
/// Results are cached for 24 hours as depreciation profiles rarely change.
/// </para>
/// </remarks>
/// <seealso cref="DepreciationProfile"/>
/// <seealso cref="CapitalAsset"/>
public class DepreciationProfiles
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="DepreciationProfiles"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing depreciation profile data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public DepreciationProfiles(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<DepreciationProfiles>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Retrieves all depreciation profiles from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// all <see cref="DepreciationProfile"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/depreciation_profiles and caches the result for 24 hours, as
    /// depreciation profiles rarely change during typical usage.
    /// </remarks>
    public async Task<IEnumerable<DepreciationProfile>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = "depreciation_profiles_all";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out IEnumerable<DepreciationProfile>? cached))
        {
            return cached!;
        }

        List<DepreciationProfilesRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<DepreciationProfilesRoot>(
            new Uri(this.client.ApiBaseUrl, "/v2/depreciation_profiles"),
            cancellationToken).ConfigureAwait(false);

        IEnumerable<DepreciationProfile> profiles = [.. pages.SelectMany(page => page.DepreciationProfiles ?? [])];

        this.cacheGeneration.Set(cacheKey, profiles, generation, absoluteExpirationRelativeToNow: TimeSpan.FromHours(24));

        return profiles;
    }
}

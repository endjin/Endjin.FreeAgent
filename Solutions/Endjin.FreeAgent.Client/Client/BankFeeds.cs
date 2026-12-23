// <copyright file="BankFeeds.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for accessing bank feeds via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent bank feeds, which represent connections to
/// external bank accounts for automatic transaction importing.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// </para>
/// </remarks>
/// <seealso cref="BankFeed"/>
public class BankFeeds
{
    private const string BankFeedsEndPoint = "v2/bank_feeds";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="BankFeeds"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing bank feed data.</param>
    public BankFeeds(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<BankFeeds>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Retrieves all bank feeds for the company.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="BankFeed"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/bank_feeds and caches the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<BankFeed>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = BankFeedsEndPoint;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<BankFeed>? results))
        {
            List<BankFeedsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<BankFeedsRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, BankFeedsEndPoint), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.BankFeeds ?? [])];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific bank feed by its ID.
    /// </summary>
    /// <param name="id">The unique identifier of the bank feed to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="BankFeed"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no bank feed with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/bank_feeds/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<BankFeed> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{BankFeedsEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out BankFeed? results) || results is null)
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankFeedsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            BankFeedRoot? root = await response.Content.ReadFromJsonAsync<BankFeedRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            // Throw before caching, so a response without a bank feed is not served from the cache.
            results = root?.BankFeed ?? throw new InvalidOperationException($"Bank feed with ID {id} not found.");
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results;
    }
}

// <copyright file="HirePurchases.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for accessing hire purchase records via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides read-only access to FreeAgent hire purchase records, which represent
/// financing arrangements for purchasing assets. Hire purchases are automatically created and managed
/// through the Bills API when a bill is set up with hire purchase financing.
/// </para>
/// <para>
/// This endpoint is only available for UK companies and requires minimum "Bills" access level.
/// </para>
/// <para>
/// Results from GetAllAsync are cached for 5 minutes to reduce API calls for repeated requests.
/// </para>
/// </remarks>
/// <seealso cref="HirePurchase"/>
/// <seealso cref="Bill"/>
public class HirePurchases
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="HirePurchases"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing hire purchase data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public HirePurchases(FreeAgentClient client, IMemoryCache cache)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(cache);

        this.client = client;
        this.cacheGeneration = this.client.GetCacheGeneration<HirePurchases>(cache);
    }

    /// <summary>
    /// Retrieves all hire purchases from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// all <see cref="HirePurchase"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/hire_purchases and caches the result for 5 minutes.
    /// </para>
    /// <para>
    /// This endpoint is only available for UK companies. Non-UK companies will receive an error response.
    /// </para>
    /// </remarks>
    public async Task<IEnumerable<HirePurchase>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = "hire_purchases_all";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out IEnumerable<HirePurchase>? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, "/v2/hire_purchases"), cancellationToken).ConfigureAwait(false);

        HirePurchasesRoot? root = await response.Content.ReadFromJsonAsync<HirePurchasesRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        IEnumerable<HirePurchase> hirePurchases = root?.HirePurchases ?? [];

        this.cacheGeneration.Set(cacheKey, hirePurchases, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return hirePurchases;
    }

    /// <summary>
    /// Retrieves a specific hire purchase by its ID.
    /// </summary>
    /// <param name="id">The ID of the hire purchase to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="HirePurchase"/> object.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/hire_purchases/:id.
    /// </para>
    /// <para>
    /// This endpoint is only available for UK companies. Non-UK companies will receive an error response.
    /// </para>
    /// </remarks>
    public async Task<HirePurchase> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"hire_purchase_{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out HirePurchase? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(
            new Uri(this.client.ApiBaseUrl, $"/v2/hire_purchases/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

        HirePurchaseRoot? root = await response.Content.ReadFromJsonAsync<HirePurchaseRoot>(
            SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        HirePurchase hirePurchase = root?.HirePurchase ?? throw new InvalidOperationException("Response did not contain a hire purchase.");

        this.cacheGeneration.Set(cacheKey, hirePurchase, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return hirePurchase;
    }
}

// <copyright file="OpeningBalances.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing opening balances via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not in the FreeAgent documentation.</b> /v2/opening_balances is not a documented endpoint.
/// The documented way to read opening balances is <see cref="JournalSets.GetOpeningBalancesAsync"/>.
/// The endpoint might not exist, so test it with your own account before you depend on it.
/// </para>
/// <para>
/// This service class provides access to FreeAgent opening balances, which represent the initial
/// financial position when a business starts using FreeAgent. Opening balances include bank account
/// balances, outstanding invoices, unpaid bills, fixed assets, and other account balances at the
/// point of migration to FreeAgent. This service supports retrieving and updating opening balance data.
/// </para>
/// <para>
/// Opening balance data is cached for 1 hour to improve performance, as these values change very
/// infrequently and typically only during initial system setup.
/// </para>
/// </remarks>
/// <seealso cref="OpeningBalance"/>
/// <seealso cref="BankAccount"/>
/// <seealso cref="Company"/>
public class OpeningBalances
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="OpeningBalances"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing opening balance data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public OpeningBalances(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<OpeningBalances>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Retrieves the opening balance data from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="OpeningBalance"/> object with all initial financial position data.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/opening_balances and caches the result for 1 hour. Opening balances
    /// represent the starting financial state when migrating to FreeAgent.
    /// </remarks>
    public async Task<OpeningBalance> GetAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = "opening_balance";
        
        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out OpeningBalance? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, "/v2/opening_balances"), cancellationToken).ConfigureAwait(false);
        
        OpeningBalanceRoot? root = await response.Content.ReadFromJsonAsync<OpeningBalanceRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);
        
        OpeningBalance? openingBalance = root?.OpeningBalance;
        
        if (openingBalance == null)
        {
            throw new InvalidOperationException("Failed to retrieve opening balance");
        }
        
        this.cacheGeneration.Set(cacheKey, openingBalance, generation, absoluteExpirationRelativeToNow: TimeSpan.FromHours(1));
        
        return openingBalance;
    }

    /// <summary>
    /// Updates the opening balance data in FreeAgent.
    /// </summary>
    /// <param name="openingBalance">The <see cref="OpeningBalance"/> object containing the updated opening balance data.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="OpeningBalance"/> object.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="openingBalance"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/opening_balances. Opening balances are
    /// typically set once during initial system configuration and rarely modified thereafter.
    /// </remarks>
    public async Task<OpeningBalance> UpdateAsync(OpeningBalance openingBalance, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(openingBalance);

        OpeningBalanceRoot data = new() { OpeningBalance = openingBalance };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, "/v2/opening_balances"), data, cancellationToken)).ConfigureAwait(false);

        OpeningBalanceRoot? root = await response.Content.ReadOptionalJsonAsync<OpeningBalanceRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetAsync(cancellationToken).ConfigureAwait(false);
        }

        return root?.OpeningBalance ?? throw new InvalidOperationException("Failed to update opening balance");
    }
}

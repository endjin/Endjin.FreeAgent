// <copyright file="AccountLocks.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for the locks that prevent changes to the accounts of a company.
/// </summary>
/// <remarks>
/// <para>
/// Only the user account lock can be changed. Results are not cached.
/// </para>
/// <para>
/// API endpoint: /v2/account_locks. Minimum access level: Full Access.
/// </para>
/// </remarks>
public class AccountLocks
{
    private const string EndPoint = "v2/account_locks";

    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountLocks"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent client that sends the requests.</param>
    /// <param name="cache">The cache of the resource classes whose data the writes of this class can change.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public AccountLocks(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<AccountLocks>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Gets the locks, and the dates to which the user account lock can be set.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The locks.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<AccountLocksRoot> GetAsync(CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, EndPoint), cancellationToken).ConfigureAwait(false);
        AccountLocksRoot? root = await response.Content.ReadFromJsonAsync<AccountLocksRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root ?? throw new InvalidOperationException("The response does not contain account locks.");
    }

    /// <summary>
    /// Sets the user account lock, or changes its date.
    /// </summary>
    /// <param name="lockedToDate">The date up to which to lock the accounts.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> that completes when the request has finished.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task SetUserLockAsync(DateOnly lockedToDate, CancellationToken cancellationToken = default)
    {
        AccountLockRoot root = new() { AccountLock = new AccountLock { LockedToDate = lockedToDate } };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, EndPoint), root, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes the user account lock.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> that completes when the request has finished.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task DeleteUserLockAsync(CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.DeleteAsync(new Uri(this.client.ApiBaseUrl, EndPoint), cancellationToken)).ConfigureAwait(false);
    }
}

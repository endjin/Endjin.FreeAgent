// <copyright file="JournalSets.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing journal sets via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent journal sets, which are collections of journal entries
/// used to record manual accounting adjustments. Journal sets allow accountants to post double-entry
/// bookkeeping transactions directly to the general ledger, such as adjusting entries, accruals, prepayments,
/// and other complex accounting transactions not captured through standard invoicing, bills, or banking
/// transactions.
/// </para>
/// <para>
/// Journal sets are not cached as they are typically created once and not frequently retrieved. Each journal
/// set must balance (total debits must equal total credits) and is associated with a specific date.
/// </para>
/// <para>
/// Minimum Access Level: Tax, Accounting and Users
/// </para>
/// </remarks>
/// <seealso cref="JournalSet"/>
/// <seealso cref="JournalEntry"/>
public class JournalSets
{
    private const string JournalSetsEndPoint = "v2/journal_sets";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalSets"/> class. Its writes expire data cached in the
    /// client's own cache.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    public JournalSets(FreeAgentClient client)
    {
        this.freeAgentClient = client;
        this.cacheGeneration = client.GetCacheGeneration<JournalSets>();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalSets"/> class whose writes expire data
    /// cached in the given cache. Use this when the classes whose data these writes change were created
    /// with a cache other than the client's own.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The cache used by the resource classes whose data these writes change.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public JournalSets(FreeAgentClient client, IMemoryCache cache)
    {
        this.freeAgentClient = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<JournalSets>(cache);
    }

    /// <summary>
    /// Retrieves all journal sets from FreeAgent with optional filtering.
    /// </summary>
    /// <param name="fromDate">Optional filter to retrieve only journal sets dated on or after this date.</param>
    /// <param name="toDate">Optional filter to retrieve only journal sets dated on or before this date.</param>
    /// <param name="tag">Optional filter to retrieve only journal sets with this application tag.</param>
    /// <param name="updatedSince">Optional filter to retrieve only journal sets updated after this timestamp (ISO 8601 format).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="JournalSet"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/journal_sets with the specified query parameters and handles pagination automatically.
    /// </remarks>
    public async Task<IEnumerable<JournalSet>> GetAllAsync(
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        string? tag = null,
        DateTimeOffset? updatedSince = null,
        CancellationToken cancellationToken = default)
    {
        List<string> queryParams = [];

        if (fromDate.HasValue)
        {
            queryParams.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate.HasValue)
        {
            queryParams.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        if (!string.IsNullOrEmpty(tag))
        {
            queryParams.Add($"tag={Uri.EscapeDataString(tag)}");
        }

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        string queryString = queryParams.Count > 0 ? $"?{string.Join("&", queryParams)}" : string.Empty;

        List<JournalSetsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<JournalSetsRoot>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{JournalSetsEndPoint}{queryString}"), cancellationToken)
            .ConfigureAwait(false);

        return [.. response.SelectMany(x => x.JournalSets)];
    }

    /// <summary>
    /// Retrieves a specific journal set by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the journal set to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="JournalSet"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no journal set with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/journal_sets/{id}.
    /// </remarks>
    public async Task<JournalSet> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{JournalSetsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

        JournalSetRoot? root = await response.Content.ReadFromJsonAsync<JournalSetRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.JournalSet ?? throw new InvalidOperationException($"Journal set with ID {id} not found.");
    }

    /// <summary>
    /// Retrieves the opening balances journal set from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// opening balances <see cref="JournalSet"/> object.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the opening balances cannot be retrieved.</exception>
    /// <remarks>
    /// This method calls GET /v2/journal_sets/opening_balances to retrieve the special journal set
    /// used for migrating opening balances into FreeAgent.
    /// </remarks>
    public async Task<JournalSet> GetOpeningBalancesAsync(CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{JournalSetsEndPoint}/opening_balances"), cancellationToken).ConfigureAwait(false);

        JournalSetRoot? root = await response.Content.ReadFromJsonAsync<JournalSetRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.JournalSet ?? throw new InvalidOperationException("Failed to retrieve opening balances.");
    }

    /// <summary>
    /// Creates a new journal set in FreeAgent.
    /// </summary>
    /// <param name="journalSet">The <see cref="JournalSet"/> object containing the journal set details and entries to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="JournalSet"/> object with server-assigned values (e.g., URL).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/journal_sets. The journal set must contain balanced journal entries
    /// where total debits equal total credits. Journal sets are used for manual accounting adjustments
    /// and corrections that cannot be made through standard transactions.
    /// </remarks>
    public async Task<JournalSet> CreateAsync(JournalSet journalSet, CancellationToken cancellationToken = default)
    {
        JournalSetRoot root = new() { JournalSet = journalSet };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, JournalSetsEndPoint), root, cancellationToken)).ConfigureAwait(false);

        JournalSetRoot? result = await response.Content.ReadFromJsonAsync<JournalSetRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.JournalSet ?? throw new InvalidOperationException("Failed to deserialize journal set response.");
    }

    /// <summary>
    /// Updates an existing journal set in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the journal set to update.</param>
    /// <param name="journalSet">The <see cref="JournalSet"/> object containing the updated journal set details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="JournalSet"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls PUT /v2/journal_sets/{id} to update the journal set. The updated journal entries
    /// must still balance (total debits equal total credits).
    /// </para>
    /// <para>
    /// To remove journal entries during an update, set the <see cref="JournalEntry.Destroy"/> property to true
    /// for the entries to be removed. Tagged journal sets cannot be edited by users in the FreeAgent app.
    /// </para>
    /// To change some values of a fetched journal set, or to clear a value, use
    /// <see cref="UpdateAsync(string, JournalSet, JournalSet, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<JournalSet> UpdateAsync(string id, JournalSet journalSet, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        JournalSetRoot root = new() { JournalSet = journalSet };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{JournalSetsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        JournalSetRoot? result = await response.Content.ReadOptionalJsonAsync<JournalSetRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.JournalSet ?? throw new InvalidOperationException("Failed to deserialize journal set response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a journal set.
    /// </summary>
    /// <param name="id">The unique identifier of the journal set.</param>
    /// <param name="original">The journal set as FreeAgent returned it.</param>
    /// <param name="updated">The same journal set with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated journal set. If nothing differs, no update is sent.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="id"/> is null or whitespace, or when <paramref name="updated"/> has no list where
    /// <paramref name="original"/> has one.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when a version is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// A value that is null only in <paramref name="updated"/> is cleared in FreeAgent. Values that did not change are not
    /// sent, so FreeAgent recalculates the ones that depend on a change.
    /// </remarks>
    public async Task<JournalSet> UpdateAsync(string id, JournalSet original, JournalSet updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("journal_set", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{JournalSetsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        JournalSetRoot? result = await response.Content.ReadOptionalJsonAsync<JournalSetRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.JournalSet ?? throw new InvalidOperationException("Failed to deserialize journal set response.");
    }

    /// <summary>
    /// Deletes a journal set from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the journal set to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/journal_sets/{id} to delete the journal set and all its associated
    /// journal entries.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{JournalSetsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

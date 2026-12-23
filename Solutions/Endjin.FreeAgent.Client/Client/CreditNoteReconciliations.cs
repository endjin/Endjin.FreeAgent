// <copyright file="CreditNoteReconciliations.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing credit note reconciliations via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent credit note reconciliations, which link credit notes
/// to invoices to offset amounts owed. When a credit note is reconciled with an invoice, it reduces the
/// outstanding balance on that invoice by the reconciled amount.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="CreditNoteReconciliation"/>
/// <seealso cref="CreditNote"/>
/// <seealso cref="Invoice"/>
public class CreditNoteReconciliations
{
    private const string CreditNoteReconciliationsEndPoint = "v2/credit_note_reconciliations";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CreditNoteReconciliations"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing credit note reconciliation data.</param>
    public CreditNoteReconciliations(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<CreditNoteReconciliations>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Creates a new credit note reconciliation in FreeAgent.
    /// </summary>
    /// <param name="reconciliation">The <see cref="CreditNoteReconciliation"/> object containing the reconciliation details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="CreditNoteReconciliation"/> object with server-assigned values (e.g., URL, timestamps).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/credit_note_reconciliations to create a new reconciliation. The reconciliation
    /// links a credit note to an invoice, reducing the invoice's outstanding balance by the gross value.
    /// </remarks>
    public async Task<CreditNoteReconciliation> CreateAsync(CreditNoteReconciliation reconciliation, CancellationToken cancellationToken = default)
    {
        CreditNoteReconciliationRoot root = new() { CreditNoteReconciliation = reconciliation };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, CreditNoteReconciliationsEndPoint),
            root, cancellationToken)).ConfigureAwait(false);

        CreditNoteReconciliationRoot? result = await response.Content.ReadFromJsonAsync<CreditNoteReconciliationRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.CreditNoteReconciliation ?? throw new InvalidOperationException("Failed to deserialize credit note reconciliation response.");
    }

    /// <summary>
    /// Retrieves credit note reconciliations from FreeAgent with optional filtering.
    /// </summary>
    /// <param name="updatedSince">
    /// Optional timestamp to filter reconciliations updated since the specified time.
    /// Format: YYYY-MM-DDTHH:MM:SS.000Z
    /// </param>
    /// <param name="fromDate">
    /// Optional start date to filter reconciliations dated on or after this date.
    /// Format: YYYY-MM-DD
    /// </param>
    /// <param name="toDate">
    /// Optional end date to filter reconciliations dated on or before this date.
    /// Format: YYYY-MM-DD
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="CreditNoteReconciliation"/> objects matching the specified filters.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/credit_note_reconciliations with optional query parameters, handles pagination
    /// automatically, and caches the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<CreditNoteReconciliation>> GetAllAsync(DateTimeOffset? updatedSince = null, string? fromDate = null, string? toDate = null, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{CreditNoteReconciliationsEndPoint}/{(updatedSince.HasValue ? QueryValue.Timestamp(updatedSince.Value) : "all")}/{fromDate ?? "all"}/{toDate ?? "all"}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<CreditNoteReconciliation>? results))
        {
            List<string> queryParams = [];

            if (updatedSince.HasValue)
            {
                queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
            }

            if (!string.IsNullOrEmpty(fromDate))
            {
                queryParams.Add($"from_date={Uri.EscapeDataString(fromDate)}");
            }

            if (!string.IsNullOrEmpty(toDate))
            {
                queryParams.Add($"to_date={Uri.EscapeDataString(toDate)}");
            }

            string queryString = queryParams.Count > 0 ? $"?{string.Join("&", queryParams)}" : string.Empty;

            List<CreditNoteReconciliationsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<CreditNoteReconciliationsRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNoteReconciliationsEndPoint}{queryString}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.CreditNoteReconciliations)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific credit note reconciliation by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note reconciliation to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="CreditNoteReconciliation"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no credit note reconciliation with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/credit_note_reconciliations/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<CreditNoteReconciliation> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{CreditNoteReconciliationsEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out CreditNoteReconciliation? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNoteReconciliationsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            CreditNoteReconciliationRoot? root = await response.Content.ReadFromJsonAsync<CreditNoteReconciliationRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = root?.CreditNoteReconciliation;
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Credit note reconciliation with ID {id} not found.");
    }

    /// <summary>
    /// Updates an existing credit note reconciliation in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note reconciliation to update.</param>
    /// <param name="reconciliation">The <see cref="CreditNoteReconciliation"/> object containing the updated reconciliation details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="CreditNoteReconciliation"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/credit_note_reconciliations/{id} to update the reconciliation.
    /// To change some values of a fetched credit note reconciliation, or to clear a value, use
    /// <see cref="UpdateAsync(string, CreditNoteReconciliation, CreditNoteReconciliation, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<CreditNoteReconciliation> UpdateAsync(string id, CreditNoteReconciliation reconciliation, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        CreditNoteReconciliationRoot root = new() { CreditNoteReconciliation = reconciliation };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNoteReconciliationsEndPoint}/{Uri.EscapeDataString(id)}"),
            root, cancellationToken)).ConfigureAwait(false);

        CreditNoteReconciliationRoot? result = await response.Content.ReadOptionalJsonAsync<CreditNoteReconciliationRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.CreditNoteReconciliation ?? throw new InvalidOperationException("Failed to deserialize credit note reconciliation response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a credit note reconciliation.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note reconciliation.</param>
    /// <param name="original">The credit note reconciliation as FreeAgent returned it.</param>
    /// <param name="updated">The same credit note reconciliation with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated credit note reconciliation. If nothing differs, no update is sent.</returns>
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
    public async Task<CreditNoteReconciliation> UpdateAsync(string id, CreditNoteReconciliation original, CreditNoteReconciliation updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("credit_note_reconciliation", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNoteReconciliationsEndPoint}/{Uri.EscapeDataString(id)}"),
            root, cancellationToken)).ConfigureAwait(false);

        CreditNoteReconciliationRoot? result = await response.Content.ReadOptionalJsonAsync<CreditNoteReconciliationRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.CreditNoteReconciliation ?? throw new InvalidOperationException("Failed to deserialize credit note reconciliation response.");
    }

    /// <summary>
    /// Deletes a credit note reconciliation from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note reconciliation to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/credit_note_reconciliations/{id} to delete the reconciliation.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNoteReconciliationsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

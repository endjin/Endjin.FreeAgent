// <copyright file="BankTransactionExplanations.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing bank transaction explanations via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent bank transaction explanations, which link bank transactions
/// to their accounting entries (invoices, bills, expenses, transfers, etc.). Explanations are essential for
/// bank reconciliation and maintaining accurate financial records.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="BankTransactionExplanation"/>
/// <seealso cref="BankTransaction"/>
public class BankTransactionExplanations
{
    private const string BankTransactionExplanationsEndPoint = "v2/bank_transaction_explanations";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="BankTransactionExplanations"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing bank transaction explanation data.</param>
    public BankTransactionExplanations(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<BankTransactionExplanations>(cache);
        this.cacheEntryOptions.SetSlidingExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Creates a new bank transaction explanation in FreeAgent.
    /// </summary>
    /// <param name="explanation">The <see cref="BankTransactionExplanation"/> object containing the explanation details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="BankTransactionExplanation"/> object with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/bank_transaction_explanations to create a new explanation, effectively
    /// reconciling a bank transaction with its accounting entry.
    /// Whether it succeeds or fails, the write expires all cached resource data that writes can change.
    /// </remarks>
    public async Task<BankTransactionExplanation> CreateAsync(BankTransactionExplanation explanation, CancellationToken cancellationToken = default)
    {
        BankTransactionExplanationRoot root = new() { BankTransactionExplanation = explanation };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, BankTransactionExplanationsEndPoint), root, cancellationToken)).ConfigureAwait(false);

        BankTransactionExplanationRoot? result = await response.Content.ReadFromJsonAsync<BankTransactionExplanationRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.BankTransactionExplanation ?? throw new InvalidOperationException("Failed to deserialize bank transaction explanation response.");
    }

    /// <summary>
    /// Retrieves bank transaction explanations from FreeAgent, optionally filtered by various criteria.
    /// </summary>
    /// <param name="bankAccountUri">Optional URI of the bank account to filter explanations by. Per API docs, this is a required parameter for the API.</param>
    /// <param name="bankTransactionUri">Optional URI of the bank transaction to filter explanations by.</param>
    /// <param name="fromDate">Optional start date to filter explanations by transaction date (inclusive).</param>
    /// <param name="toDate">Optional end date to filter explanations by transaction date (inclusive).</param>
    /// <param name="updatedSince">Optional timestamp to retrieve only explanations modified after this date and time. Useful for incremental synchronization.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="BankTransactionExplanation"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/bank_transaction_explanations with optional query parameters,
    /// handles pagination automatically, and caches the result for 5 minutes.
    /// </para>
    /// <para>
    /// According to the FreeAgent API documentation, the bank_account parameter is required when querying
    /// bank transaction explanations. However, this implementation makes it optional for backward compatibility
    /// and to support scenarios where the API may not enforce this requirement.
    /// </para>
    /// </remarks>
    public async Task<IEnumerable<BankTransactionExplanation>> GetAllAsync(
        Uri? bankAccountUri = null,
        Uri? bankTransactionUri = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        DateTimeOffset? updatedSince = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(bankAccountUri, bankTransactionUri, fromDate, toDate, updatedSince);
        string cacheKey = $"{BankTransactionExplanationsEndPoint}{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<BankTransactionExplanation>? results))
        {
            List<BankTransactionExplanationsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<BankTransactionExplanationsRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionExplanationsEndPoint}{queryString}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.BankTransactionExplanations)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves one page of bank transaction explanations from FreeAgent, optionally filtered, without following pagination links.
    /// </summary>
    /// <param name="page">The one-based number of the page to get.</param>
    /// <param name="perPage">The number of explanations per page, from 1 to <see cref="ClientBase.MaximumPerPage"/>.</param>
    /// <param name="bankAccountUri">Optional URI of the bank account to filter explanations by. Per API docs, this is a required parameter for the API.</param>
    /// <param name="bankTransactionUri">Optional URI of the bank transaction to filter explanations by.</param>
    /// <param name="fromDate">Optional start date to filter explanations by transaction date (inclusive).</param>
    /// <param name="toDate">Optional end date to filter explanations by transaction date (inclusive).</param>
    /// <param name="updatedSince">Optional timestamp to retrieve only explanations modified after this date and time.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the page of
    /// <see cref="BankTransactionExplanation"/> objects, the total number of matching explanations if FreeAgent
    /// sends it, and whether a later page exists.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when a URI filter is relative or has a query string or fragment.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="page"/> is less than 1, or <paramref name="perPage"/> is less than 1 or more
    /// than <see cref="ClientBase.MaximumPerPage"/>.
    /// </exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method sends exactly one request, GET /v2/bank_transaction_explanations with the same filter
    /// parameters as <see cref="GetAllAsync"/> plus <c>page</c> and <c>per_page</c>. The result is not cached,
    /// so every call sends a request.
    /// </remarks>
    public async Task<FreeAgentPage<BankTransactionExplanation>> GetPageAsync(
        int page,
        int perPage,
        Uri? bankAccountUri = null,
        Uri? bankTransactionUri = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        DateTimeOffset? updatedSince = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(bankAccountUri, bankTransactionUri, fromDate, toDate, updatedSince);

        return await this.freeAgentClient.ExecutePageRequestAsync<BankTransactionExplanationsRoot, BankTransactionExplanation>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionExplanationsEndPoint}{queryString}"),
            page,
            perPage,
            root => root.BankTransactionExplanations,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds the query string, with its leading <c>?</c> when it has any parameters, of a request for the bank
    /// transaction explanations list, shared by <see cref="GetAllAsync"/> and <see cref="GetPageAsync"/> so that
    /// both send the same filters.
    /// </summary>
    private static string ListQuery(
        Uri? bankAccountUri,
        Uri? bankTransactionUri,
        DateOnly? fromDate,
        DateOnly? toDate,
        DateTimeOffset? updatedSince)
    {
        List<string> queryParams = [];

        if (bankAccountUri != null)
        {
            queryParams.Add($"bank_account={QueryValue.AbsoluteUri(bankAccountUri)}");
        }

        if (bankTransactionUri != null)
        {
            queryParams.Add($"bank_transaction={QueryValue.AbsoluteUri(bankTransactionUri)}");
        }

        if (fromDate.HasValue)
        {
            queryParams.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate.HasValue)
        {
            queryParams.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        return queryParams.Count > 0 ? "?" + string.Join("&", queryParams) : "";
    }

    /// <summary>
    /// Retrieves a specific bank transaction explanation by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the bank transaction explanation to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="BankTransactionExplanation"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no explanation with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/bank_transaction_explanations/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<BankTransactionExplanation> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{BankTransactionExplanationsEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out BankTransactionExplanation? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
                new Uri(freeAgentClient.ApiBaseUrl, $"{BankTransactionExplanationsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            BankTransactionExplanationRoot? root = await response.Content.ReadFromJsonAsync<BankTransactionExplanationRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = root?.BankTransactionExplanation;
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Bank transaction explanation with ID {id} not found.");
    }

    /// <summary>
    /// Updates an existing bank transaction explanation in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the explanation to update.</param>
    /// <param name="explanation">The <see cref="BankTransactionExplanation"/> object containing the updated explanation details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="BankTransactionExplanation"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/bank_transaction_explanations/{id} to update the explanation.
    /// </remarks>
    public async Task<BankTransactionExplanation> UpdateAsync(string id, BankTransactionExplanation explanation, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        BankTransactionExplanationRoot root = new() { BankTransactionExplanation = explanation };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionExplanationsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        BankTransactionExplanationRoot? result = await response.Content.ReadFromJsonAsync<BankTransactionExplanationRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.BankTransactionExplanation ?? throw new InvalidOperationException("Failed to deserialize bank transaction explanation response.");
    }

    /// <summary>
    /// Deletes a bank transaction explanation from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the explanation to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/bank_transaction_explanations/{id} to delete the explanation, effectively
    /// un-reconciling the bank transaction.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionExplanationsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

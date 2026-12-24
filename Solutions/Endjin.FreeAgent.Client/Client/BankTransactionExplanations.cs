// <copyright file="BankTransactionExplanations.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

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
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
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
        ThrowIfAttachmentIsSet(explanation);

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
    /// Retrieves all bank transaction explanations from FreeAgent, optionally filtered, as an asynchronous stream
    /// that requests each page only when it is needed.
    /// </summary>
    /// <param name="bankAccountUri">Optional URI of the bank account to filter explanations by. Per API docs, this is a required parameter for the API.</param>
    /// <param name="bankTransactionUri">Optional URI of the bank transaction to filter explanations by.</param>
    /// <param name="fromDate">Optional start date to filter explanations by transaction date (inclusive).</param>
    /// <param name="toDate">Optional end date to filter explanations by transaction date (inclusive).</param>
    /// <param name="updatedSince">Optional timestamp to retrieve only explanations modified after this date and time.</param>
    /// <param name="cancellationToken">A token to cancel the enumeration.</param>
    /// <returns>
    /// An asynchronous stream of the <see cref="BankTransactionExplanation"/> objects on every page.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when a URI filter is relative or has a query string or fragment.</exception>
    /// <exception cref="FreeAgentApiException">Thrown during the enumeration when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown during the enumeration when a response cannot be deserialized, or when a next-page link is one that
    /// <see cref="ClientBase.ExecuteRequestAndFollowLinksAsyncEnumerable{T}"/> does not follow.
    /// </exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/bank_transaction_explanations with the same filter parameters as <see cref="GetAllAsync"/>.
    /// It requests a page only when the enumeration reaches it, so stopping early sends no more requests, and
    /// it holds one page in memory instead of the whole list. The arguments are checked when the method is
    /// called; the first request is sent when the enumeration starts.
    /// </para>
    /// <para>
    /// The result is not cached, so every enumeration sends its own requests. If a later page fails, the
    /// explanations already yielded stay yielded.
    /// </para>
    /// </remarks>
    public IAsyncEnumerable<BankTransactionExplanation> GetAllAsyncEnumerable(
        Uri? bankAccountUri = null,
        Uri? bankTransactionUri = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        DateTimeOffset? updatedSince = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(bankAccountUri, bankTransactionUri, fromDate, toDate, updatedSince);

        return this.freeAgentClient.ExecuteListRequestAsyncEnumerable<BankTransactionExplanationsRoot, BankTransactionExplanation>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionExplanationsEndPoint}{queryString}"),
            root => root.BankTransactionExplanations,
            cancellationToken);
    }

    /// <summary>
    /// Builds the query string, with its leading <c>?</c> when it has any parameters, of a request for the bank
    /// transaction explanations list, shared by <see cref="GetAllAsync"/>, <see cref="GetPageAsync"/> and
    /// <see cref="GetAllAsyncEnumerable"/> so that all send the same filters.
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
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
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
    /// To change some values of a fetched bank transaction explanation, or to clear a value, use
    /// <see cref="UpdateAsync(string, BankTransactionExplanation, BankTransactionExplanation, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<BankTransactionExplanation> UpdateAsync(string id, BankTransactionExplanation explanation, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        ThrowIfAttachmentIsSet(explanation);

        BankTransactionExplanationRoot root = new() { BankTransactionExplanation = explanation };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionExplanationsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        BankTransactionExplanationRoot? result = await response.Content.ReadOptionalJsonAsync<BankTransactionExplanationRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.BankTransactionExplanation ?? throw new InvalidOperationException("Failed to deserialize bank transaction explanation response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a bank transaction explanation.
    /// </summary>
    /// <param name="id">The unique identifier of the bank transaction explanation.</param>
    /// <param name="original">The bank transaction explanation as FreeAgent returned it.</param>
    /// <param name="updated">The same bank transaction explanation with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated bank transaction explanation. If nothing differs, no update is sent.</returns>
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
    public async Task<BankTransactionExplanation> UpdateAsync(string id, BankTransactionExplanation original, BankTransactionExplanation updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        ThrowIfAttachmentIsSet(updated);

        if (ResourceChanges.Create("bank_transaction_explanation", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionExplanationsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        BankTransactionExplanationRoot? result = await response.Content.ReadOptionalJsonAsync<BankTransactionExplanationRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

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

    /// <summary>
    /// Retrieves the files attached to a bank transaction explanation.
    /// </summary>
    /// <param name="id">The unique identifier of the explanation.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The attachments, oldest first, including their temporary download URLs.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/bank_transaction_explanations/{id}/attachments. The result is not cached, because the
    /// download URLs stop working at <see cref="Attachment.ExpiresAt"/>.
    /// </remarks>
    public async Task<IEnumerable<Attachment>> GetAttachmentsAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        List<AttachmentsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<AttachmentsRoot>(
            this.AttachmentsUri(id), cancellationToken).ConfigureAwait(false);

        return [.. response.SelectMany(x => x.Attachments)];
    }

    /// <summary>
    /// Attaches files to a bank transaction explanation.
    /// </summary>
    /// <param name="id">The unique identifier of the explanation.</param>
    /// <param name="attachments">
    /// The files to attach, with <see cref="Attachment.Data"/>, <see cref="Attachment.Filename"/> and
    /// <see cref="Attachment.ContentType"/> set.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>All the files now attached to the explanation, including the new ones.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="id"/> is null or whitespace, or <paramref name="attachments"/> is empty.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="attachments"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls POST /v2/bank_transaction_explanations/{id}/attachments. FreeAgent accepts up to 10 files in
    /// one call, and up to 50 for each explanation.
    /// </remarks>
    public async Task<IEnumerable<Attachment>> AddAttachmentsAsync(string id, IEnumerable<Attachment> attachments, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        AttachmentsRoot root = CreateAttachmentsRoot(attachments);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            this.AttachmentsUri(id), root, cancellationToken)).ConfigureAwait(false);

        return await ReadAttachmentsAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds, updates and deletes files attached to a bank transaction explanation in one request.
    /// </summary>
    /// <param name="id">The unique identifier of the explanation.</param>
    /// <param name="attachments">
    /// The changes to make. An attachment without a <see cref="Attachment.Url"/> is added. One with a URL is updated, or
    /// deleted if <see cref="Attachment.Destroy"/> is <see langword="true"/>. Files that are not listed are not changed.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>All the files attached to the explanation after the changes.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="id"/> is null or whitespace, or <paramref name="attachments"/> is empty.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="attachments"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls PUT /v2/bank_transaction_explanations/{id}/attachments.
    /// </remarks>
    public async Task<IEnumerable<Attachment>> UpdateAttachmentsAsync(string id, IEnumerable<Attachment> attachments, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        AttachmentsRoot root = CreateAttachmentsRoot(attachments);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            this.AttachmentsUri(id), root, cancellationToken)).ConfigureAwait(false);

        AttachmentsRoot? result = await response.Content.ReadOptionalJsonAsync<AttachmentsRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetAttachmentsAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result.Attachments;
    }

    /// <summary>
    /// Deletes all the files attached to a bank transaction explanation.
    /// </summary>
    /// <param name="id">The unique identifier of the explanation.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/bank_transaction_explanations/{id}/attachments. To delete one file, call
    /// <see cref="UpdateAttachmentsAsync"/> with <see cref="Attachment.Destroy"/> set.
    /// </remarks>
    public async Task DeleteAllAttachmentsAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            this.AttachmentsUri(id), cancellationToken)).ConfigureAwait(false);
    }

    private static AttachmentsRoot CreateAttachmentsRoot(IEnumerable<Attachment> attachments)
    {
        ArgumentNullException.ThrowIfNull(attachments);

        AttachmentsRoot root = new() { Attachments = [.. attachments] };

        return root.Attachments.IsEmpty
            ? throw new ArgumentException("At least one attachment is required.", nameof(attachments))
            : root;
    }

    private static async Task<IEnumerable<Attachment>> ReadAttachmentsAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        AttachmentsRoot? root = await response.Content.ReadFromJsonAsync<AttachmentsRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.Attachments ?? throw new InvalidOperationException("Failed to deserialize attachments response.");
    }

    // FreeAgent ignores the attribute, so sending it would lose the file without an error.
    private static void ThrowIfAttachmentIsSet(BankTransactionExplanation explanation)
    {
#pragma warning disable CS0618 // The obsolete property is read only to reject it.
        if (explanation?.Attachment is not null)
#pragma warning restore CS0618
        {
            throw new ArgumentException(
                $"FreeAgent ignores the attachment attribute of a bank transaction explanation. Save the explanation without it, then call {nameof(AddAttachmentsAsync)}.",
                nameof(explanation));
        }
    }

    private Uri AttachmentsUri(string id) =>
        new(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionExplanationsEndPoint}/{Uri.EscapeDataString(id)}/attachments");
}
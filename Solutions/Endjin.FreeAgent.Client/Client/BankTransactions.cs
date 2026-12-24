// <copyright file="BankTransactions.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing bank transactions via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent bank transactions, which represent individual monetary
/// movements in and out of bank accounts. Transactions can be explained or unexplained, and are used for
/// bank reconciliation and financial reporting.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="BankTransaction"/>
/// <seealso cref="BankAccount"/>
/// <seealso cref="BankTransactionExplanation"/>
public class BankTransactions
{
    private const string BankTransactionsEndPoint = "v2/bank_transactions";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="BankTransactions"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing bank transaction data.</param>
    public BankTransactions(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<BankTransactions>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Retrieves bank transactions from FreeAgent filtered by view and bank account.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account to retrieve transactions for. This parameter is required per the FreeAgent API specification.</param>
    /// <param name="view">The view filter to apply (e.g., "all", "explained", "unexplained"). Defaults to "all".</param>
    /// <param name="fromDate">Optional start date to filter transactions from (inclusive). Format: YYYY-MM-DD.</param>
    /// <param name="toDate">Optional end date to filter transactions to (inclusive). Format: YYYY-MM-DD.</param>
    /// <param name="updatedSince">Optional timestamp to filter transactions updated since this date/time (ISO 8601 format).</param>
    /// <param name="lastUploadedOnly">If true, returns only transactions from the most recent statement upload.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="BankTransaction"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/bank_transactions with appropriate query parameters, handles
    /// pagination automatically, and caches the result for 5 minutes. The bank_account parameter is
    /// mandatory as specified in the FreeAgent API documentation.
    /// </remarks>
    public async Task<IEnumerable<BankTransaction>> GetAllAsync(
        Uri bankAccountUri,
        string view = "all",
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        DateTimeOffset? updatedSince = null,
        bool lastUploadedOnly = false,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(bankAccountUri, view, fromDate, toDate, updatedSince, lastUploadedOnly);

        string cacheKey = $"{BankTransactionsEndPoint}{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<BankTransaction>? results))
        {
            List<BankTransactionsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<BankTransactionsRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionsEndPoint}{queryString}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.BankTransactions)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves one page of bank transactions from FreeAgent for a bank account, without following pagination links.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account to retrieve transactions for. This parameter is required per the FreeAgent API specification.</param>
    /// <param name="page">The one-based number of the page to get.</param>
    /// <param name="perPage">The number of transactions per page, from 1 to <see cref="ClientBase.MaximumPerPage"/>.</param>
    /// <param name="view">The view filter to apply (e.g., "all", "explained", "unexplained"). Defaults to "all".</param>
    /// <param name="fromDate">Optional start date to filter transactions from (inclusive). Format: YYYY-MM-DD.</param>
    /// <param name="toDate">Optional end date to filter transactions to (inclusive). Format: YYYY-MM-DD.</param>
    /// <param name="updatedSince">Optional timestamp to filter transactions updated since this date/time (ISO 8601 format).</param>
    /// <param name="lastUploadedOnly">If true, returns only transactions from the most recent statement upload.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the page of
    /// <see cref="BankTransaction"/> objects, the total number of matching transactions if FreeAgent sends it,
    /// and whether a later page exists.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="bankAccountUri"/> or <paramref name="view"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="bankAccountUri"/> is relative or has a query string or fragment.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="page"/> is less than 1, or <paramref name="perPage"/> is less than 1 or more
    /// than <see cref="ClientBase.MaximumPerPage"/>.
    /// </exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method sends exactly one request, GET /v2/bank_transactions with the same filter parameters as
    /// <see cref="GetAllAsync"/> plus <c>page</c> and <c>per_page</c>. The result is not cached, so every call
    /// sends a request.
    /// </remarks>
    public async Task<FreeAgentPage<BankTransaction>> GetPageAsync(
        Uri bankAccountUri,
        int page,
        int perPage,
        string view = "all",
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        DateTimeOffset? updatedSince = null,
        bool lastUploadedOnly = false,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(bankAccountUri, view, fromDate, toDate, updatedSince, lastUploadedOnly);

        return await this.freeAgentClient.ExecutePageRequestAsync<BankTransactionsRoot, BankTransaction>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionsEndPoint}{queryString}"),
            page,
            perPage,
            root => root.BankTransactions,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all bank transactions from FreeAgent for a bank account, as an asynchronous stream
    /// that requests each page only when it is needed.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account to retrieve transactions for. This parameter is required per the FreeAgent API specification.</param>
    /// <param name="view">The view filter to apply (e.g., "all", "explained", "unexplained"). Defaults to "all".</param>
    /// <param name="fromDate">Optional start date to filter transactions from (inclusive). Format: YYYY-MM-DD.</param>
    /// <param name="toDate">Optional end date to filter transactions to (inclusive). Format: YYYY-MM-DD.</param>
    /// <param name="updatedSince">Optional timestamp to filter transactions updated since this date/time (ISO 8601 format).</param>
    /// <param name="lastUploadedOnly">If true, returns only transactions from the most recent statement upload.</param>
    /// <param name="cancellationToken">A token to cancel the enumeration.</param>
    /// <returns>
    /// An asynchronous stream of the <see cref="BankTransaction"/> objects on every page.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="bankAccountUri"/> or <paramref name="view"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="bankAccountUri"/> is relative or has a query string or fragment.</exception>
    /// <exception cref="FreeAgentApiException">Thrown during the enumeration when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown during the enumeration when a response cannot be deserialized, or when a next-page link is one that
    /// <see cref="ClientBase.ExecuteRequestAndFollowLinksAsyncEnumerable{T}"/> does not follow.
    /// </exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/bank_transactions with the same filter parameters as <see cref="GetAllAsync"/>.
    /// It requests a page only when the enumeration reaches it, so stopping early sends no more requests, and
    /// it holds one page in memory instead of the whole list. The arguments are checked when the method is
    /// called; the first request is sent when the enumeration starts.
    /// </para>
    /// <para>
    /// The result is not cached, so every enumeration sends its own requests. If a later page fails, the
    /// transactions already yielded stay yielded.
    /// </para>
    /// </remarks>
    public IAsyncEnumerable<BankTransaction> GetAllAsyncEnumerable(
        Uri bankAccountUri,
        string view = "all",
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        DateTimeOffset? updatedSince = null,
        bool lastUploadedOnly = false,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(bankAccountUri, view, fromDate, toDate, updatedSince, lastUploadedOnly);

        return this.freeAgentClient.ExecuteListRequestAsyncEnumerable<BankTransactionsRoot, BankTransaction>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionsEndPoint}{queryString}"),
            root => root.BankTransactions,
            cancellationToken);
    }

    /// <summary>
    /// Builds the query string, with its leading <c>?</c>, of a request for the bank transactions list, shared
    /// by <see cref="GetAllAsync"/>, <see cref="GetPageAsync"/> and <see cref="GetAllAsyncEnumerable"/> so that
    /// all send the same filters.
    /// </summary>
    private static string ListQuery(
        Uri bankAccountUri,
        string view,
        DateOnly? fromDate,
        DateOnly? toDate,
        DateTimeOffset? updatedSince,
        bool lastUploadedOnly)
    {
        ArgumentNullException.ThrowIfNull(view);

        string queryString = $"?view={Uri.EscapeDataString(view)}&bank_account={QueryValue.AbsoluteUri(bankAccountUri)}";

        if (fromDate.HasValue)
        {
            queryString += $"&from_date={QueryValue.Date(fromDate.Value)}";
        }

        if (toDate.HasValue)
        {
            queryString += $"&to_date={QueryValue.Date(toDate.Value)}";
        }

        if (updatedSince.HasValue)
        {
            queryString += $"&updated_since={QueryValue.Timestamp(updatedSince.Value)}";
        }

        if (lastUploadedOnly)
        {
            queryString += "&last_uploaded=true";
        }

        return queryString;
    }

    /// <summary>
    /// Retrieves unexplained bank transactions from FreeAgent for a specific bank account.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account to retrieve transactions for. This parameter is required per the FreeAgent API specification.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// unexplained <see cref="BankTransaction"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls <see cref="GetAllAsync"/> with view="unexplained" to retrieve only transactions
    /// that have not yet been explained or reconciled.
    /// </remarks>
    public async Task<IEnumerable<BankTransaction>> GetUnexplainedAsync(Uri bankAccountUri, CancellationToken cancellationToken = default) => await this.GetAllAsync(bankAccountUri, "unexplained", cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Retrieves explained bank transactions from FreeAgent for a specific bank account.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account to retrieve transactions for. This parameter is required per the FreeAgent API specification.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// explained <see cref="BankTransaction"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls <see cref="GetAllAsync"/> with view="explained" to retrieve only transactions
    /// that have been explained or reconciled.
    /// </remarks>
    public async Task<IEnumerable<BankTransaction>> GetExplainedAsync(Uri bankAccountUri, CancellationToken cancellationToken = default) => await this.GetAllAsync(bankAccountUri, "explained", cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Retrieves manual bank transactions from FreeAgent for a specific bank account.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account to retrieve transactions for. This parameter is required per the FreeAgent API specification.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// manually-entered <see cref="BankTransaction"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls <see cref="GetAllAsync"/> with view="manual" to retrieve only transactions
    /// that were manually created by users rather than imported from bank feeds or statement uploads.
    /// </remarks>
    public async Task<IEnumerable<BankTransaction>> GetManualTransactionsAsync(Uri bankAccountUri, CancellationToken cancellationToken = default) => await this.GetAllAsync(bankAccountUri, "manual", cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Retrieves imported bank transactions from FreeAgent for a specific bank account.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account to retrieve transactions for. This parameter is required per the FreeAgent API specification.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// imported <see cref="BankTransaction"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls <see cref="GetAllAsync"/> with view="imported" to retrieve only transactions
    /// that were imported from bank feeds or statement uploads rather than manually entered.
    /// </remarks>
    public async Task<IEnumerable<BankTransaction>> GetImportedTransactionsAsync(Uri bankAccountUri, CancellationToken cancellationToken = default) => await this.GetAllAsync(bankAccountUri, "imported", cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Retrieves bank transactions marked for review from FreeAgent for a specific bank account.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account to retrieve transactions for. This parameter is required per the FreeAgent API specification.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="BankTransaction"/> objects that have been flagged for review.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls <see cref="GetAllAsync"/> with view="marked_for_review" to retrieve only transactions
    /// that require attention or verification.
    /// </remarks>
    public async Task<IEnumerable<BankTransaction>> GetMarkedForReviewAsync(Uri bankAccountUri, CancellationToken cancellationToken = default) => await this.GetAllAsync(bankAccountUri, "marked_for_review", cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Retrieves a specific bank transaction by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the bank transaction to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="BankTransaction"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/bank_transactions/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<BankTransaction> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{BankTransactionsEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out BankTransaction? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
                new Uri(freeAgentClient.ApiBaseUrl, $"{BankTransactionsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            BankTransactionRoot? content = await response.Content.ReadFromJsonAsync<BankTransactionRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = content?.BankTransaction;
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Bank transaction with ID {id} not found.");
    }

    /// <summary>
    /// Deletes a bank transaction from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the bank transaction to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// <para>
    /// This method calls DELETE /v2/bank_transactions/{id} to delete the transaction.
    /// </para>
    /// <para>
    /// Important: Transactions can only be deleted if they are fully unexplained or lack explanations entirely.
    /// Transactions that have partial or complete explanations cannot be deleted and will result in an error.
    /// </para>
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Uploads a bank statement file to FreeAgent and creates transactions from it.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account the statement belongs to.</param>
    /// <param name="statementData">The statement file content as a byte array.</param>
    /// <param name="fileName">The name of the statement file (e.g., "statement.ofx", "statement.csv").</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="BankTransaction"/> objects in the response. This is empty if the response has none, as in FreeAgent's
    /// documentation, so an empty result does not mean that the upload failed.
    /// </returns>
    /// <exception cref="FreeAgentApiException">
    /// Thrown when the API request fails. Possible error responses include:
    /// <list type="bullet">
    /// <item><description>400 Bad Request - The request is malformed or contains invalid data.</description></item>
    /// <item><description>404 Not Found - The bank account URI is invalid or the resource does not exist.</description></item>
    /// <item><description>406 Not Acceptable - The statement file is missing or empty.</description></item>
    /// </list>
    /// </exception>
    /// <remarks>
    /// <para>
    /// A successful response means that FreeAgent received the statement, not that it imported it. To see what was
    /// imported, list the bank transactions with <c>lastUploaded: true</c>.
    /// </para>
    /// This method calls POST /v2/bank_transactions/statement?bank_account={bankAccountUri} using multipart/form-data
    /// to upload and parse a bank statement file. The API automatically creates bank transactions from the statement data.
    /// Supported file formats include OFX, QBO, QIF, or supported CSV file.
    /// </remarks>
    public async Task<IEnumerable<BankTransaction>> UploadStatementAsync(Uri bankAccountUri, byte[] statementData, string fileName, CancellationToken cancellationToken = default)
    {
        string queryString = $"?bank_account={QueryValue.AbsoluteUri(bankAccountUri)}";

        // Copy the caller's bytes once, so a retry or 401 replay sends the same file even if the caller
        // changes the array while the call is in progress.
        byte[] statementBytes = statementData.ToArray();

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionsEndPoint}/statement{queryString}"),
            () =>
            {
                MultipartFormDataContent content = new();
                ByteArrayContent fileContent = new(statementBytes);
                content.Add(fileContent, "statement", fileName);
                return content;
            },
            cancellationToken)).ConfigureAwait(false);

        BankTransactionsRoot? results = await response.Content.ReadOptionalJsonAsync<BankTransactionsRoot>(cancellationToken).ConfigureAwait(false);

        return results?.BankTransactions ?? [];
    }

    /// <summary>
    /// Uploads an array of bank transactions to FreeAgent as a JSON statement.
    /// </summary>
    /// <param name="bankAccountUri">The URI of the bank account the transactions belong to.</param>
    /// <param name="transactions">The collection of transactions to upload.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="BankTransaction"/> objects in the response. This is empty if the response has none, as in FreeAgent's
    /// documentation, so an empty result does not mean that the upload failed.
    /// </returns>
    /// <exception cref="FreeAgentApiException">
    /// Thrown when the API request fails. Possible error responses include:
    /// <list type="bullet">
    /// <item><description>400 Bad Request - The request is malformed or contains invalid data.</description></item>
    /// <item><description>404 Not Found - The bank account URI is invalid or the resource does not exist.</description></item>
    /// <item><description>406 Not Acceptable - The statement data is missing or empty.</description></item>
    /// </list>
    /// </exception>
    /// <remarks>
    /// <para>
    /// A successful response means that FreeAgent received the transactions, not that it imported them. To see what was
    /// imported, list the bank transactions with <c>lastUploaded: true</c>.
    /// </para>
    /// <para>
    /// This method calls POST /v2/bank_transactions/statement?bank_account={bankAccountUri} using application/json
    /// to upload an array of transaction objects. The API automatically creates bank transactions and performs
    /// deduplication based on date, amount, and description matching.
    /// </para>
    /// <para>
    /// Best practice is to include all of a day's transactions in a single statement upload. Each transaction
    /// must include at minimum a dated_on field; other fields (description, amount, fitid, transaction_type) are optional.
    /// </para>
    /// <para>
    /// Valid transaction types include: CREDIT, DEBIT, INT, DIV, FEE, SRVCHG, DEP, ATM, POS, XFER, CHECK, PAYMENT,
    /// CASH, DIRECTDEP, DIRECTDEBIT, REPEATPMT, OTHER (default).
    /// </para>
    /// </remarks>
    /// <seealso cref="BankTransactionUpload"/>
    public async Task<IEnumerable<BankTransaction>> UploadStatementAsJsonAsync(Uri bankAccountUri, IEnumerable<BankTransactionUpload> transactions, CancellationToken cancellationToken = default)
    {
        string queryString = $"?bank_account={QueryValue.AbsoluteUri(bankAccountUri)}";

        BankTransactionUploadRoot uploadRoot = new()
        {
            Statement = transactions
        };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankTransactionsEndPoint}/statement{queryString}"), uploadRoot, cancellationToken)).ConfigureAwait(false);

        BankTransactionsRoot? results = await response.Content.ReadOptionalJsonAsync<BankTransactionsRoot>(cancellationToken).ConfigureAwait(false);

        return results?.BankTransactions ?? [];
    }
}

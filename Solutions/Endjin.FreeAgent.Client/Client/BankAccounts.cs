// <copyright file="BankAccounts.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing bank accounts via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent bank accounts, which represent real-world bank accounts
/// linked to the business. Bank accounts are used to track transactions, reconcile statements, and manage
/// cash flow.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="BankAccount"/>
/// <seealso cref="BankTransaction"/>
public class BankAccounts
{
    private const string BankAccountsEndPoint = "v2/bank_accounts";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="BankAccounts"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing bank account data.</param>
    public BankAccounts(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<BankAccounts>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Creates a new bank account in FreeAgent.
    /// </summary>
    /// <param name="bankAccount">The <see cref="BankAccount"/> object containing the bank account details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="BankAccount"/> object with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/bank_accounts to create a new bank account.
    /// Whether it succeeds or fails, the write expires all cached resource data that writes can change.
    /// </remarks>
    public async Task<BankAccount> CreateAsync(BankAccount bankAccount, CancellationToken cancellationToken = default)
    {
        BankAccountRoot root = new() { BankAccount = bankAccount };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, BankAccountsEndPoint), root, cancellationToken)).ConfigureAwait(false);

        BankAccountRoot? result = await response.Content.ReadFromJsonAsync<BankAccountRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.BankAccount ?? throw new InvalidOperationException("Failed to deserialize bank account response.");
    }

    /// <summary>
    /// Retrieves bank accounts from FreeAgent filtered by view.
    /// </summary>
    /// <param name="view">The view filter to apply. Valid values are "standard_bank_accounts", "credit_card_accounts", "paypal_accounts", or "all". Defaults to "all".</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="BankAccount"/> objects matching the specified view.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/bank_accounts?view={view}, handles pagination automatically, and caches the
    /// result for 5 minutes. Use specific view filters to retrieve only accounts of a particular type.
    /// </remarks>
    public async Task<IEnumerable<BankAccount>> GetAllAsync(string view = "all", CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);

        string cacheKey = $"{BankAccountsEndPoint}/{view}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<BankAccount>? results))
        {
            List<BankAccountsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<BankAccountsRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankAccountsEndPoint}?view={Uri.EscapeDataString(view)}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.BankAccounts)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific bank account by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the bank account to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="BankAccount"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no bank account with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/bank_accounts/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<BankAccount> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{BankAccountsEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out BankAccount? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
                new Uri(freeAgentClient.ApiBaseUrl, $"{BankAccountsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            BankAccountRoot? root = await response.Content.ReadFromJsonAsync<BankAccountRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = root?.BankAccount;
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Bank account with ID {id} not found.");
    }

    /// <summary>
    /// Updates an existing bank account in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the bank account to update.</param>
    /// <param name="bankAccount">The <see cref="BankAccount"/> object containing the updated bank account details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="BankAccount"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/bank_accounts/{id} to update the bank account.
    /// To change some values of a fetched bank account, or to clear a value, use
    /// <see cref="UpdateAsync(string, BankAccount, BankAccount, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<BankAccount> UpdateAsync(string id, BankAccount bankAccount, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        BankAccountRoot root = new() { BankAccount = bankAccount };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankAccountsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        BankAccountRoot? result = await response.Content.ReadOptionalJsonAsync<BankAccountRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.BankAccount ?? throw new InvalidOperationException("Failed to deserialize bank account response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a bank account.
    /// </summary>
    /// <param name="id">The unique identifier of the bank account.</param>
    /// <param name="original">The bank account as FreeAgent returned it.</param>
    /// <param name="updated">The same bank account with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated bank account. If nothing differs, no update is sent.</returns>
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
    public async Task<BankAccount> UpdateAsync(string id, BankAccount original, BankAccount updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("bank_account", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankAccountsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        BankAccountRoot? result = await response.Content.ReadOptionalJsonAsync<BankAccountRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.BankAccount ?? throw new InvalidOperationException("Failed to deserialize bank account response.");
    }

    /// <summary>
    /// Deletes a bank account from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the bank account to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/bank_accounts/{id} to delete the bank account.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BankAccountsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

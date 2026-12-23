// <copyright file="Categories.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for accessing accounting categories (nominal codes) via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides read-only access to FreeAgent's chart of accounts, which consists of
/// categories (also known as nominal accounts or nominal codes). Categories are used to classify
/// financial transactions for reporting and tax purposes.
/// </para>
/// <para>
/// Results are cached for 30 minutes as categories rarely change during typical usage. The cache
/// improves performance when repeatedly accessing the category list or looking up individual categories
/// by nominal code.
/// </para>
/// </remarks>
/// <seealso cref="Category"/>
public class Categories
{
    private const string CategoriesEndPoint = "v2/categories";
    private readonly FreeAgentClient freeAgentClient;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Categories"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing category data.</param>
    public Categories(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(30)); // Categories don't change often
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Categories>(cache);
    }

    /// <summary>
    /// Retrieves all accounting categories from FreeAgent.
    /// </summary>
    /// <param name="includeSubAccounts">
    /// If <c>true</c>, includes sub-accounts in the response. Defaults to <c>false</c>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Category"/> objects representing the complete chart of accounts.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/categories and caches the result for 30 minutes. Categories include
    /// nominal codes for assets, liabilities, income, expenses, and other account types used in
    /// double-entry bookkeeping. The four groups are combined in this order: admin expenses, cost of
    /// sales, income, general. To find out which group a category is in, use
    /// <see cref="GetAllGroupedAsync"/>, which shares this method's cache entry.
    /// </remarks>
    public async Task<IEnumerable<Category>> GetAllAsync(bool includeSubAccounts = false, CancellationToken cancellationToken = default)
    {
        CategoriesRoot root = await this.GetAllGroupedAsync(includeSubAccounts, cancellationToken).ConfigureAwait(false);

        // Combine all four category arrays into a single collection
        return root.AdminExpensesCategories
            .Concat(root.CostOfSalesCategories)
            .Concat(root.IncomeCategories)
            .Concat(root.GeneralCategories)
            .ToList();
    }

    /// <summary>
    /// Retrieves all accounting categories from FreeAgent, keeping the groups the API returns them in.
    /// </summary>
    /// <param name="includeSubAccounts">
    /// If <c>true</c>, includes sub-accounts in the response. Defaults to <c>false</c>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a
    /// <see cref="CategoriesRoot"/> with the admin expenses, cost of sales, income and general categories
    /// in separate lists. A group missing from the response is returned as an empty list.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/categories and caches the result for 30 minutes. The cache entry is
    /// shared with <see cref="GetAllAsync"/>, and any write through this client, whether it succeeds or
    /// fails, expires it.
    /// </remarks>
    public async Task<CategoriesRoot> GetAllGroupedAsync(bool includeSubAccounts = false, CancellationToken cancellationToken = default)
    {
        // Cached under the class generation, which CreateAsync, UpdateAsync and DeleteAsync invalidate.
        string endpoint = includeSubAccounts ? $"{CategoriesEndPoint}?sub_accounts=true" : CategoriesEndPoint;
        string cacheKey = endpoint;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out CategoriesRoot? results) || results is null)
        {
            results = new CategoriesRoot();
            await foreach (CategoriesRoot page in this.freeAgentClient.ExecuteRequestAndFollowLinksAsyncEnumerable<CategoriesRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, endpoint), cancellationToken).ConfigureAwait(false))
            {
                results.AdminExpensesCategories.AddRange(page.AdminExpensesCategories);
                results.CostOfSalesCategories.AddRange(page.CostOfSalesCategories);
                results.IncomeCategories.AddRange(page.IncomeCategories);
                results.GeneralCategories.AddRange(page.GeneralCategories);
            }

            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        // A copy, so that a caller that changes it does not change what is cached.
        return results with
        {
            AdminExpensesCategories = [.. results.AdminExpensesCategories],
            CostOfSalesCategories = [.. results.CostOfSalesCategories],
            IncomeCategories = [.. results.IncomeCategories],
            GeneralCategories = [.. results.GeneralCategories],
        };
    }

    /// <summary>
    /// Retrieves a specific accounting category by its nominal code.
    /// </summary>
    /// <param name="nominalCode">The nominal code of the category to retrieve (e.g., "001", "310").</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Category"/> object with the specified nominal code.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="nominalCode"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success, for example when the category is not found.</exception>
    /// <exception cref="HttpRequestException">Thrown when the response does not contain a category.</exception>
    /// <remarks>
    /// This method calls GET /v2/categories/:nominal_code directly to retrieve a specific category.
    /// Results are cached for 30 minutes, making repeated lookups efficient.
    /// </remarks>
    public async Task<Category> GetByNominalCodeAsync(string nominalCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nominalCode);

        string cacheKey = $"{CategoriesEndPoint}/{nominalCode}";
        string endpoint = $"{CategoriesEndPoint}/{Uri.EscapeDataString(nominalCode)}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Category? result) || result is null)
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(this.freeAgentClient.ApiBaseUrl, endpoint), cancellationToken).ConfigureAwait(false);

            CategoryRoot? root = await response.Content.ReadFromJsonAsync<CategoryRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            result = root?.Category ?? throw new HttpRequestException($"Category with nominal code {nominalCode} not found.");
            this.cacheGeneration.Set(cacheKey, result, generation, this.cacheEntryOptions);
        }

        return result;
    }

    /// <summary>
    /// Creates a new category in FreeAgent.
    /// </summary>
    /// <param name="request">The category creation request containing the category details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// newly created <see cref="Category"/> object.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls POST /v2/categories to create a new category.
    /// Supported category groups include: "income", "cost_of_sales", "admin_expenses", "current_assets", "liabilities", and "equities".
    /// </para>
    /// </remarks>
    public async Task<Category> CreateAsync(CategoryCreateRequest request, CancellationToken cancellationToken = default)
    {
        CategoryCreateRequestRoot requestRoot = new() { Category = request };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, CategoriesEndPoint),
            requestRoot,
            cancellationToken)).ConfigureAwait(false);

        CategoryRoot? root = await response.Content.ReadFromJsonAsync<CategoryRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.Category ?? throw new HttpRequestException("Failed to create category.");
    }

    /// <summary>
    /// Updates an existing category in FreeAgent.
    /// </summary>
    /// <param name="nominalCode">The nominal code of the category to update.</param>
    /// <param name="request">The category update request containing the updated category details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Category"/> object.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="nominalCode"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls PUT /v2/categories/:nominal_code to update an existing category.
    /// Only empty categories (categories with no associated transactions) can be modified.
    /// </para>
    /// </remarks>
    public async Task<Category> UpdateAsync(string nominalCode, CategoryUpdateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nominalCode);

        string endpoint = $"{CategoriesEndPoint}/{Uri.EscapeDataString(nominalCode)}";
        CategoryUpdateRequestRoot requestRoot = new() { Category = request };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, endpoint),
            requestRoot,
            cancellationToken)).ConfigureAwait(false);

        CategoryRoot? root = await response.Content.ReadOptionalJsonAsync<CategoryRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByNominalCodeAsync(request.NominalCode ?? nominalCode, cancellationToken).ConfigureAwait(false);
        }

        return root?.Category ?? throw new HttpRequestException($"Failed to update category with nominal code {nominalCode}.");
    }

    /// <summary>
    /// Deletes a category from FreeAgent.
    /// </summary>
    /// <param name="nominalCode">The nominal code of the category to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// deleted <see cref="Category"/> object.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="nominalCode"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls DELETE /v2/categories/:nominal_code to delete a category.
    /// Only user-created, empty categories (categories with no associated transactions) can be deleted.
    /// </para>
    /// </remarks>
    public async Task<Category> DeleteAsync(string nominalCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nominalCode);

        string endpoint = $"{CategoriesEndPoint}/{Uri.EscapeDataString(nominalCode)}";

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, endpoint), cancellationToken)).ConfigureAwait(false);

        CategoryRoot? root = await response.Content.ReadOptionalJsonAsync<CategoryRoot>(cancellationToken).ConfigureAwait(false);

        return root?.Category ?? throw new HttpRequestException($"Failed to delete category with nominal code {nominalCode}.");
    }
}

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
    private readonly IMemoryCache cache;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();
    private readonly CacheGeneration listCacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Categories"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing category data.</param>
    public Categories(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cache = cache;
        this.cacheEntryOptions.SetSlidingExpiration(TimeSpan.FromMinutes(30)); // Categories don't change often
        this.listCacheGeneration = new CacheGeneration(cache);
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
    /// shared with <see cref="GetAllAsync"/> and is invalidated by <see cref="CreateAsync"/>,
    /// <see cref="UpdateAsync"/> and <see cref="DeleteAsync"/>.
    /// </remarks>
    public async Task<CategoriesRoot> GetAllGroupedAsync(bool includeSubAccounts = false, CancellationToken cancellationToken = default)
    {
        // The list is cached under the list generation, which CreateAsync, UpdateAsync and DeleteAsync invalidate.
        string endpoint = includeSubAccounts ? $"{CategoriesEndPoint}?sub_accounts=true" : CategoriesEndPoint;
        string cacheKey = endpoint;

        CancellationToken generation = this.listCacheGeneration.Capture();

        if (!this.cache.TryGetValue(cacheKey, out CategoriesRoot? results) || results is null)
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(this.freeAgentClient.ApiBaseUrl, endpoint), cancellationToken).ConfigureAwait(false);

            CategoriesRoot? root = await response.Content.ReadFromJsonAsync<CategoriesRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            // The source-generated serializer sets a group that is missing from the response to null,
            // so replace any missing group with an empty list.
            results = root is null
                ? new CategoriesRoot()
                : root with
                {
                    AdminExpensesCategories = root.AdminExpensesCategories ?? [],
                    CostOfSalesCategories = root.CostOfSalesCategories ?? [],
                    IncomeCategories = root.IncomeCategories ?? [],
                    GeneralCategories = root.GeneralCategories ?? [],
                };
            this.listCacheGeneration.Set(cacheKey, results, generation, slidingExpiration: TimeSpan.FromMinutes(30));
        }

        return results;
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

        if (!this.cache.TryGetValue<Category>(cacheKey, out Category? result) || result is null)
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(this.freeAgentClient.ApiBaseUrl, endpoint), cancellationToken).ConfigureAwait(false);

            CategoryRoot? root = await response.Content.ReadFromJsonAsync<CategoryRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            result = root?.Category ?? throw new HttpRequestException($"Category with nominal code {nominalCode} not found.");
            this.cache.Set(cacheKey, result, cacheEntryOptions);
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
    /// <para>
    /// The cache is invalidated after creating a category to ensure subsequent calls to <see cref="GetAllAsync"/> return the updated list.
    /// </para>
    /// </remarks>
    public async Task<Category> CreateAsync(CategoryCreateRequest request, CancellationToken cancellationToken = default)
    {
        CategoryCreateRequestRoot requestRoot = new() { Category = request };

        using HttpResponseMessage response = await this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, CategoriesEndPoint),
            requestRoot,
            cancellationToken).ConfigureAwait(false);

        // Invalidate the lists, including any list request in flight, so GetAllAsync returns the updated list.
        this.listCacheGeneration.Invalidate();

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
    /// <para>
    /// The cache is invalidated after updating a category to ensure subsequent calls return the updated data.
    /// </para>
    /// </remarks>
    public async Task<Category> UpdateAsync(string nominalCode, CategoryUpdateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nominalCode);

        string endpoint = $"{CategoriesEndPoint}/{Uri.EscapeDataString(nominalCode)}";
        CategoryUpdateRequestRoot requestRoot = new() { Category = request };

        using HttpResponseMessage response = await this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, endpoint),
            requestRoot,
            cancellationToken).ConfigureAwait(false);

        // Invalidate the lists, including any list request in flight, and this category.
        this.listCacheGeneration.Invalidate();
        this.cache.Remove($"{CategoriesEndPoint}/{nominalCode}");

        CategoryRoot? root = await response.Content.ReadFromJsonAsync<CategoryRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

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
    /// <para>
    /// The cache is invalidated after deleting a category to ensure subsequent calls return the updated list.
    /// </para>
    /// </remarks>
    public async Task<Category> DeleteAsync(string nominalCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nominalCode);

        string endpoint = $"{CategoriesEndPoint}/{Uri.EscapeDataString(nominalCode)}";

        using HttpResponseMessage response = await this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, endpoint), cancellationToken).ConfigureAwait(false);

        // Invalidate the lists, including any list request in flight, and this category.
        this.listCacheGeneration.Invalidate();
        this.cache.Remove($"{CategoriesEndPoint}/{nominalCode}");

        CategoryRoot? root = await response.Content.ReadFromJsonAsync<CategoryRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.Category ?? throw new HttpRequestException($"Failed to delete category with nominal code {nominalCode}.");
    }
}
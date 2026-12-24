// <copyright file="Expenses.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing expenses via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent expenses, which represent business-related costs
/// incurred by employees or the business itself. Expenses can include mileage, receipts, and other
/// claimable costs.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="Expense"/>
/// <seealso cref="Category"/>
public class Expenses
{
    private const string ExpensesEndPoint = "v2/expenses";
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Expenses"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing expense data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public Expenses(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<Expenses>(cache);
    }

    /// <summary>
    /// Creates a new expense in FreeAgent.
    /// </summary>
    /// <param name="expense">The <see cref="Expense"/> object containing the expense details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Expense"/> object with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="expense"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/expenses to create a new expense. Expenses can be associated with
    /// users, projects, and categories for proper accounting and expense tracking.
    /// </remarks>
    public async Task<Expense> CreateAsync(Expense expense, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expense);

        ExpenseRoot root = new() { Expense = expense };
        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PostJsonAsync(new Uri(this.client.ApiBaseUrl, $"/{ExpensesEndPoint}"), root, cancellationToken)).ConfigureAwait(false);

        ExpenseRoot? result = await response.Content.ReadFromJsonAsync<ExpenseRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Expense ?? throw new InvalidOperationException("Failed to deserialize expense response.");
    }

    /// <summary>
    /// Creates multiple expenses in FreeAgent in a single request.
    /// </summary>
    /// <param name="expenses">A collection of <see cref="Expense"/> objects containing the expense details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection
    /// of created <see cref="Expense"/> objects with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="expenses"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="expenses"/> is empty.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/expenses with an array of expenses for batch creation. This is more
    /// efficient than creating expenses individually when multiple expenses need to be created at once.
    /// </remarks>
    public async Task<IEnumerable<Expense>> CreateBatchAsync(IEnumerable<Expense> expenses, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expenses);

        List<Expense> expensesList = expenses.ToList();
        if (expensesList.Count == 0)
        {
            throw new ArgumentException("Expenses collection cannot be empty.", nameof(expenses));
        }

        ExpensesRoot root = new() { Expenses = expensesList };
        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PostJsonAsync(new Uri(this.client.ApiBaseUrl, $"/{ExpensesEndPoint}"), root, cancellationToken)).ConfigureAwait(false);

        ExpensesRoot? result = await response.Content.ReadFromJsonAsync<ExpensesRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Expenses ?? throw new InvalidOperationException("Failed to deserialize expenses response.");
    }

    /// <summary>
    /// Retrieves expenses from FreeAgent with optional filters.
    /// </summary>
    /// <param name="view">Optional view filter: "recent" for recent expenses or "recurring" for recurring expenses.</param>
    /// <param name="fromDate">Optional start date to filter expenses from this date onwards (YYYY-MM-DD).</param>
    /// <param name="toDate">Optional end date to filter expenses up to this date (YYYY-MM-DD).</param>
    /// <param name="updatedSince">Optional filter for expenses updated since the specified date-time (ISO 8601).</param>
    /// <param name="project">Optional project URI to filter expenses associated with a specific project.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Expense"/> objects matching the specified filters.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/expenses with optional query parameters, follows pagination links to
    /// retrieve every page, and caches the combined result for 5 minutes.
    /// Different filter combinations create separate cache entries.
    /// </remarks>
    public async Task<IEnumerable<Expense>> GetAllAsync(
        string? view = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        DateTimeOffset? updatedSince = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string url = ListUrl(view, fromDate, toDate, updatedSince, project);

        string cacheKey = $"expenses_{url}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Expense>? cached))
        {
            return cached!;
        }

        List<ExpensesRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<ExpensesRoot>(
            new Uri(this.client.ApiBaseUrl, url),
            cancellationToken).ConfigureAwait(false);

        IEnumerable<Expense> expenses = [.. pages.SelectMany(page => page.Expenses ?? [])];

        this.cacheGeneration.Set(cacheKey, expenses, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return expenses;
    }

    /// <summary>
    /// Retrieves one page of expenses from FreeAgent with optional filters, without following pagination links.
    /// </summary>
    /// <param name="page">The one-based number of the page to get.</param>
    /// <param name="perPage">The number of expenses per page, from 1 to <see cref="ClientBase.MaximumPerPage"/>.</param>
    /// <param name="view">Optional view filter: "recent" for recent expenses or "recurring" for recurring expenses.</param>
    /// <param name="fromDate">Optional start date to filter expenses from this date onwards (YYYY-MM-DD).</param>
    /// <param name="toDate">Optional end date to filter expenses up to this date (YYYY-MM-DD).</param>
    /// <param name="updatedSince">Optional filter for expenses updated since the specified date-time (ISO 8601).</param>
    /// <param name="project">Optional project URI to filter expenses associated with a specific project.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the page of
    /// <see cref="Expense"/> objects, the total number of matching expenses if FreeAgent sends it, and whether
    /// a later page exists.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="page"/> is less than 1, or <paramref name="perPage"/> is less than 1 or more
    /// than <see cref="ClientBase.MaximumPerPage"/>.
    /// </exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="project"/> is relative or has a query string or fragment.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method sends exactly one request, GET /v2/expenses with the same filter parameters as
    /// <see cref="GetAllAsync"/> plus <c>page</c> and <c>per_page</c>. The result is not cached, so every call
    /// sends a request.
    /// </remarks>
    public async Task<FreeAgentPage<Expense>> GetPageAsync(
        int page,
        int perPage,
        string? view = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        DateTimeOffset? updatedSince = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string url = ListUrl(view, fromDate, toDate, updatedSince, project);

        return await this.client.ExecutePageRequestAsync<ExpensesRoot, Expense>(
            new Uri(this.client.ApiBaseUrl, url),
            page,
            perPage,
            root => root.Expenses,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all expenses from FreeAgent with optional filters, as an asynchronous stream
    /// that requests each page only when it is needed.
    /// </summary>
    /// <param name="view">Optional view filter: "recent" for recent expenses or "recurring" for recurring expenses.</param>
    /// <param name="fromDate">Optional start date to filter expenses from this date onwards (YYYY-MM-DD).</param>
    /// <param name="toDate">Optional end date to filter expenses up to this date (YYYY-MM-DD).</param>
    /// <param name="updatedSince">Optional filter for expenses updated since the specified date-time (ISO 8601).</param>
    /// <param name="project">Optional project URI to filter expenses associated with a specific project.</param>
    /// <param name="cancellationToken">A token to cancel the enumeration.</param>
    /// <returns>
    /// An asynchronous stream of the <see cref="Expense"/> objects on every page.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="project"/> is relative or has a query string or fragment.</exception>
    /// <exception cref="FreeAgentApiException">Thrown during the enumeration when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown during the enumeration when a response cannot be deserialized, or when a next-page link is one that
    /// <see cref="ClientBase.ExecuteRequestAndFollowLinksAsyncEnumerable{T}"/> does not follow.
    /// </exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/expenses with the same filter parameters as <see cref="GetAllAsync"/>.
    /// It requests a page only when the enumeration reaches it, so stopping early sends no more requests, and
    /// it holds one page in memory instead of the whole list. The arguments are checked when the method is
    /// called; the first request is sent when the enumeration starts.
    /// </para>
    /// <para>
    /// The result is not cached, so every enumeration sends its own requests. If a later page fails, the
    /// expenses already yielded stay yielded.
    /// </para>
    /// </remarks>
    public IAsyncEnumerable<Expense> GetAllAsyncEnumerable(
        string? view = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        DateTimeOffset? updatedSince = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string url = ListUrl(view, fromDate, toDate, updatedSince, project);

        return this.client.ExecuteListRequestAsyncEnumerable<ExpensesRoot, Expense>(
            new Uri(this.client.ApiBaseUrl, url),
            root => root.Expenses,
            cancellationToken);
    }

    /// <summary>
    /// Builds the path and query string of a request for the expenses list, shared by <see cref="GetAllAsync"/>,
    /// <see cref="GetPageAsync"/> and <see cref="GetAllAsyncEnumerable"/> so that all send the same filters.
    /// </summary>
    private static string ListUrl(
        string? view,
        DateOnly? fromDate,
        DateOnly? toDate,
        DateTimeOffset? updatedSince,
        Uri? project)
    {
        List<string> queryParams = [];

        if (!string.IsNullOrWhiteSpace(view))
        {
            queryParams.Add($"view={Uri.EscapeDataString(view)}");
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

        if (project != null)
        {
            queryParams.Add($"project={QueryValue.AbsoluteUri(project)}");
        }

        string url = $"/{ExpensesEndPoint}";
        if (queryParams.Count > 0)
        {
            url += "?" + string.Join("&", queryParams);
        }

        return url;
    }

    /// <summary>
    /// Retrieves a specific expense by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the expense to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Expense"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/expenses/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<Expense> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"expense_{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out Expense? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, $"/{ExpensesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

        ExpenseRoot? root = await response.Content.ReadFromJsonAsync<ExpenseRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        Expense expense = root?.Expense ?? throw new InvalidOperationException($"Expense {id} not found");

        this.cacheGeneration.Set(cacheKey, expense, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return expense;
    }

    /// <summary>
    /// Updates an existing expense in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the expense to update.</param>
    /// <param name="expense">The <see cref="Expense"/> object containing the updated expense details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Expense"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="expense"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/expenses/{id} to update the expense.
    /// To change some values of a fetched expense, or to clear a value, use
    /// <see cref="UpdateAsync(string, Expense, Expense, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Expense> UpdateAsync(string id, Expense expense, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(expense);

        ExpenseRoot data = new() { Expense = expense };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, $"/{ExpensesEndPoint}/{Uri.EscapeDataString(id)}"), data, cancellationToken)).ConfigureAwait(false);

        ExpenseRoot? root = await response.Content.ReadOptionalJsonAsync<ExpenseRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Expense ?? throw new InvalidOperationException("Failed to update expense");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a expense.
    /// </summary>
    /// <param name="id">The unique identifier of the expense.</param>
    /// <param name="original">The expense as FreeAgent returned it.</param>
    /// <param name="updated">The same expense with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated expense. If nothing differs, no update is sent.</returns>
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
    public async Task<Expense> UpdateAsync(string id, Expense original, Expense updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("expense", original, updated) is not JsonObject data)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, $"/{ExpensesEndPoint}/{Uri.EscapeDataString(id)}"), data, cancellationToken)).ConfigureAwait(false);

        ExpenseRoot? root = await response.Content.ReadOptionalJsonAsync<ExpenseRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Expense ?? throw new InvalidOperationException("Failed to update expense");
    }

    /// <summary>
    /// Deletes an expense from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the expense to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/expenses/{id} to delete the expense.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.DeleteAsync(new Uri(this.client.ApiBaseUrl, $"/{ExpensesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves the current mileage settings from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="MileageSettings"/> including engine types, engine sizes, and mileage rates.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/expenses/mileage_settings to retrieve configuration data for mileage expenses,
    /// including available vehicle types, engine specifications, and current reimbursement rates.
    /// The settings are cached for 30 minutes as they change infrequently.
    /// </remarks>
    public async Task<MileageSettings> GetMileageSettingsAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = "expenses_mileage_settings";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out MileageSettings? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, $"/{ExpensesEndPoint}/mileage_settings"), cancellationToken).ConfigureAwait(false);

        MileageSettingsRoot? root = await response.Content.ReadFromJsonAsync<MileageSettingsRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        MileageSettings settings = root?.MileageSettings ?? throw new InvalidOperationException("Failed to deserialize mileage settings response.");

        this.cacheGeneration.Set(cacheKey, settings, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(30));

        return settings;
    }

}

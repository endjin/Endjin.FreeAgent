// <copyright file="Bills.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing bills via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent bills, which represent purchase documents and expenses
/// payable to suppliers. Bills track money owed by the business and can be associated with contacts and
/// projects.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="Bill"/>
/// <seealso cref="Contact"/>
/// <seealso cref="Project"/>
public class Bills
{
    private const string BillsEndPoint = "v2/bills";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="Bills"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing bill data.</param>
    public Bills(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Bills>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Creates a new bill in FreeAgent.
    /// </summary>
    /// <param name="bill">The <see cref="Bill"/> object containing the bill details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Bill"/> object with server-assigned values (e.g., ID, URL, reference).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/bills to create a new bill.
    /// Whether it succeeds or fails, the write expires all cached resource data that writes can change.
    /// </remarks>
    public async Task<Bill> CreateAsync(Bill bill, CancellationToken cancellationToken = default)
    {
        BillRoot root = new() { Bill = bill };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, BillsEndPoint), root, cancellationToken)).ConfigureAwait(false);

        BillRoot? result = await response.Content.ReadFromJsonAsync<BillRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Bill ?? throw new InvalidOperationException("Failed to deserialize bill response.");
    }

    /// <summary>
    /// Retrieves bills from FreeAgent with optional filtering by view and other criteria.
    /// </summary>
    /// <param name="view">
    /// The view filter to apply. Valid values: "all" (default), "open", "overdue", "open_or_overdue",
    /// "open_or_overdue_payments", "open_or_overdue_refunds", "paid", "recurring", "hire_purchase", "cis".
    /// </param>
    /// <param name="nestedBillItems">If true, includes bill line items in the response. Defaults to false.</param>
    /// <param name="updatedSince">Optional filter to retrieve only bills updated after this timestamp (ISO 8601 format).</param>
    /// <param name="fromDate">Optional start date to filter bills dated on or after this date.</param>
    /// <param name="toDate">Optional end date to filter bills dated on or before this date.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Bill"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/bills with the specified query parameters, handles pagination automatically,
    /// and caches the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Bill>> GetAllAsync(
        string view = "all",
        bool nestedBillItems = false,
        DateTimeOffset? updatedSince = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(view, nestedBillItems, updatedSince, fromDate, toDate, contact: null, project: null);
        string cacheKey = $"{BillsEndPoint}?{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Bill>? results))
        {
            List<BillsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<BillsRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{BillsEndPoint}?{queryString}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Bills)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves one page of bills from FreeAgent with optional filtering, without following pagination links.
    /// </summary>
    /// <param name="page">The one-based number of the page to get.</param>
    /// <param name="perPage">The number of bills per page, from 1 to <see cref="ClientBase.MaximumPerPage"/>.</param>
    /// <param name="view">
    /// The view filter to apply. Valid values: "all" (default), "open", "overdue", "open_or_overdue",
    /// "open_or_overdue_payments", "open_or_overdue_refunds", "paid", "recurring", "hire_purchase", "cis".
    /// </param>
    /// <param name="nestedBillItems">If true, includes bill line items in the response. Defaults to false.</param>
    /// <param name="updatedSince">Optional filter to retrieve only bills updated after this timestamp (ISO 8601 format).</param>
    /// <param name="fromDate">Optional start date to filter bills dated on or after this date.</param>
    /// <param name="toDate">Optional end date to filter bills dated on or before this date.</param>
    /// <param name="contact">
    /// Optional URI of a contact, to get only the bills from that contact: the <c>contact</c> parameter that
    /// <see cref="GetAllByContactAsync"/> sends. It cannot be combined with <paramref name="project"/>.
    /// </param>
    /// <param name="project">
    /// Optional URI of a project, to get only the bills related to that project: the <c>project</c> parameter
    /// that <see cref="GetAllByProjectAsync"/> sends. It cannot be combined with <paramref name="contact"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the page of
    /// <see cref="Bill"/> objects, the total number of matching bills if FreeAgent sends it, and whether a later
    /// page exists.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when both <paramref name="contact"/> and <paramref name="project"/> are given, or when either is
    /// relative or has a query string or fragment.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="page"/> is less than 1, or <paramref name="perPage"/> is less than 1 or more
    /// than <see cref="ClientBase.MaximumPerPage"/>.
    /// </exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// <para>
    /// This method sends exactly one request, GET /v2/bills with the same filter parameters as
    /// <see cref="GetAllAsync"/>, then <c>contact</c> or <c>project</c> if given, plus <c>page</c> and
    /// <c>per_page</c>. The result is not cached, so every call sends a request.
    /// </para>
    /// <para>
    /// FreeAgent documents listing the bills of a contact and of a project as separate requests, each with only
    /// that parameter, so this method refuses to send both. It does send <c>contact</c> or <c>project</c> with
    /// the other filters, including <c>view=all</c>, which is FreeAgent's default view; FreeAgent does not
    /// document how it combines them with the other filters.
    /// </para>
    /// </remarks>
    public async Task<FreeAgentPage<Bill>> GetPageAsync(
        int page,
        int perPage,
        string view = "all",
        bool nestedBillItems = false,
        DateTimeOffset? updatedSince = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        Uri? contact = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(view, nestedBillItems, updatedSince, fromDate, toDate, contact, project);

        return await this.freeAgentClient.ExecutePageRequestAsync<BillsRoot, Bill>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BillsEndPoint}?{queryString}"),
            page,
            perPage,
            root => root.Bills,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all bills from FreeAgent with optional filtering, as an asynchronous stream
    /// that requests each page only when it is needed.
    /// </summary>
    /// <param name="view">
    /// The view filter to apply. Valid values: "all" (default), "open", "overdue", "open_or_overdue",
    /// "open_or_overdue_payments", "open_or_overdue_refunds", "paid", "recurring", "hire_purchase", "cis".
    /// </param>
    /// <param name="nestedBillItems">If true, includes bill line items in the response. Defaults to false.</param>
    /// <param name="updatedSince">Optional filter to retrieve only bills updated after this timestamp (ISO 8601 format).</param>
    /// <param name="fromDate">Optional start date to filter bills dated on or after this date.</param>
    /// <param name="toDate">Optional end date to filter bills dated on or before this date.</param>
    /// <param name="contact">
    /// Optional URI of a contact, to get only the bills from that contact: the <c>contact</c> parameter that
    /// <see cref="GetAllByContactAsync"/> sends. It cannot be combined with <paramref name="project"/>.
    /// </param>
    /// <param name="project">
    /// Optional URI of a project, to get only the bills related to that project: the <c>project</c> parameter
    /// that <see cref="GetAllByProjectAsync"/> sends. It cannot be combined with <paramref name="contact"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the enumeration.</param>
    /// <returns>
    /// An asynchronous stream of the <see cref="Bill"/> objects on every page.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when both <paramref name="contact"/> and <paramref name="project"/> are given, or when either is
    /// relative or has a query string or fragment.
    /// </exception>
    /// <exception cref="FreeAgentApiException">Thrown during the enumeration when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown during the enumeration when a response cannot be deserialized, or when a next-page link is one that
    /// <see cref="ClientBase.ExecuteRequestAndFollowLinksAsyncEnumerable{T}"/> does not follow.
    /// </exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/bills with the same filter parameters as <see cref="GetAllAsync"/>, then
    /// <c>contact</c> or <c>project</c> if given.
    /// It requests a page only when the enumeration reaches it, so stopping early sends no more requests, and
    /// it holds one page in memory instead of the whole list. The arguments are checked when the method is
    /// called; the first request is sent when the enumeration starts.
    /// </para>
    /// <para>
    /// The result is not cached, so every enumeration sends its own requests. If a later page fails, the
    /// bills already yielded stay yielded.
    /// </para>
    /// <para>
    /// FreeAgent documents listing the bills of a contact and of a project as separate requests, so this method
    /// refuses to send both, as <see cref="GetPageAsync"/> does.
    /// </para>
    /// </remarks>
    public IAsyncEnumerable<Bill> GetAllAsyncEnumerable(
        string view = "all",
        bool nestedBillItems = false,
        DateTimeOffset? updatedSince = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        Uri? contact = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(view, nestedBillItems, updatedSince, fromDate, toDate, contact, project);

        return this.freeAgentClient.ExecuteListRequestAsyncEnumerable<BillsRoot, Bill>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BillsEndPoint}?{queryString}"),
            root => root.Bills,
            cancellationToken);
    }

    /// <summary>
    /// Builds the query string, without its leading <c>?</c>, of a request for the bills list, shared by
    /// <see cref="GetAllAsync"/>, <see cref="GetPageAsync"/> and <see cref="GetAllAsyncEnumerable"/> so that all
    /// send the same filters.
    /// </summary>
    private static string ListQuery(
        string view,
        bool nestedBillItems,
        DateTimeOffset? updatedSince,
        DateOnly? fromDate,
        DateOnly? toDate,
        Uri? contact,
        Uri? project)
    {
        ArgumentNullException.ThrowIfNull(view);

        if (contact is not null && project is not null)
        {
            throw new ArgumentException("Give a contact or a project, not both: FreeAgent lists the bills of a contact and of a project separately.", nameof(project));
        }

        List<string> queryParams = [$"view={Uri.EscapeDataString(view)}"];

        if (nestedBillItems)
        {
            queryParams.Add("nested_bill_items=true");
        }

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (fromDate.HasValue)
        {
            queryParams.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate.HasValue)
        {
            queryParams.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        if (contact is not null)
        {
            queryParams.Add($"contact={QueryValue.AbsoluteUri(contact)}");
        }

        if (project is not null)
        {
            queryParams.Add($"project={QueryValue.AbsoluteUri(project)}");
        }

        return string.Join("&", queryParams);
    }

    /// <summary>
    /// Retrieves a specific bill by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the bill to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Bill"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/bills/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<Bill> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{BillsEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Bill? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
                new Uri(freeAgentClient.ApiBaseUrl, $"{BillsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            BillRoot? root = await response.Content.ReadFromJsonAsync<BillRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = root?.Bill;
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Bill with ID {id} not found.");
    }

    /// <summary>
    /// Updates an existing bill in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the bill to update.</param>
    /// <param name="bill">The <see cref="Bill"/> object containing the updated bill details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Bill"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/bills/{id} to update the bill.
    /// To change some values of a fetched bill, or to clear a value, use
    /// <see cref="UpdateAsync(string, Bill, Bill, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Bill> UpdateAsync(string id, Bill bill, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        BillRoot root = new() { Bill = bill };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BillsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        BillRoot? result = await response.Content.ReadOptionalJsonAsync<BillRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Bill ?? throw new InvalidOperationException("Failed to deserialize bill response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a bill.
    /// </summary>
    /// <param name="id">The unique identifier of the bill.</param>
    /// <param name="original">The bill as FreeAgent returned it.</param>
    /// <param name="updated">The same bill with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated bill. If nothing differs, no update is sent.</returns>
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
    public async Task<Bill> UpdateAsync(string id, Bill original, Bill updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("bill", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BillsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        BillRoot? result = await response.Content.ReadOptionalJsonAsync<BillRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Bill ?? throw new InvalidOperationException("Failed to deserialize bill response.");
    }

    /// <summary>
    /// Deletes a bill from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the bill to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/bills/{id} to delete the bill.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{BillsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all bills associated with a specific contact from FreeAgent.
    /// </summary>
    /// <param name="contactUri">The URI of the contact to filter bills by.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Bill"/> objects associated with the specified contact.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/bills?contact={contactUri}, handles pagination automatically, and caches
    /// the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Bill>> GetAllByContactAsync(Uri contactUri, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{BillsEndPoint}/contact/{contactUri}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Bill>? results))
        {
            List<BillsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<BillsRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{BillsEndPoint}?contact={QueryValue.AbsoluteUri(contactUri)}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Bills)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all bills associated with a specific project from FreeAgent.
    /// </summary>
    /// <param name="projectUri">The URI of the project to filter bills by.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Bill"/> objects associated with the specified project.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/bills?project={projectUri}, handles pagination automatically, and caches
    /// the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Bill>> GetAllByProjectAsync(Uri projectUri, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{BillsEndPoint}/project/{projectUri}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Bill>? results))
        {
            List<BillsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<BillsRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{BillsEndPoint}?project={QueryValue.AbsoluteUri(projectUri)}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Bills)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }
}

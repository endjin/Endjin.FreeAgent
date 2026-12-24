// <copyright file="Timeslips.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing timeslips via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent timeslips, which represent time entries logged against
/// projects and tasks. Timeslips are used for time tracking, billing, and project management.
/// </para>
/// <para>
/// Timeslips support timer functionality for real-time tracking, where users can start and stop timers
/// that automatically calculate elapsed time.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance when retrieving timeslips for projects or users.
/// Every write (create, batch create, update, delete, and starting or stopping a timer), whether it
/// succeeds or fails, invalidates everything cached by the resource classes whose data
/// writes can change, timeslips included.
/// </para>
/// </remarks>
/// <seealso cref="Timeslip"/>
/// <seealso cref="Project"/>
/// <seealso cref="TaskItem"/>
/// <seealso cref="User"/>
public class Timeslips
{
    private const string TimeslipsEndPoint = "v2/timeslips";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Timeslips"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing timeslip data.</param>
    public Timeslips(FreeAgentClient client, IMemoryCache cache)
    {
        this.freeAgentClient = client;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Timeslips>(cache);
    }

    /// <summary>
    /// Creates a new timeslip in FreeAgent.
    /// </summary>
    /// <param name="timeslip">The <see cref="Timeslip"/> object containing the timeslip details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Timeslip"/> object with server-assigned values (e.g., URL, created_at).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls POST /v2/timeslips to create a new timeslip. The timeslip requires
    /// task, user, project, dated_on, and hours properties to be set.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task<Timeslip> CreateAsync(Timeslip timeslip, CancellationToken cancellationToken = default)
    {
        TimeslipRoot root = new() { Timeslip = timeslip };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, TimeslipsEndPoint), root, cancellationToken)).ConfigureAwait(false);

        TimeslipRoot? result = await response.Content.ReadFromJsonAsync<TimeslipRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Timeslip ?? throw new InvalidOperationException("Failed to deserialize timeslip response.");
    }

    /// <summary>
    /// Creates multiple timeslips in FreeAgent in a single batch operation.
    /// </summary>
    /// <param name="timeslips">The collection of <see cref="Timeslip"/> objects to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// created <see cref="Timeslip"/> objects with server-assigned values.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the API response cannot be deserialized, or has no timeslips although at least one was sent.
    /// </exception>
    /// <remarks>
    /// <para>
    /// This method calls POST /v2/timeslips with an array of timeslips for batch creation.
    /// Each timeslip requires task, user, project, dated_on, and hours properties to be set.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task<IEnumerable<Timeslip>> CreateBatchAsync(IEnumerable<Timeslip> timeslips, CancellationToken cancellationToken = default)
    {
        TimeslipsRoot root = new() { Timeslips = [.. timeslips] };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, TimeslipsEndPoint), root, cancellationToken)).ConfigureAwait(false);

        TimeslipsRoot? result = await response.Content.ReadFromJsonAsync<TimeslipsRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        // A missing "timeslips" key is read as an empty list, so check that something came back for what was sent.
        if (result is null || (result.Timeslips.IsEmpty && !root.Timeslips.IsEmpty))
        {
            throw new InvalidOperationException("Failed to deserialize timeslips response.");
        }

        return result.Timeslips;
    }

    /// <summary>
    /// Retrieves a specific timeslip by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the timeslip to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Timeslip"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/timeslips/{id} and caches the result for 5 minutes.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task<Timeslip> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{TimeslipsEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out Timeslip? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

        TimeslipRoot? root = await response.Content.ReadFromJsonAsync<TimeslipRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        Timeslip? item = root?.Timeslip;

        if (item == null)
        {
            throw new InvalidOperationException($"Timeslip {id} not found");
        }

        this.cacheGeneration.Set(cacheKey, item, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return item;
    }

    /// <summary>
    /// Retrieves all timeslips from FreeAgent with optional filtering.
    /// </summary>
    /// <param name="fromDate">Optional start date filter (format: yyyy-MM-dd).</param>
    /// <param name="toDate">Optional end date filter (format: yyyy-MM-dd).</param>
    /// <param name="updatedSince">Optional filter to retrieve only timeslips updated after this timestamp.</param>
    /// <param name="view">
    /// Optional view filter. Valid values are:
    /// "all" (default - all timeslips), "unbilled" (unbilled timeslips only), "running" (timeslips with running timers).
    /// </param>
    /// <param name="nested">Optional flag to return associated resources as nested objects instead of URL references.</param>
    /// <param name="user">Optional filter to retrieve only timeslips for a specific user.</param>
    /// <param name="task">Optional filter to retrieve only timeslips for a specific task.</param>
    /// <param name="project">Optional filter to retrieve only timeslips for a specific project.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Timeslip"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/timeslips with the specified query parameters, handles pagination automatically,
    /// and caches the result for 5 minutes using a cache key that includes all parameters.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task<IEnumerable<Timeslip>> GetAllAsync(
        string? fromDate = null,
        string? toDate = null,
        DateTimeOffset? updatedSince = null,
        string? view = null,
        bool? nested = null,
        Uri? user = null,
        Uri? task = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(fromDate, toDate, updatedSince, view, nested, user, task, project);
        string cacheKey = $"{TimeslipsEndPoint}{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Timeslip>? results))
        {
            Uri uri = new(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}{queryString}");

            results = nested == true
                ? [.. (await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<JsonObject>(uri, cancellationToken).ConfigureAwait(false)).SelectMany(NestedResources.Timeslips)]
                : [.. (await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<TimeslipsRoot>(uri, cancellationToken).ConfigureAwait(false)).SelectMany(x => x.Timeslips)];
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves one page of timeslips from FreeAgent with optional filtering, without following pagination links.
    /// </summary>
    /// <param name="page">The one-based number of the page to get.</param>
    /// <param name="perPage">The number of timeslips per page, from 1 to <see cref="ClientBase.MaximumPerPage"/>.</param>
    /// <param name="fromDate">Optional start date filter (format: yyyy-MM-dd).</param>
    /// <param name="toDate">Optional end date filter (format: yyyy-MM-dd).</param>
    /// <param name="updatedSince">Optional filter to retrieve only timeslips updated after this timestamp.</param>
    /// <param name="view">
    /// Optional view filter. Valid values are:
    /// "all" (default - all timeslips), "unbilled" (unbilled timeslips only), "running" (timeslips with running timers).
    /// </param>
    /// <param name="nested">Optional flag to return associated resources as nested objects instead of URL references.</param>
    /// <param name="user">Optional filter to retrieve only timeslips for a specific user.</param>
    /// <param name="task">Optional filter to retrieve only timeslips for a specific task.</param>
    /// <param name="project">Optional filter to retrieve only timeslips for a specific project.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the page of
    /// <see cref="Timeslip"/> objects, the total number of matching timeslips if FreeAgent sends it, and whether a
    /// later page exists.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when a URI filter is relative or has a query string or fragment.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="page"/> is less than 1, or <paramref name="perPage"/> is less than 1 or more
    /// than <see cref="ClientBase.MaximumPerPage"/>.
    /// </exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method sends exactly one request, GET /v2/timeslips with the same filter parameters as
    /// <see cref="GetAllAsync"/> plus <c>page</c> and <c>per_page</c>. The result is not cached, so every call
    /// sends a request.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task<FreeAgentPage<Timeslip>> GetPageAsync(
        int page,
        int perPage,
        string? fromDate = null,
        string? toDate = null,
        DateTimeOffset? updatedSince = null,
        string? view = null,
        bool? nested = null,
        Uri? user = null,
        Uri? task = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(fromDate, toDate, updatedSince, view, nested, user, task, project);

        Uri uri = new(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}{queryString}");

        return nested == true
            ? await this.freeAgentClient.ExecutePageRequestAsync<JsonObject, Timeslip>(uri, page, perPage, NestedResources.Timeslips, cancellationToken).ConfigureAwait(false)
            : await this.freeAgentClient.ExecutePageRequestAsync<TimeslipsRoot, Timeslip>(uri, page, perPage, root => root.Timeslips, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all timeslips from FreeAgent with optional filtering, as an asynchronous stream
    /// that requests each page only when it is needed.
    /// </summary>
    /// <param name="fromDate">Optional start date filter (format: yyyy-MM-dd).</param>
    /// <param name="toDate">Optional end date filter (format: yyyy-MM-dd).</param>
    /// <param name="updatedSince">Optional filter to retrieve only timeslips updated after this timestamp.</param>
    /// <param name="view">
    /// Optional view filter. Valid values are:
    /// "all" (default - all timeslips), "unbilled" (unbilled timeslips only), "running" (timeslips with running timers).
    /// </param>
    /// <param name="nested">Optional flag to return associated resources as nested objects instead of URL references.</param>
    /// <param name="user">Optional filter to retrieve only timeslips for a specific user.</param>
    /// <param name="task">Optional filter to retrieve only timeslips for a specific task.</param>
    /// <param name="project">Optional filter to retrieve only timeslips for a specific project.</param>
    /// <param name="cancellationToken">A token to cancel the enumeration.</param>
    /// <returns>
    /// An asynchronous stream of the <see cref="Timeslip"/> objects on every page.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when a URI filter is relative or has a query string or fragment.</exception>
    /// <exception cref="FreeAgentApiException">Thrown during the enumeration when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown during the enumeration when a response cannot be deserialized, or when a next-page link is one that
    /// <see cref="ClientBase.ExecuteRequestAndFollowLinksAsyncEnumerable{T}"/> does not follow.
    /// </exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/timeslips with the same filter parameters as <see cref="GetAllAsync"/>.
    /// It requests a page only when the enumeration reaches it, so stopping early sends no more requests, and
    /// it holds one page in memory instead of the whole list. The arguments are checked when the method is
    /// called; the first request is sent when the enumeration starts.
    /// </para>
    /// <para>
    /// The result is not cached, so every enumeration sends its own requests. If a later page fails, the
    /// timeslips already yielded stay yielded.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public IAsyncEnumerable<Timeslip> GetAllAsyncEnumerable(
        string? fromDate = null,
        string? toDate = null,
        DateTimeOffset? updatedSince = null,
        string? view = null,
        bool? nested = null,
        Uri? user = null,
        Uri? task = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(fromDate, toDate, updatedSince, view, nested, user, task, project);

        Uri uri = new(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}{queryString}");

        return nested == true
            ? this.freeAgentClient.ExecuteListRequestAsyncEnumerable<JsonObject, Timeslip>(uri, NestedResources.Timeslips, cancellationToken)
            : this.freeAgentClient.ExecuteListRequestAsyncEnumerable<TimeslipsRoot, Timeslip>(uri, root => root.Timeslips, cancellationToken);
    }

    /// <summary>
    /// Builds the query string, with its leading <c>?</c> when it has any parameters, of a request for the
    /// timeslips list, shared by <see cref="GetAllAsync"/>, <see cref="GetPageAsync"/> and
    /// <see cref="GetAllAsyncEnumerable"/> so that all send the same filters.
    /// </summary>
    private static string ListQuery(
        string? fromDate,
        string? toDate,
        DateTimeOffset? updatedSince,
        string? view,
        bool? nested,
        Uri? user,
        Uri? task,
        Uri? project)
    {
        List<string> queryParams = [];

        if (!string.IsNullOrEmpty(fromDate))
        {
            queryParams.Add($"from_date={Uri.EscapeDataString(fromDate)}");
        }

        if (!string.IsNullOrEmpty(toDate))
        {
            queryParams.Add($"to_date={Uri.EscapeDataString(toDate)}");
        }

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (!string.IsNullOrEmpty(view))
        {
            queryParams.Add($"view={Uri.EscapeDataString(view)}");
        }

        if (nested.HasValue)
        {
            queryParams.Add($"nested={nested.Value.ToString().ToLowerInvariant()}");
        }

        if (user != null)
        {
            queryParams.Add($"user={QueryValue.AbsoluteUri(user)}");
        }

        if (task != null)
        {
            queryParams.Add($"task={QueryValue.AbsoluteUri(task)}");
        }

        if (project != null)
        {
            queryParams.Add($"project={QueryValue.AbsoluteUri(project)}");
        }

        return queryParams.Count > 0 ? $"?{string.Join("&", queryParams)}" : string.Empty;
    }

    /// <summary>
    /// Retrieves all timeslips for a specific project from FreeAgent.
    /// </summary>
    /// <param name="projectUrl">The URL of the project to retrieve timeslips for.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Timeslip"/> objects associated with the specified project.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/timeslips?project={projectUrl}, handles pagination automatically, and caches
    /// the result for 5 minutes. All timeslips for the project are included regardless of status.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task<IEnumerable<Timeslip>> GetByProjectUrlAsync(string projectUrl, CancellationToken cancellationToken = default)
    {
        return await this.GetAllAsync(project: new Uri(projectUrl), cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all timeslips for a specific user within a date range from FreeAgent.
    /// </summary>
    /// <param name="userId">The ID of the user to retrieve timeslips for.</param>
    /// <param name="fromDate">The start date of the range (format: yyyy-MM-dd).</param>
    /// <param name="toDate">The end date of the range (format: yyyy-MM-dd).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Timeslip"/> objects logged by the specified user within the date range.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/>, <paramref name="fromDate"/> or <paramref name="toDate"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/timeslips?from_date={fromDate}&amp;to_date={toDate}&amp;view=all&amp;user={userUri},
    /// handles pagination automatically, and caches the result for 5 minutes. All timeslips within the date range
    /// are included regardless of status. The user URI is built from the client's API base URL, so the
    /// filter matches the environment (production or sandbox) the client is connected to.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task<IEnumerable<Timeslip>> GetAllByUserIdAndDateRangeAsync(string userId, string fromDate, string toDate, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fromDate);
        ArgumentException.ThrowIfNullOrWhiteSpace(toDate);

        Uri user = new(this.freeAgentClient.ApiBaseUrl, $"v2/users/{Uri.EscapeDataString(userId)}");

        return await this.GetAllAsync(fromDate, toDate, view: "all", user: user, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Updates an existing timeslip in FreeAgent.
    /// </summary>
    /// <param name="timeslip">The <see cref="Timeslip"/> object containing the updated timeslip details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when the Timeslip.Url property is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls PUT /v2/timeslips/{timeslipId} to update the timeslip. The timeslip ID is extracted from the
    /// Timeslip.Url property. Only the fields that need to be updated should be set on the timeslip object.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// <para>
    /// This overload sends the timeslip's <c>url</c> in the request body and returns nothing. Use
    /// <see cref="UpdateAsync(string, Timeslip, CancellationToken)"/>, which takes the ID separately and returns the
    /// updated timeslip, like the <c>UpdateAsync</c> methods of the other resources.
    /// </para>
    /// </remarks>
    [Obsolete("Use UpdateAsync(string id, Timeslip timeslip, CancellationToken), which takes the timeslip ID separately and returns the updated timeslip.")]
    public async Task UpdateAsync(Timeslip timeslip, CancellationToken cancellationToken = default)
    {
        string timeslipId = timeslip.Url?.Segments.Last() ?? throw new ArgumentException("Timeslip.Url cannot be null.", nameof(timeslip));
        TimeslipRoot root = new() { Timeslip = timeslip };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}/{timeslipId}"), root, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Updates an existing timeslip in FreeAgent and returns it as updated.
    /// </summary>
    /// <param name="id">The unique identifier of the timeslip to update.</param>
    /// <param name="timeslip">
    /// The fields to change. Set only the fields that should change: properties left <see langword="null"/> are not
    /// sent, so FreeAgent keeps their current values. <see cref="Timeslip.Url"/> is not needed.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated <see cref="Timeslip"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="timeslip"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls PUT /v2/timeslips/{id} to update the timeslip. FreeAgent's documentation shows no body in
    /// the response, so when the response has none, this method reads the timeslip with
    /// <see cref="GetByIdAsync(string, CancellationToken)"/>. The update has already expired the cache, so that read
    /// goes to FreeAgent.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// To change some values of a fetched timeslip, or to clear a value, use
    /// <see cref="UpdateAsync(string, Timeslip, Timeslip, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Timeslip> UpdateAsync(string id, Timeslip timeslip, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(timeslip);

        TimeslipRoot root = new() { Timeslip = timeslip };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        TimeslipRoot? result = await response.Content.ReadOptionalJsonAsync<TimeslipRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Timeslip ?? throw new InvalidOperationException("Failed to update timeslip");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a timeslip.
    /// </summary>
    /// <param name="id">The unique identifier of the timeslip.</param>
    /// <param name="original">The timeslip as FreeAgent returned it.</param>
    /// <param name="updated">The same timeslip with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated timeslip. If nothing differs, no update is sent.</returns>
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
    public async Task<Timeslip> UpdateAsync(string id, Timeslip original, Timeslip updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("timeslip", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        TimeslipRoot? result = await response.Content.ReadOptionalJsonAsync<TimeslipRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Timeslip ?? throw new InvalidOperationException("Failed to update timeslip");
    }

    /// <summary>
    /// Deletes a timeslip from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the timeslip to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls DELETE /v2/timeslips/{id} to delete a timeslip.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts a timer on a timeslip for real-time time tracking.
    /// </summary>
    /// <param name="id">The unique identifier of the timeslip to start the timer on.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Timeslip"/> object with the timer information.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls POST /v2/timeslips/{id}/timer to start a timer on the timeslip.
    /// The returned timeslip will contain a Timer property with the timer state.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task<Timeslip> StartTimerAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Post,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}/{Uri.EscapeDataString(id)}/timer"), null, cancellationToken)).ConfigureAwait(false);

        TimeslipRoot? result = await response.Content.ReadOptionalJsonAsync<TimeslipRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Timeslip ?? throw new InvalidOperationException("Failed to deserialize timeslip response.");
    }

    /// <summary>
    /// Stops a running timer on a timeslip.
    /// </summary>
    /// <param name="id">The unique identifier of the timeslip to stop the timer on.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Timeslip"/> object with the accumulated hours.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls DELETE /v2/timeslips/{id}/timer to stop the timer on the timeslip.
    /// The elapsed time is added to the timeslip's hours property.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time
    /// </para>
    /// </remarks>
    public async Task<Timeslip> StopTimerAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Delete,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{TimeslipsEndPoint}/{Uri.EscapeDataString(id)}/timer"), contentFactory: null, cancellationToken)).ConfigureAwait(false);

        TimeslipRoot? result = await response.Content.ReadOptionalJsonAsync<TimeslipRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Timeslip ?? throw new InvalidOperationException("Failed to deserialize timeslip response.");
    }
}

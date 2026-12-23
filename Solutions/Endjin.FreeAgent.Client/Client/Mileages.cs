// <copyright file="Mileages.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing mileage claims via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not in the FreeAgent documentation.</b> /v2/mileages is not a documented endpoint.
/// FreeAgent documents mileage claims as expenses: use <see cref="Expenses"/> with the mileage properties.
/// The endpoint might not exist, so test it with your own account before you depend on it.
/// </para>
/// <para>
/// This service class provides access to FreeAgent mileage tracking, which allows users to record
/// business miles traveled and claim mileage expenses. Mileage can be filtered by user and date range
/// for reporting and expense tracking purposes.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="Mileage"/>
/// <seealso cref="User"/>
public class Mileages
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Mileages"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing mileage data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public Mileages(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<Mileages>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Creates a new mileage claim in FreeAgent.
    /// </summary>
    /// <param name="mileage">The <see cref="Mileage"/> object containing the mileage claim details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Mileage"/> object with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="mileage"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/mileages to create a new mileage claim.
    /// </remarks>
    public async Task<Mileage> CreateAsync(Mileage mileage, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mileage);

        MileageRoot data = new() { Mileage = mileage };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PostJsonAsync(new Uri(this.client.ApiBaseUrl, "/v2/mileages"), data, cancellationToken)).ConfigureAwait(false);

        MileageRoot? root = await response.Content.ReadFromJsonAsync<MileageRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.Mileage ?? throw new InvalidOperationException("Failed to create mileage");
    }

    /// <summary>
    /// Retrieves mileage claims from FreeAgent with optional filters.
    /// </summary>
    /// <param name="userId">Optional user ID to filter mileage claims by specific user.</param>
    /// <param name="fromDate">Optional start date to filter mileage claims from this date onwards.</param>
    /// <param name="toDate">Optional end date to filter mileage claims up to this date.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Mileage"/> objects matching the specified filters.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/mileages with optional query parameters (user, from_date, to_date) and caches
    /// the result for 5 minutes. Different filter combinations create separate cache entries.
    /// </remarks>
    public async Task<IEnumerable<Mileage>> GetAllAsync(string? userId = null, DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken cancellationToken = default)
    {
        List<string> queryParams = [];
        if (!string.IsNullOrWhiteSpace(userId))
        {
            queryParams.Add($"user={Uri.EscapeDataString(userId)}");
        }

        if (fromDate.HasValue)
        {
            queryParams.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate.HasValue)
        {
            queryParams.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        string url = "/v2/mileages";
        if (queryParams.Count > 0)
        {
            url += "?" + string.Join("&", queryParams);
        }

        string cacheKey = $"mileages_{userId ?? "all"}_{(fromDate.HasValue ? QueryValue.Date(fromDate.Value) : string.Empty)}_{(toDate.HasValue ? QueryValue.Date(toDate.Value) : string.Empty)}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Mileage>? cached))
        {
            return cached!;
        }

        List<MileagesRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<MileagesRoot>(
            new Uri(this.client.ApiBaseUrl, url),
            cancellationToken).ConfigureAwait(false);

        IEnumerable<Mileage> mileages = [.. pages.SelectMany(page => page.Mileages ?? [])];

        this.cacheGeneration.Set(cacheKey, mileages, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return mileages;
    }

    /// <summary>
    /// Retrieves a specific mileage claim by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the mileage claim to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Mileage"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no mileage claim with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/mileages/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<Mileage> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"mileage_{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out Mileage? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, $"/v2/mileages/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

        MileageRoot? root = await response.Content.ReadFromJsonAsync<MileageRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        Mileage? mileage = root?.Mileage;

        if (mileage == null)
        {
            throw new InvalidOperationException($"Mileage {id} not found");
        }

        this.cacheGeneration.Set(cacheKey, mileage, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return mileage;
    }

    /// <summary>
    /// Updates an existing mileage claim in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the mileage claim to update.</param>
    /// <param name="mileage">The <see cref="Mileage"/> object containing the updated mileage claim details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Mileage"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="mileage"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/mileages/{id} to update the mileage claim.
    /// To change some values of a fetched mileage, or to clear a value, use
    /// <see cref="UpdateAsync(string, Mileage, Mileage, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Mileage> UpdateAsync(string id, Mileage mileage, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(mileage);

        MileageRoot data = new() { Mileage = mileage };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, $"/v2/mileages/{Uri.EscapeDataString(id)}"), data, cancellationToken)).ConfigureAwait(false);

        MileageRoot? root = await response.Content.ReadOptionalJsonAsync<MileageRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Mileage ?? throw new InvalidOperationException("Failed to update mileage");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a mileage.
    /// </summary>
    /// <param name="id">The unique identifier of the mileage.</param>
    /// <param name="original">The mileage as FreeAgent returned it.</param>
    /// <param name="updated">The same mileage with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated mileage. If nothing differs, no update is sent.</returns>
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
    public async Task<Mileage> UpdateAsync(string id, Mileage original, Mileage updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("mileage", original, updated) is not JsonObject data)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, $"/v2/mileages/{Uri.EscapeDataString(id)}"), data, cancellationToken)).ConfigureAwait(false);

        MileageRoot? root = await response.Content.ReadOptionalJsonAsync<MileageRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Mileage ?? throw new InvalidOperationException("Failed to update mileage");
    }

    /// <summary>
    /// Deletes a mileage claim from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the mileage claim to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/mileages/{id} to delete the mileage claim.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.DeleteAsync(new Uri(this.client.ApiBaseUrl, $"/v2/mileages/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

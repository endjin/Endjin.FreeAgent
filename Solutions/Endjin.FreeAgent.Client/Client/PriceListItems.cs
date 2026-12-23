// <copyright file="PriceListItems.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing price list items via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent price list items, which are pre-configured
/// products or services that can be quickly added to invoices and estimates. Price list items
/// store standard information like description, quantity, unit price, and tax settings, making
/// document creation faster and more consistent.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="PriceListItem"/>
/// <seealso cref="Invoice"/>
/// <seealso cref="Estimate"/>
public class PriceListItems
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="PriceListItems"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing price list item data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public PriceListItems(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<PriceListItems>(cache);
    }

    /// <summary>
    /// Creates a new price list item in FreeAgent.
    /// </summary>
    /// <param name="item">The <see cref="PriceListItem"/> object containing the price list item details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="PriceListItem"/> object with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/price_list_items to create a new price list item.
    /// </remarks>
    public async Task<PriceListItem> CreateAsync(PriceListItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        PriceListItemRoot data = new() { PriceListItem = item };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PostJsonAsync(new Uri(this.client.ApiBaseUrl, "/v2/price_list_items"), data, cancellationToken)).ConfigureAwait(false);

        PriceListItemRoot? root = await response.Content.ReadFromJsonAsync<PriceListItemRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.PriceListItem ?? throw new InvalidOperationException("Failed to create price list item");
    }

    /// <summary>
    /// Retrieves all price list items from FreeAgent.
    /// </summary>
    /// <param name="sort">
    /// Optional sort order for the results. Valid values are: created_at (default), code, updated_at.
    /// Prefix with a hyphen for descending order (e.g., "-created_at").
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// all <see cref="PriceListItem"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/price_list_items and caches the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<PriceListItem>> GetAllAsync(string? sort = null, CancellationToken cancellationToken = default)
    {
        string cacheKey = string.IsNullOrEmpty(sort) ? "price_list_items_all" : $"price_list_items_all_{sort}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out IEnumerable<PriceListItem>? cached))
        {
            return cached!;
        }

        string endpoint = "/v2/price_list_items";
        if (!string.IsNullOrEmpty(sort))
        {
            endpoint += $"?sort={Uri.EscapeDataString(sort)}";
        }

        List<PriceListItemsRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<PriceListItemsRoot>(
            new Uri(this.client.ApiBaseUrl, endpoint),
            cancellationToken).ConfigureAwait(false);

        IEnumerable<PriceListItem> items = [.. pages.SelectMany(page => page.PriceListItems ?? [])];

        this.cacheGeneration.Set(cacheKey, items, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return items;
    }

    /// <summary>
    /// Retrieves a specific price list item by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the price list item to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="PriceListItem"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no price list item with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/price_list_items/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<PriceListItem> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"price_list_item_{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out PriceListItem? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, $"/v2/price_list_items/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

        PriceListItemRoot? root = await response.Content.ReadFromJsonAsync<PriceListItemRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        PriceListItem? item = root?.PriceListItem;

        if (item == null)
        {
            throw new InvalidOperationException($"Price list item {id} not found");
        }

        this.cacheGeneration.Set(cacheKey, item, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return item;
    }

    /// <summary>
    /// Updates an existing price list item in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the price list item to update.</param>
    /// <param name="item">The <see cref="PriceListItem"/> object containing the updated price list item details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="PriceListItem"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/price_list_items/{id} to update the price list item.
    /// To change some values of a fetched price list item, or to clear a value, use
    /// <see cref="UpdateAsync(string, PriceListItem, PriceListItem, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<PriceListItem> UpdateAsync(string id, PriceListItem item, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(item);

        PriceListItemRoot data = new() { PriceListItem = item };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, $"/v2/price_list_items/{Uri.EscapeDataString(id)}"), data, cancellationToken)).ConfigureAwait(false);

        PriceListItemRoot? root = await response.Content.ReadOptionalJsonAsync<PriceListItemRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.PriceListItem ?? throw new InvalidOperationException("Failed to update price list item");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a price list item.
    /// </summary>
    /// <param name="id">The unique identifier of the price list item.</param>
    /// <param name="original">The price list item as FreeAgent returned it.</param>
    /// <param name="updated">The same price list item with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated price list item. If nothing differs, no update is sent.</returns>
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
    public async Task<PriceListItem> UpdateAsync(string id, PriceListItem original, PriceListItem updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("price_list_item", original, updated) is not JsonObject data)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, $"/v2/price_list_items/{Uri.EscapeDataString(id)}"), data, cancellationToken)).ConfigureAwait(false);

        PriceListItemRoot? root = await response.Content.ReadOptionalJsonAsync<PriceListItemRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.PriceListItem ?? throw new InvalidOperationException("Failed to update price list item");
    }

    /// <summary>
    /// Deletes a price list item from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the price list item to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/price_list_items/{id} to delete the price list item.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.DeleteAsync(new Uri(this.client.ApiBaseUrl, $"/v2/price_list_items/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }

}

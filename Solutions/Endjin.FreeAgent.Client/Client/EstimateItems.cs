// <copyright file="EstimateItems.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing individual estimate line items via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent estimate line item operations, allowing
/// granular control over individual items within estimates. These endpoints complement the
/// nested item management available through the main Estimates API.
/// </para>
/// <para>
/// Line items can be created, updated, and deleted independently of their parent estimate,
/// which is useful for incremental estimate modifications without replacing the entire estimate.
/// </para>
/// </remarks>
/// <seealso cref="EstimateItem"/>
/// <seealso cref="Estimate"/>
/// <seealso cref="Estimates"/>
public class EstimateItems
{
    private const string EstimateItemsEndPoint = "v2/estimate_items";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="EstimateItems"/> class. Its writes expire data cached in the
    /// client's own cache.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    public EstimateItems(FreeAgentClient freeAgentClient)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = freeAgentClient.GetCacheGeneration<EstimateItems>();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="EstimateItems"/> class whose writes expire data
    /// cached in the given cache. Use this when the classes whose data these writes change were created
    /// with a cache other than the client's own.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The cache used by the resource classes whose data these writes change.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="freeAgentClient"/> or <paramref name="cache"/> is null.</exception>
    public EstimateItems(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient ?? throw new ArgumentNullException(nameof(freeAgentClient));
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<EstimateItems>(cache);
    }

    /// <summary>
    /// Creates a new estimate line item in FreeAgent.
    /// </summary>
    /// <param name="item">The <see cref="EstimateItem"/> object containing the line item details to create. <see cref="EstimateItem.Estimate"/> is required.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="EstimateItem"/> object with server-assigned values.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <see cref="EstimateItem.Estimate"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/estimate_items to add a line item to an existing estimate.
    /// </remarks>
    public async Task<EstimateItem> CreateAsync(EstimateItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        EstimateItemCreateRoot root = new()
        {
            Estimate = item.Estimate ?? throw new ArgumentException("EstimateItem.Estimate is required to add an item to an estimate.", nameof(item)),
            EstimateItem = item with { Estimate = null },
        };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, EstimateItemsEndPoint),
            root, cancellationToken)).ConfigureAwait(false);

        EstimateItemRoot? result = await response.Content.ReadFromJsonAsync<EstimateItemRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.EstimateItem ?? throw new InvalidOperationException("Failed to deserialize estimate item response.");
    }

    /// <summary>
    /// Updates an existing estimate line item in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate item to update.</param>
    /// <param name="item">The <see cref="EstimateItem"/> object containing the updated line item details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="EstimateItem"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/estimate_items/{id} to update the line item. If the response has no body, it returns
    /// the values that were sent, because FreeAgent has no endpoint that reads one estimate item.
    /// To change some values of a fetched estimate item, or to clear a value, use
    /// <see cref="UpdateAsync(string, EstimateItem, EstimateItem, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<EstimateItem> UpdateAsync(string id, EstimateItem item, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        EstimateItemRoot root = new() { EstimateItem = item };

        Uri uri = new(this.freeAgentClient.ApiBaseUrl, $"{EstimateItemsEndPoint}/{Uri.EscapeDataString(id)}");
        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            uri, root, cancellationToken)).ConfigureAwait(false);

        EstimateItemRoot? result = await response.Content.ReadOptionalJsonAsync<EstimateItemRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            // FreeAgent has no endpoint that reads one estimate item.
            return item with { Url = uri };
        }

        return result?.EstimateItem ?? throw new InvalidOperationException("Failed to deserialize estimate item response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a estimate item.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate item.</param>
    /// <param name="original">The estimate item as FreeAgent returned it.</param>
    /// <param name="updated">The same estimate item with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated estimate item. If nothing differs, no update is sent.</returns>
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
    public async Task<EstimateItem> UpdateAsync(string id, EstimateItem original, EstimateItem updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("estimate_item", original, updated) is not JsonObject root)
        {
            return updated;
        }

        Uri uri = new(this.freeAgentClient.ApiBaseUrl, $"{EstimateItemsEndPoint}/{Uri.EscapeDataString(id)}");
        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            uri, root, cancellationToken)).ConfigureAwait(false);

        EstimateItemRoot? result = await response.Content.ReadOptionalJsonAsync<EstimateItemRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            // FreeAgent has no endpoint that reads one estimate item.
            return updated with { Url = uri };
        }

        return result?.EstimateItem ?? throw new InvalidOperationException("Failed to deserialize estimate item response.");
    }

    /// <summary>
    /// Deletes an estimate line item from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate item to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/estimate_items/{id} to delete the line item.
    /// The parent estimate must be in draft status.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimateItemsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

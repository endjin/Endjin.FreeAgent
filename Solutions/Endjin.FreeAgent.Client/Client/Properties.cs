// <copyright file="Properties.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing properties via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent properties, which represent rental or investment
/// properties for UK unincorporated landlords. Properties can be associated with income and expenses
/// for property management purposes.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance while maintaining reasonable data freshness.
/// </para>
/// <para>
/// Note: This endpoint is only available for companies of type <c>UkUnincorporatedLandlord</c>.
/// Other company types cannot have or create properties.
/// </para>
/// </remarks>
/// <seealso cref="Property"/>
public class Properties
{
    private const string PropertiesEndPoint = "v2/properties";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Properties"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing property data.</param>
    public Properties(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Properties>(cache);
    }

    /// <summary>
    /// Creates a new property in FreeAgent.
    /// </summary>
    /// <param name="property">The <see cref="Property"/> object containing the property details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Property"/> object with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/properties to create a new property.
    /// </remarks>
    public async Task<Property> CreateAsync(Property property, CancellationToken cancellationToken = default)
    {
        PropertyRoot root = new() { Property = property };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, PropertiesEndPoint), root, cancellationToken)).ConfigureAwait(false);

        PropertyRoot? result = await response.Content.ReadFromJsonAsync<PropertyRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Property ?? throw new InvalidOperationException("Failed to deserialize property response.");
    }

    /// <summary>
    /// Retrieves all properties from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Property"/> objects in the FreeAgent account.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/properties, handles pagination automatically, and caches the
    /// result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Property>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = PropertiesEndPoint;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Property>? results))
        {
            List<PropertiesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<PropertiesRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, PropertiesEndPoint), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Properties)];
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific property by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the property to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Property"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no property with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/properties/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<Property> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{PropertiesEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Property? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{PropertiesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            PropertyRoot? root = await response.Content.ReadFromJsonAsync<PropertyRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = root?.Property;
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results ?? throw new InvalidOperationException($"Property with ID {id} not found.");
    }

    /// <summary>
    /// Updates an existing property in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the property to update.</param>
    /// <param name="property">The <see cref="Property"/> object containing the updated property details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Property"/> object with the latest server values.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/properties/{id} to update the property.
    /// To change some values of a fetched property, or to clear a value, use
    /// <see cref="UpdateAsync(string, Property, Property, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Property> UpdateAsync(string id, Property property, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        PropertyRoot root = new() { Property = property };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{PropertiesEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        PropertyRoot? result = await response.Content.ReadOptionalJsonAsync<PropertyRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Property ?? throw new InvalidOperationException("Failed to deserialize property response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a property.
    /// </summary>
    /// <param name="id">The unique identifier of the property.</param>
    /// <param name="original">The property as FreeAgent returned it.</param>
    /// <param name="updated">The same property with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated property. If nothing differs, no update is sent.</returns>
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
    public async Task<Property> UpdateAsync(string id, Property original, Property updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("property", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{PropertiesEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        PropertyRoot? result = await response.Content.ReadOptionalJsonAsync<PropertyRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Property ?? throw new InvalidOperationException("Failed to deserialize property response.");
    }

    /// <summary>
    /// Deletes a property from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the property to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/properties/{id} to delete the property.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{PropertiesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

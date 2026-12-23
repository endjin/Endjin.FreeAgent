// <copyright file="EstimateSettings.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing estimate settings and templates in the FreeAgent accounting system.
/// </summary>
/// <remarks>
/// <para>
/// This client provides access to estimate configuration endpoints, including default additional text
/// that appears on all estimates. These settings help standardize estimate presentation across your organization.
/// </para>
/// <para>
/// All methods support optional response caching with a configurable cache duration.
/// </para>
/// <para>
/// API Endpoint: /v2/estimates
/// </para>
/// <para>
/// Minimum Access Level: Invoices
/// </para>
/// </remarks>
/// <seealso cref="EstimateDefaultAdditionalText"/>
/// <seealso cref="Estimate"/>
public class EstimateSettings
{
    private const string DefaultAdditionalTextEndpoint = "/v2/estimates/default_additional_text";

    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="EstimateSettings"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing estimate settings data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public EstimateSettings(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<EstimateSettings>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Gets the default additional text that appears on all estimates.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the
    /// <see cref="EstimateDefaultAdditionalText"/> with the current default text template.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response body deserializes to <see langword="null"/>. The result is not cached.</exception>
    /// <remarks>
    /// This method retrieves the default text that is automatically added to new estimates.
    /// This text typically includes terms and conditions, validity period, or other standard estimate footer information.
    /// </remarks>
    public async Task<EstimateDefaultAdditionalText> GetDefaultAdditionalTextAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = $"estimate_default_text";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out EstimateDefaultAdditionalText? cachedResult))
        {
            return cachedResult!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, DefaultAdditionalTextEndpoint), cancellationToken).ConfigureAwait(false);

        EstimateDefaultAdditionalTextRoot? root = await response.Content.ReadFromJsonAsync<EstimateDefaultAdditionalTextRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            throw new InvalidOperationException("Failed to deserialize estimate default additional text response.");
        }

        EstimateDefaultAdditionalText result = root.Estimate ?? new EstimateDefaultAdditionalText();

        this.cacheGeneration.Set(cacheKey, result, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return result;
    }

    /// <summary>
    /// Updates the default additional text that appears on all estimates.
    /// </summary>
    /// <param name="text">The new default text to set for estimates.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the
    /// updated <see cref="EstimateDefaultAdditionalText"/>.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method updates the default text template that is automatically added to new estimates.
    /// Existing estimates are not affected by this change.
    /// </remarks>
    public async Task<EstimateDefaultAdditionalText> UpdateDefaultAdditionalTextAsync(string text, CancellationToken cancellationToken = default)
    {
        EstimateDefaultAdditionalText textObject = new() { Text = text };
        EstimateDefaultAdditionalTextRoot wrapper = new() { Estimate = textObject };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, DefaultAdditionalTextEndpoint), wrapper, cancellationToken)).ConfigureAwait(false);

        EstimateDefaultAdditionalTextRoot? root = await response.Content.ReadOptionalJsonAsync<EstimateDefaultAdditionalTextRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetDefaultAdditionalTextAsync(cancellationToken).ConfigureAwait(false);
        }

        EstimateDefaultAdditionalText result = root?.Estimate ?? new EstimateDefaultAdditionalText();

        return result;
    }

    /// <summary>
    /// Deletes the default additional text for estimates.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous delete operation.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method removes the default additional text template. After deletion, new estimates
    /// will not have any default additional text unless it is set again.
    /// </remarks>
    public async Task DeleteDefaultAdditionalTextAsync(CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.DeleteAsync(new Uri(this.client.ApiBaseUrl, DefaultAdditionalTextEndpoint), cancellationToken)).ConfigureAwait(false);
    }
}

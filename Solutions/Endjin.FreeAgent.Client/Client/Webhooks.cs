// <copyright file="Webhooks.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;
/// <summary>
/// Provides methods for managing webhooks via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not in the FreeAgent documentation.</b> /v2/webhooks is not a documented endpoint.
/// The endpoint might not exist, so test it with your own account before you depend on it.
/// </para>
/// <para>
/// This service class provides access to FreeAgent webhooks, which allow applications to receive
/// real-time notifications when events occur in FreeAgent (e.g., invoice created, contact updated).
/// Webhooks enable integration and automation by pushing event notifications to specified URLs.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="Webhook"/>
public class Webhooks
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Webhooks"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing webhook data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public Webhooks(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<Webhooks>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Creates a new webhook in FreeAgent.
    /// </summary>
    /// <param name="webhook">The <see cref="Webhook"/> object containing the webhook details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Webhook"/> object with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="webhook"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/webhooks to create a new webhook subscription.
    /// </remarks>
    public async Task<Webhook> CreateAsync(Webhook webhook, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(webhook);

        WebhookRoot data = new() { Webhook = webhook };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PostJsonAsync(
            new Uri(this.client.ApiBaseUrl, "/v2/webhooks"), data, cancellationToken)).ConfigureAwait(false);

        WebhookRoot? root = await response.Content.ReadFromJsonAsync<WebhookRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.Webhook ?? throw new InvalidOperationException("Failed to create webhook");
    }

    /// <summary>
    /// Retrieves all webhooks from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// all <see cref="Webhook"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/webhooks and caches the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Webhook>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = "webhooks_all";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Webhook>? cached))
        {
            return cached!;
        }

        List<WebhooksRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<WebhooksRoot>(
            new Uri(this.client.ApiBaseUrl, "/v2/webhooks"),
            cancellationToken).ConfigureAwait(false);

        IEnumerable<Webhook> webhooks = [.. pages.SelectMany(page => page.Webhooks ?? [])];

        this.cacheGeneration.Set(cacheKey, webhooks, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return webhooks;
    }

    /// <summary>
    /// Retrieves a specific webhook by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the webhook to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Webhook"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no webhook with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/webhooks/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<Webhook> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"webhook_{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out Webhook? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, $"/v2/webhooks/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

        WebhookRoot? root = await response.Content.ReadFromJsonAsync<WebhookRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        Webhook? webhook = root?.Webhook;

        if (webhook == null)
        {
            throw new InvalidOperationException($"Webhook {id} not found");
        }

        this.cacheGeneration.Set(cacheKey, webhook, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return webhook;
    }

    /// <summary>
    /// Updates an existing webhook in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the webhook to update.</param>
    /// <param name="webhook">The <see cref="Webhook"/> object containing the updated webhook details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Webhook"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="webhook"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/webhooks/{id} to update the webhook.
    /// To change some values of a fetched webhook, or to clear a value, use
    /// <see cref="UpdateAsync(string, Webhook, Webhook, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Webhook> UpdateAsync(string id, Webhook webhook, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(webhook);

        WebhookRoot data = new() { Webhook = webhook };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, $"/v2/webhooks/{Uri.EscapeDataString(id)}"), data, cancellationToken)).ConfigureAwait(false);

        WebhookRoot? root = await response.Content.ReadOptionalJsonAsync<WebhookRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Webhook ?? throw new InvalidOperationException("Failed to update webhook");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a webhook.
    /// </summary>
    /// <param name="id">The unique identifier of the webhook.</param>
    /// <param name="original">The webhook as FreeAgent returned it.</param>
    /// <param name="updated">The same webhook with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated webhook. If nothing differs, no update is sent.</returns>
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
    public async Task<Webhook> UpdateAsync(string id, Webhook original, Webhook updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("webhook", original, updated) is not JsonObject data)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, $"/v2/webhooks/{Uri.EscapeDataString(id)}"), data, cancellationToken)).ConfigureAwait(false);

        WebhookRoot? root = await response.Content.ReadOptionalJsonAsync<WebhookRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Webhook ?? throw new InvalidOperationException("Failed to update webhook");
    }

    /// <summary>
    /// Deletes a webhook from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the webhook to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/webhooks/{id} to delete the webhook subscription.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.DeleteAsync(new Uri(this.client.ApiBaseUrl, $"/v2/webhooks/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

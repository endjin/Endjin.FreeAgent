// <copyright file="Attachments.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing file attachments via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides comprehensive access to FreeAgent attachments, which are files that can be
/// attached to various entities such as invoices, bills, expenses, and other documents. Attachments support
/// uploading, downloading, retrieving metadata, and deletion of files.
/// </para>
/// <para>
/// Attachment metadata is cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included. File content itself is not cached.
/// </para>
/// <para>
/// <strong>Content URL Expiration:</strong> The FreeAgent API provides temporary URLs (<see cref="Attachment.ContentSrc"/>,
/// <see cref="Attachment.ContentSrcMedium"/>, <see cref="Attachment.ContentSrcSmall"/>) for accessing attachment content
/// directly. These URLs expire at the time specified in <see cref="Attachment.ExpiresAt"/>. After expiration, you must
/// call <see cref="GetByIdAsync"/> again to obtain fresh URLs.
/// </para>
/// </remarks>
/// <seealso cref="Attachment"/>
/// <seealso cref="Invoice"/>
/// <seealso cref="Bill"/>
/// <seealso cref="Expense"/>
public class Attachments
{
    private const string AttachmentsEndPoint = "v2/attachments";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(30);
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="Attachments"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing attachment metadata.</param>
    public Attachments(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Attachments>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Retrieves attachment metadata by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the attachment.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Attachment"/> object with its metadata.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the attachment is not found or cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/attachments/{id} and caches the result for 5 minutes, or until shortly before its download URLs
    /// expire if that is sooner.
    /// </remarks>
    public async Task<Attachment> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{AttachmentsEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Attachment? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
                new Uri(freeAgentClient.ApiBaseUrl, $"{AttachmentsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            AttachmentRoot? root = await response.Content.ReadFromJsonAsync<AttachmentRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = root?.Attachment;

            // The download URLs in the attachment stop working at ExpiresAt, so stop serving it a little earlier.
            TimeSpan expiration = this.cacheEntryOptions.AbsoluteExpirationRelativeToNow!.Value;

            if (results?.ExpiresAt - DateTimeOffset.UtcNow - ExpiryMargin is TimeSpan remaining && remaining < expiration)
            {
                expiration = remaining;
            }

            if (expiration > TimeSpan.Zero)
            {
                this.cacheGeneration.Set(cacheKey, results, generation, expiration);
            }
        }

        return results ?? throw new InvalidOperationException($"Attachment with ID {id} not found.");
    }

    /// <summary>
    /// Deletes an attachment from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the attachment to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/attachments/{id}.
    /// The deletion is permanent and cannot be undone.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{AttachmentsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

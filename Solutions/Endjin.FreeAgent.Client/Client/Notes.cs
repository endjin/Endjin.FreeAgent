// <copyright file="Notes.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing notes via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent notes, which are text-based annotations that can be
/// attached to contacts or projects. Notes help track conversations, decisions, and important information
/// related to project work or contact relationships.
/// </para>
/// <para>
/// Results are cached without expiration to improve performance. Cache entries are stored per parent URL.
/// </para>
/// <para>
/// Minimum Access Level: Contacts and Projects
/// </para>
/// </remarks>
/// <seealso cref="NoteItem"/>
/// <seealso cref="Project"/>
/// <seealso cref="Contact"/>
public class Notes
{
    private const string NotesEndPoint = "v2/notes";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Notes"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing note data.</param>
    public Notes(FreeAgentClient client, IMemoryCache cache)
    {
        this.freeAgentClient = client;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Notes>(cache);
    }

    /// <summary>
    /// Retrieves all notes associated with a specific project from FreeAgent.
    /// </summary>
    /// <param name="projectUrl">The URL of the project to retrieve notes for.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="NoteItem"/> objects for the specified project.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/notes?project={projectUrl}, handles pagination automatically, and caches the
    /// result indefinitely. The cache is keyed by the full URL including the project parameter.
    /// </remarks>
    public async Task<IEnumerable<NoteItem>> GetAllByProjectUrlAsync(Uri projectUrl, CancellationToken cancellationToken = default)
    {
        string urlSegment = $"{NotesEndPoint}?project={QueryValue.AbsoluteUri(projectUrl)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<NoteItem>? results))
        {
            List<NotesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<NotesRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, urlSegment), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Notes ?? Enumerable.Empty<NoteItem>())];
            this.cacheGeneration.Set(cacheKey, results, generation);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all notes associated with a specific contact from FreeAgent.
    /// </summary>
    /// <param name="contactUrl">The URL of the contact to retrieve notes for.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="NoteItem"/> objects for the specified contact.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/notes?contact={contactUrl}, handles pagination automatically, and caches the
    /// result indefinitely. The cache is keyed by the full URL including the contact parameter.
    /// </remarks>
    public async Task<IEnumerable<NoteItem>> GetAllByContactUrlAsync(Uri contactUrl, CancellationToken cancellationToken = default)
    {
        string urlSegment = $"{NotesEndPoint}?contact={QueryValue.AbsoluteUri(contactUrl)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<NoteItem>? results))
        {
            List<NotesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<NotesRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, urlSegment), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Notes ?? Enumerable.Empty<NoteItem>())];
            this.cacheGeneration.Set(cacheKey, results, generation);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific note by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the note to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="NoteItem"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/notes/{id} and caches the result indefinitely.
    /// </remarks>
    public async Task<NoteItem> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{NotesEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out NoteItem? result))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            NoteRoot? root = await response.Content.ReadFromJsonAsync<NoteRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            result = root?.Note;
            this.cacheGeneration.Set(cacheKey, result, generation);
        }

        return result ?? throw new InvalidOperationException($"Note with ID {id} not found.");
    }

    /// <summary>
    /// Creates a new note for a project in FreeAgent.
    /// </summary>
    /// <param name="projectUrl">The URL of the project to attach the note to.</param>
    /// <param name="note">The <see cref="NoteItem"/> object containing the note details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="NoteItem"/> object with server-assigned values (e.g., ID, URL, timestamps).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/notes?project={projectUrl} to create a new note.
    /// </remarks>
    public async Task<NoteItem> CreateForProjectAsync(Uri projectUrl, NoteItem note, CancellationToken cancellationToken = default)
    {
        NoteRoot root = new() { Note = note };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}?project={QueryValue.AbsoluteUri(projectUrl)}"), root, cancellationToken)).ConfigureAwait(false);

        NoteRoot? result = await response.Content.ReadFromJsonAsync<NoteRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Note ?? throw new InvalidOperationException("Failed to deserialize note response.");
    }

    /// <summary>
    /// Creates a new note for a contact in FreeAgent.
    /// </summary>
    /// <param name="contactUrl">The URL of the contact to attach the note to.</param>
    /// <param name="note">The <see cref="NoteItem"/> object containing the note details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="NoteItem"/> object with server-assigned values (e.g., ID, URL, timestamps).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/notes?contact={contactUrl} to create a new note.
    /// </remarks>
    public async Task<NoteItem> CreateForContactAsync(Uri contactUrl, NoteItem note, CancellationToken cancellationToken = default)
    {
        NoteRoot root = new() { Note = note };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}?contact={QueryValue.AbsoluteUri(contactUrl)}"), root, cancellationToken)).ConfigureAwait(false);

        NoteRoot? result = await response.Content.ReadFromJsonAsync<NoteRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Note ?? throw new InvalidOperationException("Failed to deserialize note response.");
    }

    /// <summary>
    /// Updates an existing note in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the note to update.</param>
    /// <param name="note">The <see cref="NoteItem"/> object containing the updated note details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="NoteItem"/> object with the latest server values.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/notes/{id} to update the note.
    /// To change some values of a fetched note item, or to clear a value, use
    /// <see cref="UpdateAsync(string, NoteItem, NoteItem, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<NoteItem> UpdateAsync(string id, NoteItem note, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        NoteRoot root = new() { Note = note };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        NoteRoot? result = await response.Content.ReadOptionalJsonAsync<NoteRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Note ?? throw new InvalidOperationException("Failed to deserialize note response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a note item.
    /// </summary>
    /// <param name="id">The unique identifier of the note item.</param>
    /// <param name="original">The note item as FreeAgent returned it.</param>
    /// <param name="updated">The same note item with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated note item. If nothing differs, no update is sent.</returns>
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
    public async Task<NoteItem> UpdateAsync(string id, NoteItem original, NoteItem updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("note", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        NoteRoot? result = await response.Content.ReadOptionalJsonAsync<NoteRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Note ?? throw new InvalidOperationException("Failed to deserialize note response.");
    }

    /// <summary>
    /// Deletes a note from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the note to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/notes/{id} to delete the note.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

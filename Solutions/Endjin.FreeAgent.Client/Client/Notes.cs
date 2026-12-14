// <copyright file="Notes.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;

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
    private readonly IMemoryCache cache;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Notes"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing note data.</param>
    public Notes(FreeAgentClient client, IMemoryCache cache)
    {
        this.freeAgentClient = client;
        this.cache = cache;
        this.cacheGeneration = new CacheGeneration(cache);
    }

    /// <summary>
    /// Adds an item to the cache under the invalidation generation captured before it was fetched.
    /// </summary>
    /// <typeparam name="T">The type of the value to cache.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="value">The value to cache.</param>
    /// <param name="generation">The token from <see cref="CacheGeneration.Capture"/>, taken before the request was sent.</param>
    private void SetCache<T>(string key, T value, CancellationToken generation)
    {
        this.cacheGeneration.Set(key, value, generation);
    }

    /// <summary>
    /// Invalidates all note-related cache entries.
    /// </summary>
    /// <remarks>
    /// Expires every entry this instance has cached (individual items and lists), including any list
    /// whose request was in flight, so queries made after a write return fresh data from the API.
    /// </remarks>
    private void InvalidateAllNotesCaches()
    {
        this.cacheGeneration.Invalidate();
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
        string urlSegment = $"{NotesEndPoint}?project={Uri.EscapeDataString(projectUrl.AbsoluteUri)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cache.TryGetValue(cacheKey, out IEnumerable<NoteItem>? results))
        {
            List<NotesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<NotesRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, urlSegment), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Notes ?? Enumerable.Empty<NoteItem>())];
            this.SetCache(cacheKey, results, generation);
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
        string urlSegment = $"{NotesEndPoint}?contact={Uri.EscapeDataString(contactUrl.AbsoluteUri)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cache.TryGetValue(cacheKey, out IEnumerable<NoteItem>? results))
        {
            List<NotesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<NotesRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, urlSegment), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Notes ?? Enumerable.Empty<NoteItem>())];
            this.SetCache(cacheKey, results, generation);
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
    /// <exception cref="InvalidOperationException">Thrown when no note with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/notes/{id} and caches the result indefinitely.
    /// </remarks>
    public async Task<NoteItem> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{NotesEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cache.TryGetValue(cacheKey, out NoteItem? result))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            NoteRoot? root = await response.Content.ReadFromJsonAsync<NoteRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            result = root?.Note;
            this.SetCache(cacheKey, result, generation);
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
    /// This method calls POST /v2/notes?project={projectUrl} to create a new note. The cache is
    /// invalidated after a successful creation.
    /// </remarks>
    public async Task<NoteItem> CreateForProjectAsync(Uri projectUrl, NoteItem note, CancellationToken cancellationToken = default)
    {
        NoteRoot root = new() { Note = note };

        using HttpResponseMessage response = await this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}?project={Uri.EscapeDataString(projectUrl.AbsoluteUri)}"), root, cancellationToken).ConfigureAwait(false);

        NoteRoot? result = await response.Content.ReadFromJsonAsync<NoteRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        this.InvalidateAllNotesCaches();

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
    /// This method calls POST /v2/notes?contact={contactUrl} to create a new note. The cache is
    /// invalidated after a successful creation.
    /// </remarks>
    public async Task<NoteItem> CreateForContactAsync(Uri contactUrl, NoteItem note, CancellationToken cancellationToken = default)
    {
        NoteRoot root = new() { Note = note };

        using HttpResponseMessage response = await this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}?contact={Uri.EscapeDataString(contactUrl.AbsoluteUri)}"), root, cancellationToken).ConfigureAwait(false);

        NoteRoot? result = await response.Content.ReadFromJsonAsync<NoteRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        this.InvalidateAllNotesCaches();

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
    /// This method calls PUT /v2/notes/{id} to update the note. The cache is invalidated after a successful update.
    /// </remarks>
    public async Task<NoteItem> UpdateAsync(string id, NoteItem note, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        NoteRoot root = new() { Note = note };

        using HttpResponseMessage response = await this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken).ConfigureAwait(false);

        NoteRoot? result = await response.Content.ReadFromJsonAsync<NoteRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        this.InvalidateAllNotesCaches();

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
    /// This method calls DELETE /v2/notes/{id} to delete the note. The cache is invalidated after successful deletion.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.freeAgentClient.DeleteAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{NotesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

        this.InvalidateAllNotesCaches();
    }
}
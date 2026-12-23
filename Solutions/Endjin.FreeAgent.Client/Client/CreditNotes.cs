// <copyright file="CreditNotes.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing credit notes via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides comprehensive access to FreeAgent credit notes, which are documents
/// issued to customers to reduce the amount owed on invoices. Credit notes can be issued for returns,
/// discounts, or corrections, and can be in various statuses (draft, sent, open, refunded).
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="CreditNote"/>
/// <seealso cref="CreditNoteItem"/>
/// <seealso cref="Contact"/>
/// <seealso cref="Invoice"/>
public class CreditNotes
{
    private const string CreditNotesEndPoint = "v2/credit_notes";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CreditNotes"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing credit note data.</param>
    public CreditNotes(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<CreditNotes>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Creates a new credit note in FreeAgent.
    /// </summary>
    /// <param name="creditNote">The <see cref="CreditNote"/> object containing the credit note details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="CreditNote"/> object with server-assigned values (e.g., ID, URL, reference).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/credit_notes to create a new credit note. Credit notes reduce the
    /// amount owed on invoices and can be issued for returns, discounts, or corrections.
    /// </remarks>
    public async Task<CreditNote> CreateAsync(CreditNote creditNote, CancellationToken cancellationToken = default)
    {
        CreditNoteRoot root = new() { CreditNote = creditNote };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, CreditNotesEndPoint),
            root, cancellationToken)).ConfigureAwait(false);

        CreditNoteRoot? result = await response.Content.ReadFromJsonAsync<CreditNoteRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.CreditNote ?? throw new InvalidOperationException("Failed to deserialize credit note response.");
    }

    /// <summary>
    /// Retrieves credit notes from FreeAgent with optional filters.
    /// </summary>
    /// <param name="view">The view filter to apply. Valid values: "all", "recent_open_or_overdue", "open", "overdue", "open_or_overdue", "draft", "refunded", or "last_N_months" (e.g., "last_3_months"). Defaults to "all".</param>
    /// <param name="nestedCreditNoteItems">Whether to include nested credit note items in the response. Defaults to false.</param>
    /// <param name="contact">Filter by contact URI.</param>
    /// <param name="project">Filter by project URI.</param>
    /// <param name="updatedSince">Filter by last update date - only return credit notes updated after this date.</param>
    /// <param name="sort">Sort order: "created_at", "-created_at", "updated_at", or "-updated_at" (prefix with - for descending). Default is "created_at".</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="CreditNote"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/credit_notes with query parameters, handles pagination automatically,
    /// and caches the result for 5 minutes based on the query parameters combination.
    /// </remarks>
    public async Task<IEnumerable<CreditNote>> GetAllAsync(
        string view = "all",
        bool nestedCreditNoteItems = false,
        Uri? contact = null,
        Uri? project = null,
        DateTimeOffset? updatedSince = null,
        string? sort = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);

        List<string> queryParams = [$"view={Uri.EscapeDataString(view)}"];

        if (nestedCreditNoteItems)
        {
            queryParams.Add("nested_credit_note_items=true");
        }

        if (contact != null)
        {
            queryParams.Add($"contact={QueryValue.AbsoluteUri(contact)}");
        }

        if (project != null)
        {
            queryParams.Add($"project={QueryValue.AbsoluteUri(project)}");
        }

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (!string.IsNullOrWhiteSpace(sort))
        {
            queryParams.Add($"sort={Uri.EscapeDataString(sort)}");
        }

        string queryString = string.Join("&", queryParams);
        string cacheKey = $"{CreditNotesEndPoint}?{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<CreditNote>? results))
        {
            List<CreditNotesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<CreditNotesRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}?{queryString}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.CreditNotes)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all credit notes with a specific status from FreeAgent.
    /// </summary>
    /// <param name="status">The status to filter by: <c>Draft</c>, <c>Open</c>, <c>Overdue</c>, <c>Refunded</c>, <c>Written-off</c> or <c>all</c>.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="CreditNote"/> objects with the specified status.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="status"/> is not one of these.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls <see cref="GetAllAsync"/> with the view for the status. For a status without a view, it gets all
    /// items and filters them. Status values are case-insensitive.
    /// </remarks>
    public async Task<IEnumerable<CreditNote>> GetAllByStatusAsync(string status, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);

        string? view = status.ToLowerInvariant() switch
        {
            "all" => "all",
            "draft" => "draft",
            "open" => "open",
            "overdue" => "overdue",
            "refunded" => "refunded",
            "written-off" => null,
            _ => throw new ArgumentException($"'{status}' is not a status that FreeAgent documents.", nameof(status)),
        };

        if (view is not null)
        {
            return await this.GetAllAsync(view, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // FreeAgent has no view for these statuses.
        IEnumerable<CreditNote> all = await this.GetAllAsync("all", cancellationToken: cancellationToken).ConfigureAwait(false);
        return [.. all.Where(x => string.Equals(x.Status, status, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// Retrieves all credit notes associated with a specific contact from FreeAgent.
    /// </summary>
    /// <param name="contactUri">The URI of the contact to filter credit notes by.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="CreditNote"/> objects associated with the specified contact.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/credit_notes?contact={contactUri}, handles pagination automatically, and caches
    /// the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<CreditNote>> GetAllByContactAsync(Uri contactUri, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{CreditNotesEndPoint}/contact/{contactUri}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<CreditNote>? results))
        {
            List<CreditNotesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<CreditNotesRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}?contact={QueryValue.AbsoluteUri(contactUri)}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.CreditNotes)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all credit notes associated with a specific project from FreeAgent.
    /// </summary>
    /// <param name="projectUri">The URI of the project to filter credit notes by.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="CreditNote"/> objects associated with the specified project.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/credit_notes?project={projectUri}, handles pagination automatically, and caches
    /// the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<CreditNote>> GetAllByProjectAsync(Uri projectUri, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{CreditNotesEndPoint}/project/{projectUri}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<CreditNote>? results))
        {
            List<CreditNotesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<CreditNotesRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}?project={QueryValue.AbsoluteUri(projectUri)}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.CreditNotes)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific credit note by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="CreditNote"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/credit_notes/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<CreditNote> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{CreditNotesEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out CreditNote? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
                new Uri(freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            CreditNoteRoot? root = await response.Content.ReadFromJsonAsync<CreditNoteRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = root?.CreditNote;
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Credit note with ID {id} not found.");
    }

    /// <summary>
    /// Updates an existing credit note in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note to update.</param>
    /// <param name="creditNote">The <see cref="CreditNote"/> object containing the updated credit note details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="CreditNote"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/credit_notes/{id} to update the credit note.
    /// To change some values of a fetched credit note, or to clear a value, use
    /// <see cref="UpdateAsync(string, CreditNote, CreditNote, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<CreditNote> UpdateAsync(string id, CreditNote creditNote, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        CreditNoteRoot root = new() { CreditNote = creditNote };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}/{Uri.EscapeDataString(id)}"),
            root, cancellationToken)).ConfigureAwait(false);

        CreditNoteRoot? result = await response.Content.ReadOptionalJsonAsync<CreditNoteRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.CreditNote ?? throw new InvalidOperationException("Failed to deserialize credit note response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a credit note.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note.</param>
    /// <param name="original">The credit note as FreeAgent returned it.</param>
    /// <param name="updated">The same credit note with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated credit note. If nothing differs, no update is sent.</returns>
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
    public async Task<CreditNote> UpdateAsync(string id, CreditNote original, CreditNote updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("credit_note", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}/{Uri.EscapeDataString(id)}"),
            root, cancellationToken)).ConfigureAwait(false);

        CreditNoteRoot? result = await response.Content.ReadOptionalJsonAsync<CreditNoteRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.CreditNote ?? throw new InvalidOperationException("Failed to deserialize credit note response.");
    }

    /// <summary>
    /// Deletes a credit note from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/credit_notes/{id} to delete the credit note. Only credit notes in
    /// draft status can be deleted.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves a credit note as a PDF document from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note to retrieve as PDF.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// PDF document as a byte array.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response has no PDF content.</exception>
    /// <exception cref="FormatException">Thrown when the PDF content is not valid base64.</exception>
    /// <remarks>
    /// This method calls GET /v2/credit_notes/{id}/pdf to retrieve the credit note as a PDF document.
    /// The API returns a JSON response with base64-encoded PDF content, which is decoded before returning.
    /// The result is not cached as PDF generation may vary.
    /// </remarks>
    public async Task<byte[]> GetPdfAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}/{Uri.EscapeDataString(id)}/pdf"), cancellationToken).ConfigureAwait(false);

        CreditNotePdfRoot? result = await response.Content.ReadFromJsonAsync<CreditNotePdfRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        if (result?.Pdf?.Content is null)
        {
            throw new InvalidOperationException("The PDF content was not returned in the expected format.");
        }

        return Convert.FromBase64String(result.Pdf.Content);
    }

    /// <summary>
    /// Marks a credit note as sent in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note to mark as sent.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="CreditNote"/> object with its status changed to sent.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/credit_notes/{id}/transitions/mark_as_sent to change the credit note
    /// status from draft to sent.
    /// </remarks>
    public async Task<CreditNote> MarkAsSentAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_sent"),
            () => JsonContent.Create(new { }), cancellationToken)).ConfigureAwait(false);

        CreditNoteRoot? root = await response.Content.ReadOptionalJsonAsync<CreditNoteRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.CreditNote ?? throw new InvalidOperationException("Failed to deserialize credit note response.");
    }

    /// <summary>
    /// Marks a credit note as draft in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note to mark as draft.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="CreditNote"/> object with its status changed to draft.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/credit_notes/{id}/transitions/mark_as_draft to change the credit note
    /// status back to draft from sent.
    /// </remarks>
    public async Task<CreditNote> MarkAsDraftAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_draft"),
            () => JsonContent.Create(new { }), cancellationToken)).ConfigureAwait(false);

        CreditNoteRoot? root = await response.Content.ReadOptionalJsonAsync<CreditNoteRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.CreditNote ?? throw new InvalidOperationException("Failed to deserialize credit note response.");
    }


    /// <summary>
    /// Sends a credit note via email through FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the credit note to send.</param>
    /// <param name="email">The <see cref="InvoiceEmail"/> object containing email details (recipients, subject, body).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="CreditNote"/> object with its status changed to sent.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/credit_notes/{id}/send_email to send the credit note. The credit note
    /// status is automatically changed to "sent".
    /// </remarks>
    public async Task<CreditNote> SendEmailAsync(string id, InvoiceEmail email, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        CreditNoteEmailRoot emailRoot = new()
        {
            CreditNote = new CreditNoteEmailWrapper { Email = email }
        };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionJsonAsync(
            HttpMethod.Post,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{CreditNotesEndPoint}/{Uri.EscapeDataString(id)}/send_email"),
            emailRoot, cancellationToken)).ConfigureAwait(false);

        CreditNoteRoot? root = await response.Content.ReadOptionalJsonAsync<CreditNoteRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.CreditNote ?? throw new InvalidOperationException("Failed to deserialize credit note response.");
    }
}

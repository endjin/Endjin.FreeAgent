// <copyright file="Invoices.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing invoices via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides comprehensive access to FreeAgent invoices, which represent sales documents
/// sent to customers for payment. Invoices can be in various statuses (Draft, Scheduled To Email, Open, Zero Value,
/// Overdue, Paid, Overpaid, Refunded, Written-off, Part written-off) and can be associated with contacts and projects.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="Invoice"/>
/// <seealso cref="InvoiceItem"/>
/// <seealso cref="Contact"/>
/// <seealso cref="Project"/>
public class Invoices
{
    private const string InvoicesEndPoint = "v2/invoices";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="Invoices"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing invoice data.</param>
    public Invoices(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Invoices>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Creates a new invoice in FreeAgent.
    /// </summary>
    /// <param name="invoice">The <see cref="Invoice"/> object containing the invoice details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Invoice"/> object with server-assigned values (e.g., ID, URL, reference).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/invoices to create a new invoice.
    /// Whether it succeeds or fails, the write expires all cached resource data that writes can change.
    /// </remarks>
    public async Task<Invoice> CreateAsync(Invoice invoice, CancellationToken cancellationToken = default)
    {
        InvoiceRoot root = new() { Invoice = invoice };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, InvoicesEndPoint),
            root, cancellationToken)).ConfigureAwait(false);

        InvoiceRoot? result = await response.Content.ReadFromJsonAsync<InvoiceRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Invoice ?? throw new InvalidOperationException("Failed to deserialize invoice response.");
    }

    /// <summary>
    /// Retrieves invoices from FreeAgent filtered by view.
    /// </summary>
    /// <param name="view">
    /// The view filter to apply. Supported values:
    /// <list type="bullet">
    /// <item><description>"all" - All invoices (default)</description></item>
    /// <item><description>"recent_open_or_overdue" - Recently open or overdue invoices</description></item>
    /// <item><description>"open" - Open invoices</description></item>
    /// <item><description>"overdue" - Overdue invoices</description></item>
    /// <item><description>"open_or_overdue" - Open or overdue invoices</description></item>
    /// <item><description>"draft" - Draft invoices</description></item>
    /// <item><description>"paid" - Paid invoices</description></item>
    /// <item><description>"scheduled_to_email" - Invoices scheduled to be emailed</description></item>
    /// <item><description>"thank_you_emails" - Invoices with thank you emails enabled</description></item>
    /// <item><description>"reminder_emails" - Invoices with reminder emails enabled</description></item>
    /// <item><description>"last_N_months" - Invoices from the last N months (e.g., "last_3_months")</description></item>
    /// </list>
    /// </param>
    /// <param name="updatedSince">Optional filter to retrieve only invoices updated after this timestamp (ISO 8601 format).</param>
    /// <param name="sort">Optional sort parameter. Use "created_at", "-created_at", "updated_at", or "-updated_at" (prefix with '-' for descending).</param>
    /// <param name="nestedInvoiceItems">If true, includes invoice line items in the response. Defaults to false.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Invoice"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/invoices with the specified query parameters, handles pagination automatically,
    /// and caches the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Invoice>> GetAllAsync(
        string view = "all",
        DateTimeOffset? updatedSince = null,
        string? sort = null,
        bool nestedInvoiceItems = false,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(view, updatedSince, sort, nestedInvoiceItems, contact: null, project: null);
        string cacheKey = $"{InvoicesEndPoint}?{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Invoice>? results))
        {
            List<InvoicesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<InvoicesRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}?{queryString}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Invoices)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves one page of invoices from FreeAgent with optional filtering, without following pagination links.
    /// </summary>
    /// <param name="page">The one-based number of the page to get.</param>
    /// <param name="perPage">The number of invoices per page, from 1 to <see cref="ClientBase.MaximumPerPage"/>.</param>
    /// <param name="view">The view filter to apply, as for <see cref="GetAllAsync"/>. Defaults to "all".</param>
    /// <param name="updatedSince">Optional filter to retrieve only invoices updated after this timestamp (ISO 8601 format).</param>
    /// <param name="sort">Optional sort parameter. Use "created_at", "-created_at", "updated_at", or "-updated_at" (prefix with '-' for descending).</param>
    /// <param name="nestedInvoiceItems">If true, includes invoice line items in the response. Defaults to false.</param>
    /// <param name="contact">
    /// Optional URI of a contact, to get only the invoices for that contact: the <c>contact</c> parameter that
    /// <see cref="GetAllByContactAsync"/> sends. It cannot be combined with <paramref name="project"/>.
    /// </param>
    /// <param name="project">
    /// Optional URI of a project, to get only the invoices related to that project: the <c>project</c>
    /// parameter that <see cref="GetAllByProjectAsync"/> sends. It cannot be combined with <paramref name="contact"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the page of
    /// <see cref="Invoice"/> objects, the total number of matching invoices if FreeAgent sends it, and whether a
    /// later page exists.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when both <paramref name="contact"/> and <paramref name="project"/> are given, or when either is
    /// relative or has a query string or fragment.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="page"/> is less than 1, or <paramref name="perPage"/> is less than 1 or more
    /// than <see cref="ClientBase.MaximumPerPage"/>.
    /// </exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method sends exactly one request, GET /v2/invoices with the same filter parameters as
    /// <see cref="GetAllAsync"/>, then <c>contact</c> or <c>project</c> if given, plus <c>page</c> and
    /// <c>per_page</c>. The result is not cached, so every call sends a request.
    /// </para>
    /// <para>
    /// FreeAgent documents listing the invoices of a contact and of a project as separate requests, each with
    /// only that parameter, so this method refuses to send both. It does send <c>contact</c> or <c>project</c>
    /// with the other filters, including <c>view=all</c>, which is FreeAgent's default view; FreeAgent does not
    /// document how it combines them with the other filters.
    /// </para>
    /// </remarks>
    public async Task<FreeAgentPage<Invoice>> GetPageAsync(
        int page,
        int perPage,
        string view = "all",
        DateTimeOffset? updatedSince = null,
        string? sort = null,
        bool nestedInvoiceItems = false,
        Uri? contact = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(view, updatedSince, sort, nestedInvoiceItems, contact, project);

        return await this.freeAgentClient.ExecutePageRequestAsync<InvoicesRoot, Invoice>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}?{queryString}"),
            page,
            perPage,
            root => root.Invoices,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all invoices from FreeAgent with optional filtering, as an asynchronous stream
    /// that requests each page only when it is needed.
    /// </summary>
    /// <param name="view">The view filter to apply, as for <see cref="GetAllAsync"/>. Defaults to "all".</param>
    /// <param name="updatedSince">Optional filter to retrieve only invoices updated after this timestamp (ISO 8601 format).</param>
    /// <param name="sort">Optional sort parameter. Use "created_at", "-created_at", "updated_at", or "-updated_at" (prefix with '-' for descending).</param>
    /// <param name="nestedInvoiceItems">If true, includes invoice line items in the response. Defaults to false.</param>
    /// <param name="contact">
    /// Optional URI of a contact, to get only the invoices for that contact: the <c>contact</c> parameter that
    /// <see cref="GetAllByContactAsync"/> sends. It cannot be combined with <paramref name="project"/>.
    /// </param>
    /// <param name="project">
    /// Optional URI of a project, to get only the invoices related to that project: the <c>project</c>
    /// parameter that <see cref="GetAllByProjectAsync"/> sends. It cannot be combined with <paramref name="contact"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the enumeration.</param>
    /// <returns>
    /// An asynchronous stream of the <see cref="Invoice"/> objects on every page.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when both <paramref name="contact"/> and <paramref name="project"/> are given, or when either is
    /// relative or has a query string or fragment.
    /// </exception>
    /// <exception cref="FreeAgentApiException">Thrown during the enumeration when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown during the enumeration when a response cannot be deserialized, or when a next-page link is one that
    /// <see cref="ClientBase.ExecuteRequestAndFollowLinksAsyncEnumerable{T}"/> does not follow.
    /// </exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/invoices with the same filter parameters as <see cref="GetAllAsync"/>, then
    /// <c>contact</c> or <c>project</c> if given.
    /// It requests a page only when the enumeration reaches it, so stopping early sends no more requests, and
    /// it holds one page in memory instead of the whole list. The arguments are checked when the method is
    /// called; the first request is sent when the enumeration starts.
    /// </para>
    /// <para>
    /// The result is not cached, so every enumeration sends its own requests. If a later page fails, the
    /// invoices already yielded stay yielded.
    /// </para>
    /// <para>
    /// FreeAgent documents listing the invoices of a contact and of a project as separate requests, so this method
    /// refuses to send both, as <see cref="GetPageAsync"/> does.
    /// </para>
    /// </remarks>
    public IAsyncEnumerable<Invoice> GetAllAsyncEnumerable(
        string view = "all",
        DateTimeOffset? updatedSince = null,
        string? sort = null,
        bool nestedInvoiceItems = false,
        Uri? contact = null,
        Uri? project = null,
        CancellationToken cancellationToken = default)
    {
        string queryString = ListQuery(view, updatedSince, sort, nestedInvoiceItems, contact, project);

        return this.freeAgentClient.ExecuteListRequestAsyncEnumerable<InvoicesRoot, Invoice>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}?{queryString}"),
            root => root.Invoices,
            cancellationToken);
    }

    /// <summary>
    /// Builds the query string, without its leading <c>?</c>, of a request for the invoices list, shared by
    /// <see cref="GetAllAsync"/>, <see cref="GetPageAsync"/> and <see cref="GetAllAsyncEnumerable"/> so that all
    /// send the same filters.
    /// </summary>
    private static string ListQuery(
        string view,
        DateTimeOffset? updatedSince,
        string? sort,
        bool nestedInvoiceItems,
        Uri? contact,
        Uri? project)
    {
        ArgumentNullException.ThrowIfNull(view);

        if (contact is not null && project is not null)
        {
            throw new ArgumentException("Give a contact or a project, not both: FreeAgent lists the invoices of a contact and of a project separately.", nameof(project));
        }

        List<string> queryParams = [$"view={Uri.EscapeDataString(view)}"];

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (!string.IsNullOrEmpty(sort))
        {
            queryParams.Add($"sort={Uri.EscapeDataString(sort)}");
        }

        if (nestedInvoiceItems)
        {
            queryParams.Add("nested_invoice_items=true");
        }

        if (contact is not null)
        {
            queryParams.Add($"contact={QueryValue.AbsoluteUri(contact)}");
        }

        if (project is not null)
        {
            queryParams.Add($"project={QueryValue.AbsoluteUri(project)}");
        }

        return string.Join("&", queryParams);
    }

    /// <summary>
    /// Retrieves invoices from FreeAgent filtered by status.
    /// </summary>
    /// <param name="status">The status to filter by: <c>Draft</c>, <c>Scheduled To Email</c>, <c>Open</c>, <c>Zero Value</c>, <c>Overdue</c>, <c>Paid</c>, <c>Overpaid</c>, <c>Refunded</c>, <c>Written-off</c>, <c>Part written-off</c> or <c>all</c>.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Invoice"/> objects with the specified status.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="status"/> is not one of these.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls <see cref="GetAllAsync"/> with the view for the status. For a status without a view, it gets all
    /// items and filters them. Status values are case-insensitive.
    /// </remarks>
    public async Task<IEnumerable<Invoice>> GetAllByStatusAsync(string status, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);

        string? view = status.ToLowerInvariant() switch
        {
            "all" => "all",
            "draft" => "draft",
            "open" => "open",
            "overdue" => "overdue",
            "paid" => "paid",
            "scheduled_to_email" or "scheduled to email" or "scheduled" => "scheduled_to_email",
            "zero value" or "overpaid" or "refunded" or "written-off" or "part written-off" => null,
            _ => throw new ArgumentException($"'{status}' is not a status that FreeAgent documents.", nameof(status)),
        };

        if (view is not null)
        {
            return await this.GetAllAsync(view, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // FreeAgent has no view for these statuses.
        IEnumerable<Invoice> all = await this.GetAllAsync("all", cancellationToken: cancellationToken).ConfigureAwait(false);
        return [.. all.Where(x => string.Equals(x.Status, status, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// Retrieves all invoices associated with a specific contact from FreeAgent.
    /// </summary>
    /// <param name="contactUri">The URI of the contact to filter invoices by.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Invoice"/> objects associated with the specified contact.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/invoices?contact={contactUri}, handles pagination automatically, and caches
    /// the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Invoice>> GetAllByContactAsync(Uri contactUri, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{InvoicesEndPoint}/contact/{contactUri}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Invoice>? results))
        {
            List<InvoicesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<InvoicesRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}?contact={QueryValue.AbsoluteUri(contactUri)}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Invoices)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all invoices associated with a specific project from FreeAgent.
    /// </summary>
    /// <param name="projectUri">The URI of the project to filter invoices by.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Invoice"/> objects associated with the specified project.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/invoices?project={projectUri}, handles pagination automatically, and caches
    /// the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Invoice>> GetAllByProjectAsync(Uri projectUri, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{InvoicesEndPoint}/project/{projectUri}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Invoice>? results))
        {
            List<InvoicesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<InvoicesRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}?project={QueryValue.AbsoluteUri(projectUri)}"), cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Invoices)];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific invoice by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Invoice"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/invoices/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<Invoice> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{InvoicesEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Invoice? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            InvoiceRoot? root = await response.Content.ReadFromJsonAsync<InvoiceRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = root?.Invoice;
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Invoice with ID {id} not found.");
    }

    /// <summary>
    /// Updates an existing invoice in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to update.</param>
    /// <param name="invoice">The <see cref="Invoice"/> object containing the updated invoice details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Invoice"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/invoices/{id} to update the invoice.
    /// To change some values of a fetched invoice, or to clear a value, use
    /// <see cref="UpdateAsync(string, Invoice, Invoice, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Invoice> UpdateAsync(string id, Invoice invoice, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        InvoiceRoot root = new() { Invoice = invoice };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}"),
            root, cancellationToken)).ConfigureAwait(false);

        InvoiceRoot? result = await response.Content.ReadOptionalJsonAsync<InvoiceRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Invoice ?? throw new InvalidOperationException("Failed to deserialize invoice response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a invoice.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice.</param>
    /// <param name="original">The invoice as FreeAgent returned it.</param>
    /// <param name="updated">The same invoice with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated invoice. If nothing differs, no update is sent.</returns>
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
    public async Task<Invoice> UpdateAsync(string id, Invoice original, Invoice updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("invoice", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}"),
            root, cancellationToken)).ConfigureAwait(false);

        InvoiceRoot? result = await response.Content.ReadOptionalJsonAsync<InvoiceRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Invoice ?? throw new InvalidOperationException("Failed to deserialize invoice response.");
    }

    /// <summary>
    /// Deletes an invoice from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/invoices/{id} to delete the invoice. Only invoices in draft status
    /// can be deleted.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends an invoice via email through FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to send.</param>
    /// <param name="email">The <see cref="InvoiceEmail"/> object containing email details (recipients, subject, body).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Invoice"/> object with its status changed to sent.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/invoices/{id}/send_email to send the invoice. The invoice status is
    /// automatically changed to "sent".
    /// </remarks>
    public async Task<Invoice> SendEmailAsync(string id, InvoiceEmail email, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        InvoiceEmailRoot emailRoot = new()
        {
            Invoice = new InvoiceEmailWrapper { Email = email }
        };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionJsonAsync(
            HttpMethod.Post,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}/send_email"),
            emailRoot, cancellationToken)).ConfigureAwait(false);

        InvoiceRoot? root = await response.Content.ReadOptionalJsonAsync<InvoiceRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Invoice ?? throw new InvalidOperationException("Failed to deserialize invoice response.");
    }

    /// <summary>
    /// Marks an invoice as sent in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to mark as sent.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Invoice"/> object with its status changed to Open.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/invoices/{id}/transitions/mark_as_sent to manually mark the invoice as sent without
    /// actually emailing it. The invoice status changes to Open and the SentAt timestamp is set.
    /// </remarks>
    public async Task<Invoice> MarkAsSentAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_sent"),
            () => JsonContent.Create(new object()), cancellationToken)).ConfigureAwait(false);

        InvoiceRoot? root = await response.Content.ReadOptionalJsonAsync<InvoiceRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Invoice ?? throw new InvalidOperationException("Failed to deserialize invoice response.");
    }

    /// <summary>
    /// Writes off a sent, overdue invoice as unpaid in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to write off.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Invoice"/> object after the write-off.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/invoices/{id}/transitions/mark_as_cancelled to write off an invoice that will not be
    /// paid. The invoice must be sent, and its due date must be in the past. To return an invoice to draft, use
    /// <see cref="MarkAsDraftAsync"/>.
    /// </remarks>
    public async Task<Invoice> MarkAsCancelledAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_cancelled"),
            () => JsonContent.Create(new object()), cancellationToken)).ConfigureAwait(false);

        InvoiceRoot? root = await response.Content.ReadOptionalJsonAsync<InvoiceRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Invoice ?? throw new InvalidOperationException("Failed to deserialize invoice response.");
    }

    /// <summary>
    /// Marks an invoice as scheduled for emailing in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to mark as scheduled.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Invoice"/> object with its status changed to Scheduled To Email.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/invoices/{id}/transitions/mark_as_scheduled to schedule the invoice for later sending.
    /// </remarks>
    public async Task<Invoice> MarkAsScheduledAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_scheduled"),
            () => JsonContent.Create(new object()), cancellationToken)).ConfigureAwait(false);

        InvoiceRoot? root = await response.Content.ReadOptionalJsonAsync<InvoiceRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Invoice ?? throw new InvalidOperationException("Failed to deserialize invoice response.");
    }

    /// <summary>
    /// Marks an invoice as draft in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to mark as draft.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Invoice"/> object with its status changed to draft.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/invoices/{id}/transitions/mark_as_draft to return the invoice to draft status, allowing
    /// further editing.
    /// </remarks>
    public async Task<Invoice> MarkAsDraftAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_draft"),
            () => JsonContent.Create(new object()), cancellationToken)).ConfigureAwait(false);

        InvoiceRoot? root = await response.Content.ReadOptionalJsonAsync<InvoiceRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Invoice ?? throw new InvalidOperationException("Failed to deserialize invoice response.");
    }

    /// <summary>
    /// Retrieves the PDF representation of an invoice from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to retrieve as PDF.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a byte array
    /// with the PDF content of the invoice.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response has no PDF content.</exception>
    /// <exception cref="FormatException">Thrown when the PDF content is not valid base64.</exception>
    /// <remarks>
    /// This method calls GET /v2/invoices/{id}/pdf to retrieve the invoice as a PDF document. The API
    /// returns a JSON response with base64-encoded PDF content which is decoded to raw bytes. The result
    /// is not cached as PDF generation may vary.
    /// </remarks>
    public async Task<byte[]> GetPdfAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}/pdf"), cancellationToken).ConfigureAwait(false);

        InvoicePdfRoot? root = await response.Content.ReadFromJsonAsync<InvoicePdfRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        string? base64Content = root?.Pdf?.Content;
        if (string.IsNullOrEmpty(base64Content))
        {
            throw new InvalidOperationException("Failed to retrieve PDF content from response.");
        }

        return Convert.FromBase64String(base64Content);
    }

    /// <summary>
    /// Creates a duplicate of an existing invoice in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to duplicate.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// newly created <see cref="Invoice"/> object with Draft status and the same details as the original.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/invoices/{id}/duplicate to create a copy of the invoice.
    /// The new invoice will have Draft status with all the same line items and details.
    /// </remarks>
    public async Task<Invoice> DuplicateAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Post,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}/duplicate"),
            () => JsonContent.Create(new object()), cancellationToken)).ConfigureAwait(false);

        InvoiceRoot? result = await response.Content.ReadOptionalJsonAsync<InvoiceRoot>(cancellationToken).ConfigureAwait(false);

        return result?.Invoice ?? throw new InvalidOperationException("Failed to deserialize invoice response.");
    }

    /// <summary>
    /// Converts a negative draft invoice to a credit note in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to convert.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="CreditNote"/> that replaces the invoice.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the response does not contain the credit note. The invoice has been converted, so do not repeat the call.
    /// </exception>
    /// <remarks>
    /// This method calls PUT /v2/invoices/{id}/transitions/convert_to_credit_note to convert a draft invoice
    /// with negative values to a credit note. The invoice must be in draft status and have a negative total.
    /// </remarks>
    public async Task<CreditNote> ConvertToCreditNoteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}/transitions/convert_to_credit_note"),
            () => JsonContent.Create(new object()), cancellationToken)).ConfigureAwait(false);

        CreditNoteRoot? root = await response.Content.ReadOptionalJsonAsync<CreditNoteRoot>(cancellationToken).ConfigureAwait(false);

        return root?.CreditNote ?? throw new InvalidOperationException($"Invoice {id} was converted, but the response did not contain the credit note.");
    }

    /// <summary>
    /// Initiates a GoCardless Direct Debit payment for an invoice in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the invoice to initiate payment for.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls POST /v2/invoices/{id}/direct_debit to initiate a GoCardless Direct Debit payment.
    /// The invoice must have an open status and the customer must have an active GoCardless mandate.
    /// </remarks>
    public async Task InitiateDirectDebitAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Post,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/{Uri.EscapeDataString(id)}/direct_debit"),
            () => JsonContent.Create(new object()), cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves the activity timeline for all invoices from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="InvoiceTimelineEntry"/> objects representing the chronological activity log.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/invoices/timeline to retrieve a chronological log of all invoice-related
    /// activities including creation, updates, emails sent, payments received, and status changes.
    /// The timeline provides a complete audit trail for invoice lifecycle management.
    /// Pagination links are followed so that the entries from every page are returned.
    /// </remarks>
    public async Task<IEnumerable<InvoiceTimelineEntry>> GetTimelineAsync(CancellationToken cancellationToken = default)
    {
        List<InvoiceTimelineRoot> pages = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<InvoiceTimelineRoot>(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{InvoicesEndPoint}/timeline"), cancellationToken).ConfigureAwait(false);

        return [.. pages.SelectMany(page => page.TimelineEntries ?? [])];
    }
}

// <copyright file="Estimates.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing estimates (quotes) via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent estimates, which are quotes sent to potential customers
/// before work begins. Estimates can be in various statuses (draft, sent, approved, rejected, invoiced) and
/// can later be converted into invoices once accepted.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance. The class also provides specialized methods for
/// calculating projected monthly revenue based on estimate data.
/// </para>
/// </remarks>
/// <seealso cref="Estimate"/>
/// <seealso cref="EstimateItem"/>
/// <seealso cref="Contact"/>
/// <seealso cref="Project"/>
public partial class Estimates
{
    private const string EstimatesEndPoint = "v2/estimates";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="Estimates"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing estimate data.</param>
    public Estimates(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Estimates>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Retrieves all estimates from FreeAgent.
    /// </summary>
    /// <param name="updatedSince">Optional filter to retrieve only estimates updated after this timestamp (ISO 8601 format).</param>
    /// <param name="nestedEstimateItems">If true, includes estimate line items in the response. Defaults to false.</param>
    /// <param name="fromDate">Optional start date for filtering estimates (YYYY-MM-DD format).</param>
    /// <param name="toDate">Optional end date for filtering estimates (YYYY-MM-DD format).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// all <see cref="Estimate"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/estimates with optional query parameters, handles pagination automatically
    /// and caches the result. Any write through this client expires the cached result.
    /// </remarks>
    public async Task<IEnumerable<Estimate>> GetAllAsync(
        DateTimeOffset? updatedSince = null,
        bool nestedEstimateItems = false,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        List<string> queryParams = [];

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (nestedEstimateItems)
        {
            queryParams.Add("nested_estimate_items=true");
        }

        if (fromDate.HasValue)
        {
            queryParams.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate.HasValue)
        {
            queryParams.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        string queryString = queryParams.Count > 0 ? "?" + string.Join("&", queryParams) : string.Empty;
        string cacheKey = $"{EstimatesEndPoint}{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Estimate>? results))
        {
            List<EstimatesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<EstimatesRoot>(
                new Uri(freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}{queryString}"), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Estimates ?? Enumerable.Empty<Estimate>())];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves estimates from FreeAgent filtered by status.
    /// </summary>
    /// <param name="status">The status filter to apply. Valid values: "all", "recent", "draft", "non_draft", "sent", "approved", "rejected", "invoiced".</param>
    /// <param name="updatedSince">Optional filter to retrieve only estimates updated after this timestamp (ISO 8601 format).</param>
    /// <param name="nestedEstimateItems">If true, includes estimate line items in the response. Defaults to false.</param>
    /// <param name="fromDate">Optional start date for filtering estimates (YYYY-MM-DD format).</param>
    /// <param name="toDate">Optional end date for filtering estimates (YYYY-MM-DD format).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Estimate"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="status"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/estimates?view={status} with optional additional query parameters, handles pagination
    /// automatically, and caches the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Estimate>> GetAllByStatusAsync(
        string status,
        DateTimeOffset? updatedSince = null,
        bool nestedEstimateItems = false,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);

        List<string> queryParams = [$"view={Uri.EscapeDataString(status)}"];

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (nestedEstimateItems)
        {
            queryParams.Add("nested_estimate_items=true");
        }

        if (fromDate.HasValue)
        {
            queryParams.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate.HasValue)
        {
            queryParams.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        string queryString = string.Join("&", queryParams);
        string cacheKey = $"{EstimatesEndPoint}?{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Estimate>? results))
        {
            List<EstimatesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<EstimatesRoot>(
                new Uri(freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}?{queryString}"), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Estimates ?? Enumerable.Empty<Estimate>())];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific estimate by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Estimate"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/estimates/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<Estimate> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string urlSegment = $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Estimate? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(freeAgentClient.ApiBaseUrl, urlSegment), cancellationToken).ConfigureAwait(false);

            EstimateRoot content = await response.Content.ReadAsAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

            results = content.Estimate;
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Estimate with ID {id} not found.");
    }

    /// <summary>
    /// Creates a new estimate in FreeAgent.
    /// </summary>
    /// <param name="estimate">The <see cref="Estimate"/> object containing the estimate details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Estimate"/> object with server-assigned values (e.g., ID, URL, reference).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/estimates to create a new estimate.
    /// Whether it succeeds or fails, the write expires all cached resource data that writes can change.
    /// </remarks>
    public async Task<Estimate> CreateAsync(Estimate estimate, CancellationToken cancellationToken = default)
    {
        EstimateRoot root = new() { Estimate = estimate };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, EstimatesEndPoint),
            root, cancellationToken)).ConfigureAwait(false);

        EstimateRoot? result = await response.Content.ReadFromJsonAsync<EstimateRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Updates an existing estimate in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to update.</param>
    /// <param name="estimate">The <see cref="Estimate"/> object containing the updated estimate details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Estimate"/> object as returned by the API.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/estimates/{id} to update the estimate.
    /// To change some values of a fetched estimate, or to clear a value, use
    /// <see cref="UpdateAsync(string, Estimate, Estimate, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Estimate> UpdateAsync(string id, Estimate estimate, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        EstimateRoot root = new() { Estimate = estimate };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}"),
            root, cancellationToken)).ConfigureAwait(false);

        EstimateRoot? result = await response.Content.ReadOptionalJsonAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a estimate.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate.</param>
    /// <param name="original">The estimate as FreeAgent returned it.</param>
    /// <param name="updated">The same estimate with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated estimate. If nothing differs, no update is sent.</returns>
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
    public async Task<Estimate> UpdateAsync(string id, Estimate original, Estimate updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("estimate", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}"),
            root, cancellationToken)).ConfigureAwait(false);

        EstimateRoot? result = await response.Content.ReadOptionalJsonAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Deletes an estimate from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/estimates/{id} to delete the estimate. Only estimates in draft
    /// status can be deleted.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Marks an estimate as sent in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to mark as sent.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Estimate"/> object with its status changed to sent.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/estimates/{id}/transitions/mark_as_sent to mark the estimate as sent.
    /// </remarks>
    public async Task<Estimate> MarkAsSentAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_sent"),
            () => JsonContent.Create(new { }), cancellationToken)).ConfigureAwait(false);

        EstimateRoot? root = await response.Content.ReadOptionalJsonAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Marks an estimate as draft in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to mark as draft.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Estimate"/> object with its status changed to draft.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/estimates/{id}/transitions/mark_as_draft to return the estimate to draft status,
    /// allowing further editing.
    /// </remarks>
    public async Task<Estimate> MarkAsDraftAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_draft"),
            () => JsonContent.Create(new { }), cancellationToken)).ConfigureAwait(false);

        EstimateRoot? root = await response.Content.ReadOptionalJsonAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Marks an estimate as approved in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to mark as approved.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Estimate"/> object with its status changed to approved.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/estimates/{id}/transitions/mark_as_approved to mark the estimate as approved
    /// by the client.
    /// </remarks>
    public async Task<Estimate> MarkAsApprovedAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_approved"),
            () => JsonContent.Create(new { }), cancellationToken)).ConfigureAwait(false);

        EstimateRoot? root = await response.Content.ReadOptionalJsonAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Marks an estimate as rejected in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to mark as rejected.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Estimate"/> object with its status changed to rejected.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/estimates/{id}/transitions/mark_as_rejected to mark the estimate as rejected
    /// by the client.
    /// </remarks>
    public async Task<Estimate> MarkAsRejectedAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}/transitions/mark_as_rejected"),
            () => JsonContent.Create(new { }), cancellationToken)).ConfigureAwait(false);

        EstimateRoot? root = await response.Content.ReadOptionalJsonAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Converts an estimate to an invoice in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to convert.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Estimate"/> object with status "Invoiced" and an invoice URL reference.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/estimates/{id}/transitions/convert_to_invoice to convert an approved estimate
    /// into a draft invoice. The estimate must be in approved status. The response contains the updated estimate
    /// with status changed to "Invoiced" and an invoice URL.
    /// </remarks>
    public async Task<Estimate> ConvertToInvoiceAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}/transitions/convert_to_invoice"),
            () => JsonContent.Create(new { }), cancellationToken)).ConfigureAwait(false);

        EstimateRoot? root = await response.Content.ReadOptionalJsonAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Retrieves the PDF representation of an estimate from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to retrieve as PDF.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a byte array
    /// with the PDF content of the estimate.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response has no PDF content.</exception>
    /// <exception cref="FormatException">Thrown when the PDF content is not valid base64.</exception>
    /// <remarks>
    /// This method calls GET /v2/estimates/{id}/pdf to retrieve the estimate as a PDF document.
    /// The API returns a JSON response with base64-encoded PDF content, which is decoded before returning.
    /// The result is not cached as PDF generation may vary.
    /// </remarks>
    public async Task<byte[]> GetPdfAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}/pdf"), cancellationToken).ConfigureAwait(false);

        EstimatePdfRoot? result = await response.Content.ReadFromJsonAsync<EstimatePdfRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        if (result?.Pdf?.Content is null)
        {
            throw new InvalidOperationException("The PDF content was not returned in the expected format.");
        }

        return Convert.FromBase64String(result.Pdf.Content);
    }

    /// <summary>
    /// Creates a duplicate of an existing estimate in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to duplicate.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// newly created <see cref="Estimate"/> object with Draft status and the same details as the original.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/estimates/{id}/duplicate to create a copy of the estimate.
    /// The new estimate will have Draft status with all the same line items and details.
    /// </remarks>
    public async Task<Estimate> DuplicateAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionAsync(
            HttpMethod.Post,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}/duplicate"),
            () => JsonContent.Create(new { }), cancellationToken)).ConfigureAwait(false);

        EstimateRoot? root = await response.Content.ReadOptionalJsonAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

        return root?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Sends an estimate via email through FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the estimate to send.</param>
    /// <param name="email">The <see cref="EstimateEmail"/> object containing email details (recipients, subject, body).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Estimate"/> object with its status changed to sent.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/estimates/{id}/send_email to send the estimate. The estimate status is
    /// automatically changed to "sent".
    /// </remarks>
    public async Task<Estimate> SendEmailAsync(string id, EstimateEmail email, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        EstimateEmailRoot emailRoot = new()
        {
            Estimate = new EstimateEmailWrapper { Email = email }
        };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.SendActionJsonAsync(
            HttpMethod.Post,
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}/{Uri.EscapeDataString(id)}/send_email"),
            emailRoot, cancellationToken)).ConfigureAwait(false);

        EstimateRoot? root = await response.Content.ReadOptionalJsonAsync<EstimateRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.Estimate ?? throw new InvalidOperationException("Failed to deserialize estimate response.");
    }

    /// <summary>
    /// Retrieves all estimates associated with a specific contact from FreeAgent.
    /// </summary>
    /// <param name="contactUri">The URI of the contact to filter estimates by.</param>
    /// <param name="updatedSince">Optional filter to retrieve only estimates updated after this timestamp.</param>
    /// <param name="nestedEstimateItems">If true, includes estimate line items in the response.</param>
    /// <param name="fromDate">Optional start date for filtering estimates.</param>
    /// <param name="toDate">Optional end date for filtering estimates.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Estimate"/> objects associated with the specified contact.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/estimates?contact={contactUri}, handles pagination automatically, and caches
    /// the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Estimate>> GetAllByContactAsync(
        Uri contactUri,
        DateTimeOffset? updatedSince = null,
        bool nestedEstimateItems = false,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        List<string> queryParams = [$"contact={QueryValue.AbsoluteUri(contactUri)}"];

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (nestedEstimateItems)
        {
            queryParams.Add("nested_estimate_items=true");
        }

        if (fromDate.HasValue)
        {
            queryParams.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate.HasValue)
        {
            queryParams.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        string queryString = string.Join("&", queryParams);
        string cacheKey = $"{EstimatesEndPoint}?{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Estimate>? results))
        {
            List<EstimatesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<EstimatesRoot>(
                new Uri(freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}?{queryString}"), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Estimates ?? Enumerable.Empty<Estimate>())];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all estimates associated with a specific project from FreeAgent.
    /// </summary>
    /// <param name="projectUri">The URI of the project to filter estimates by.</param>
    /// <param name="updatedSince">Optional filter to retrieve only estimates updated after this timestamp.</param>
    /// <param name="nestedEstimateItems">If true, includes estimate line items in the response.</param>
    /// <param name="fromDate">Optional start date for filtering estimates.</param>
    /// <param name="toDate">Optional end date for filtering estimates.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Estimate"/> objects associated with the specified project.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/estimates?project={projectUri}, handles pagination automatically, and caches
    /// the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Estimate>> GetAllByProjectAsync(
        Uri projectUri,
        DateTimeOffset? updatedSince = null,
        bool nestedEstimateItems = false,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        List<string> queryParams = [$"project={QueryValue.AbsoluteUri(projectUri)}"];

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (nestedEstimateItems)
        {
            queryParams.Add("nested_estimate_items=true");
        }

        if (fromDate.HasValue)
        {
            queryParams.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate.HasValue)
        {
            queryParams.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        string queryString = string.Join("&", queryParams);
        string cacheKey = $"{EstimatesEndPoint}?{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Estimate>? results))
        {
            List<EstimatesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<EstimatesRoot>(
                new Uri(freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}?{queryString}"), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Estimates ?? Enumerable.Empty<Estimate>())];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all estimates associated with a specific invoice from FreeAgent.
    /// </summary>
    /// <param name="invoiceUri">The URI of the invoice to filter estimates by.</param>
    /// <param name="updatedSince">Optional filter to retrieve only estimates updated after this timestamp.</param>
    /// <param name="nestedEstimateItems">If true, includes estimate line items in the response.</param>
    /// <param name="fromDate">Optional start date for filtering estimates.</param>
    /// <param name="toDate">Optional end date for filtering estimates.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Estimate"/> objects associated with the specified invoice.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/estimates?invoice={invoiceUri}, handles pagination automatically, and caches
    /// the result for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Estimate>> GetAllByInvoiceAsync(
        Uri invoiceUri,
        DateTimeOffset? updatedSince = null,
        bool nestedEstimateItems = false,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        List<string> queryParams = [$"invoice={QueryValue.AbsoluteUri(invoiceUri)}"];

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (nestedEstimateItems)
        {
            queryParams.Add("nested_estimate_items=true");
        }

        if (fromDate.HasValue)
        {
            queryParams.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate.HasValue)
        {
            queryParams.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        string queryString = string.Join("&", queryParams);
        string cacheKey = $"{EstimatesEndPoint}?{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Estimate>? results))
        {
            List<EstimatesRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<EstimatesRoot>(
                new Uri(freeAgentClient.ApiBaseUrl, $"{EstimatesEndPoint}?{queryString}"), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Estimates ?? Enumerable.Empty<Estimate>())];
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Calculates projected monthly revenue based on approved and draft estimates.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a dictionary
    /// mapping months to lists of revenue items (contact, project, and price) expected in that month.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// The month comes from the description of each estimate item, such as "January 2024", "Jan 2024" or "Sept 2024". Items
    /// without a month, and estimates without an active project, are left out.
    /// </para>
    /// <para>
    /// The price is the quantity times the price, less the discount of the estimate. Items with a negative price reduce the
    /// revenue. The amounts are not converted: <see cref="Project.Currency"/> of each returned project is the currency of
    /// the estimate, so do not add amounts whose currencies differ.
    /// </para>
    /// <para>
    /// Results are cached for 5 minutes. If a request fails, the method throws and caches nothing, so a result is never
    /// missing estimates without a sign.
    /// </para>
    /// </remarks>
    public async Task<Dictionary<DateTime, List<(Contact contact, Project project, decimal price)>>> GetProjectedMonthlyRevenue(CancellationToken cancellationToken = default)
    {
        string cacheKey = "GetProjectedMonthlyRevenue";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Dictionary<DateTime, List<(Contact contact, Project project, decimal price)>>? results))
        {
            Task<IEnumerable<Contact>> contactsTask = this.freeAgentClient.Contacts.GetAllWithActiveProjectsAsync(cancellationToken);
            Task<IEnumerable<Project>> projectsTask = this.freeAgentClient.Projects.GetAllActiveAsync(cancellationToken);
            Task<IEnumerable<Estimate>> approvedEstimatesTask = this.GetAllByStatusAsync("approved", nestedEstimateItems: true, cancellationToken: cancellationToken);
            Task<IEnumerable<Estimate>> draftEstimatesTask = this.GetAllByStatusAsync("draft", nestedEstimateItems: true, cancellationToken: cancellationToken);

            await Task.WhenAll(contactsTask, projectsTask, approvedEstimatesTask, draftEstimatesTask).ConfigureAwait(false);

            List<Contact> contacts = [.. await contactsTask.ConfigureAwait(false)];
            List<Project> projects = [.. await projectsTask.ConfigureAwait(false)];
            IEnumerable<Estimate> estimates = [.. await approvedEstimatesTask.ConfigureAwait(false), .. await draftEstimatesTask.ConfigureAwait(false)];

            results = [];

            foreach (Estimate estimate in estimates)
            {
                Project? project = projects.FirstOrDefault(x => x.Url is not null && x.Url == estimate.Project);

                if (project is null)
                {
                    continue;
                }

                Contact? contact = contacts.FirstOrDefault(x => x.Url == estimate.Contact);
                project = project with
                {
                    ContactEntry = contact,
                    Currency = estimate.Currency ?? project.Currency,
                    IsEstimate = string.Equals(estimate.Status, "Draft", StringComparison.OrdinalIgnoreCase),
                };

                decimal discount = 1m - ((estimate.DiscountPercent ?? 0m) / 100m);

                foreach (EstimateItem item in estimate.EstimateItems)
                {
                    decimal price = (item.Price ?? 0m) * (item.Quantity ?? 0m) * discount;

                    if (price == 0m || GetMonth(item.Description) is not DateTime month)
                    {
                        continue;
                    }

                    if (!results.TryGetValue(month, out List<(Contact contact, Project project, decimal price)>? entries))
                    {
                        results[month] = entries = [];
                    }

                    entries.Add((contact!, project, price));
                }
            }

            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        // A copy, so that a caller that changes it does not change what is cached.
        return results?.ToDictionary(x => x.Key, x => x.Value.ToList()) ?? [];
    }

    private static DateTime? GetMonth(string? description)
    {
        Match match = MonthYearRegex().Match(description ?? string.Empty);

        // The first three letters identify the month in every form that the expression accepts, "Sept" included.
        return match.Success
            ? DateTime.ParseExact($"{match.Groups["month"].Value[..3]} {match.Groups["year"].Value}", "MMM yyyy", CultureInfo.InvariantCulture)
            : null;
    }

    [GeneratedRegex(@"\b(?<month>Jan(uary)?|Feb(ruary)?|Mar(ch)?|Apr(il)?|May|Jun(e)?|Jul(y)?|Aug(ust)?|Sep(t(ember)?)?|Oct(ober)?|Nov(ember)?|Dec(ember)?)\s+(?<year>[1-9]\d{3})\b", RegexOptions.CultureInvariant)]
    private static partial Regex MonthYearRegex();
}

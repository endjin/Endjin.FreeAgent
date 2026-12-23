// <copyright file="SalesTaxPeriods.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing sales tax periods via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides full CRUD access to FreeAgent sales tax periods, which define
/// the tax configuration for a company over specific time periods. Sales tax periods track
/// tax names, registration status, tax rates, and whether tax can be reclaimed.
/// </para>
/// <para>
/// Multiple periods can exist with different effective dates to handle changes in tax status
/// over time (e.g., registering for VAT, changing tax rates). Periods cannot have overlapping
/// effective dates.
/// </para>
/// <para>
/// Available for US and Universal companies only. Locked periods (those with associated
/// transactions) cannot be deleted.
/// </para>
/// <para>
/// Minimum Access Level: Estimates and Invoices (read), Full Access (create/update/delete).
/// </para>
/// </remarks>
/// <seealso cref="SalesTaxPeriod"/>
public class SalesTaxPeriods
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="SalesTaxPeriods"/> class. Its writes expire data cached in the
    /// client's own cache.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is null.</exception>
    public SalesTaxPeriods(FreeAgentClient client)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<SalesTaxPeriods>();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SalesTaxPeriods"/> class whose writes expire data
    /// cached in the given cache. Use this when the classes whose data these writes change were created
    /// with a cache other than the client's own.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The cache used by the resource classes whose data these writes change.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public SalesTaxPeriods(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<SalesTaxPeriods>(cache);
    }

    /// <summary>
    /// Retrieves all sales tax periods from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// all <see cref="SalesTaxPeriod"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/sales_tax_periods. Returns all sales tax periods for the company,
    /// ordered by effective date. Available for US and Universal companies only.
    /// </remarks>
    public async Task<IEnumerable<SalesTaxPeriod>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        List<SalesTaxPeriodsRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<SalesTaxPeriodsRoot>(
            new Uri(this.client.ApiBaseUrl, "/v2/sales_tax_periods"),
            cancellationToken).ConfigureAwait(false);

        return [.. pages.SelectMany(page => page.SalesTaxPeriods ?? [])];
    }

    /// <summary>
    /// Retrieves a specific sales tax period by its ID.
    /// </summary>
    /// <param name="id">The ID of the sales tax period to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="SalesTaxPeriod"/> object.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/sales_tax_periods/:id. Available for US and Universal companies only.
    /// </remarks>
    public async Task<SalesTaxPeriod> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Sales tax period ID cannot be null or whitespace.", nameof(id));
        }

        using HttpResponseMessage response = await this.client.GetAsync(
            new Uri(this.client.ApiBaseUrl, $"/v2/sales_tax_periods/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

        SalesTaxPeriodRoot? root = await response.Content.ReadFromJsonAsync<SalesTaxPeriodRoot>(
            SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.SalesTaxPeriod ?? throw new InvalidOperationException("Response did not contain a sales tax period.");
    }

    /// <summary>
    /// Creates a new sales tax period.
    /// </summary>
    /// <param name="period">The sales tax period to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the created
    /// <see cref="SalesTaxPeriod"/> object.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="period"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when required fields are missing.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// <para>
    /// This method calls POST /v2/sales_tax_periods. Available for US and Universal companies only.
    /// Requires Full Access permission level.
    /// </para>
    /// <para>
    /// Required fields: SalesTaxName, SalesTaxRegistrationStatus, SalesTaxRate1, SalesTaxIsValueAdded, EffectiveDate.
    /// The effective date cannot overlap with existing periods.
    /// </para>
    /// </remarks>
    public async Task<SalesTaxPeriod> CreateAsync(SalesTaxPeriod period, CancellationToken cancellationToken = default)
    {
        if (period == null)
        {
            throw new ArgumentNullException(nameof(period));
        }

        // Validate required fields
        if (string.IsNullOrWhiteSpace(period.SalesTaxName))
        {
            throw new ArgumentException("SalesTaxName is required when creating a sales tax period.", nameof(period));
        }

        if (period.SalesTaxRegistrationStatus == null)
        {
            throw new ArgumentException("SalesTaxRegistrationStatus is required when creating a sales tax period.", nameof(period));
        }

        if (period.SalesTaxRate1 == null)
        {
            throw new ArgumentException("SalesTaxRate1 is required when creating a sales tax period.", nameof(period));
        }

        if (period.SalesTaxIsValueAdded == null)
        {
            throw new ArgumentException("SalesTaxIsValueAdded is required when creating a sales tax period.", nameof(period));
        }

        if (period.EffectiveDate == null)
        {
            throw new ArgumentException("EffectiveDate is required when creating a sales tax period.", nameof(period));
        }

        SalesTaxPeriodRoot payload = new()
        {
            SalesTaxPeriod = period,
        };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PostJsonAsync(
            new Uri(this.client.ApiBaseUrl, "/v2/sales_tax_periods"),
            payload,
            cancellationToken)).ConfigureAwait(false);

        SalesTaxPeriodRoot? root = await response.Content.ReadFromJsonAsync<SalesTaxPeriodRoot>(
            SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.SalesTaxPeriod ?? throw new InvalidOperationException("Response did not contain a sales tax period.");
    }

    /// <summary>
    /// Updates an existing sales tax period.
    /// </summary>
    /// <param name="id">The ID of the sales tax period to update.</param>
    /// <param name="period">The updated sales tax period data.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the updated
    /// <see cref="SalesTaxPeriod"/> object.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="period"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// <para>
    /// This method calls PUT /v2/sales_tax_periods/:id. Available for US and Universal companies only.
    /// Requires Full Access permission level.
    /// </para>
    /// <para>
    /// Locked periods (those with associated transactions) may have restrictions on what can be updated.
    /// The effective date cannot be changed to overlap with other existing periods.
    /// </para>
    /// To change some values of a fetched sales tax period, or to clear a value, use
    /// <see cref="UpdateAsync(string, SalesTaxPeriod, SalesTaxPeriod, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<SalesTaxPeriod> UpdateAsync(string id, SalesTaxPeriod period, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Sales tax period ID cannot be null or whitespace.", nameof(id));
        }

        if (period == null)
        {
            throw new ArgumentNullException(nameof(period));
        }

        SalesTaxPeriodRoot payload = new()
        {
            SalesTaxPeriod = period,
        };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(
            new Uri(this.client.ApiBaseUrl, $"/v2/sales_tax_periods/{Uri.EscapeDataString(id)}"),
            payload,
            cancellationToken)).ConfigureAwait(false);

        SalesTaxPeriodRoot? root = await response.Content.ReadOptionalJsonAsync<SalesTaxPeriodRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.SalesTaxPeriod ?? throw new InvalidOperationException("Response did not contain a sales tax period.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a sales tax period.
    /// </summary>
    /// <param name="id">The unique identifier of the sales tax period.</param>
    /// <param name="original">The sales tax period as FreeAgent returned it.</param>
    /// <param name="updated">The same sales tax period with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated sales tax period. If nothing differs, no update is sent.</returns>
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
    public async Task<SalesTaxPeriod> UpdateAsync(string id, SalesTaxPeriod original, SalesTaxPeriod updated, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Sales tax period ID cannot be null or whitespace.", nameof(id));
        }

        if (ResourceChanges.Create("sales_tax_period", original, updated) is not JsonObject payload)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(
            new Uri(this.client.ApiBaseUrl, $"/v2/sales_tax_periods/{Uri.EscapeDataString(id)}"),
            payload,
            cancellationToken)).ConfigureAwait(false);

        SalesTaxPeriodRoot? root = await response.Content.ReadOptionalJsonAsync<SalesTaxPeriodRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return root?.SalesTaxPeriod ?? throw new InvalidOperationException("Response did not contain a sales tax period.");
    }

    /// <summary>
    /// Deletes a sales tax period.
    /// </summary>
    /// <param name="id">The ID of the sales tax period to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task"/> representing the asynchronous operation.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// <para>
    /// This method calls DELETE /v2/sales_tax_periods/:id. Available for US and Universal companies only.
    /// Requires Full Access permission level.
    /// </para>
    /// <para>
    /// Locked periods (those with associated transactions) cannot be deleted. Attempting to delete
    /// a locked period will result in an error from the API.
    /// </para>
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Sales tax period ID cannot be null or whitespace.", nameof(id));
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.DeleteAsync(
            new Uri(this.client.ApiBaseUrl, $"/v2/sales_tax_periods/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}

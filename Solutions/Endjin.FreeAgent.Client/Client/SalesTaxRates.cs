// <copyright file="SalesTaxRates.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for accessing sales tax rates via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not in the FreeAgent documentation.</b> /v2/sales_tax_rates is not a documented endpoint.
/// For the rates of EU countries, use <see cref="EcMossSalesTaxRates"/>.
/// The endpoint might not exist, so test it with your own account before you depend on it.
/// </para>
/// <para>
/// This service class provides read-only access to FreeAgent sales tax rates (e.g., VAT, GST),
/// which define the tax percentages applied to sales transactions. Sales tax rates are used
/// when creating invoices, credit notes, and estimates to calculate the correct tax amounts.
/// </para>
/// <para>
/// Results are cached for 24 hours as sales tax rates rarely change.
/// </para>
/// </remarks>
/// <seealso cref="SalesTaxRate"/>
/// <seealso cref="Invoice"/>
/// <seealso cref="CreditNote"/>
public class SalesTaxRates
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="SalesTaxRates"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing sales tax rate data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public SalesTaxRates(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<SalesTaxRates>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Retrieves all sales tax rates from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// all <see cref="SalesTaxRate"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/sales_tax_rates and caches the result for 24 hours, as sales
    /// tax rates rarely change during typical usage.
    /// </remarks>
    public async Task<IEnumerable<SalesTaxRate>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = "sales_tax_rates_all";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out IEnumerable<SalesTaxRate>? cached))
        {
            return cached!;
        }

        List<SalesTaxRatesRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<SalesTaxRatesRoot>(
            new Uri(this.client.ApiBaseUrl, "/v2/sales_tax_rates"),
            cancellationToken).ConfigureAwait(false);

        IEnumerable<SalesTaxRate> rates = [.. pages.SelectMany(page => page.SalesTaxRates ?? [])];

        this.cacheGeneration.Set(cacheKey, rates, generation, absoluteExpirationRelativeToNow: TimeSpan.FromHours(24));

        return rates;
    }
}

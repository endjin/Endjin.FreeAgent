// <copyright file="CashFlowReports.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for retrieving cash flow reports from the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent cash flow reports, which show monthly aggregated
/// incoming and outgoing cash flow over a specific period. The report provides a simple summary of
/// revenue and expenses broken down by month, with totals for the entire period.
/// </para>
/// <para>
/// Cash flow data is cached for 30 minutes to improve performance, as financial reports are
/// computation-intensive to generate and relatively stable for historical periods.
/// </para>
/// </remarks>
/// <seealso cref="CashFlow"/>
public class CashFlowReports
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="CashFlowReports"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing cash flow data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public CashFlowReports(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<CashFlowReports>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Retrieves a cash flow report for a specific date range from FreeAgent.
    /// </summary>
    /// <param name="fromDate">The start date of the reporting period.</param>
    /// <param name="toDate">The end date of the reporting period.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="CashFlow"/> object with monthly aggregated incoming and outgoing cash flow data.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/cashflow?from_date={fromDate}&amp;to_date={toDate} and caches the
    /// result for 30 minutes. The report provides monthly aggregated cash flow data during the specified period.
    /// </remarks>
    public async Task<CashFlow> GetAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken = default)
    {
        string url = $"/v2/cashflow?from_date={QueryValue.Date(fromDate)}&to_date={QueryValue.Date(toDate)}";
        string cacheKey = $"cash_flow_{QueryValue.Date(fromDate)}_{QueryValue.Date(toDate)}";
        
        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out CashFlow? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, url), cancellationToken).ConfigureAwait(false);
        
        CashFlowRoot? root = await response.Content.ReadFromJsonAsync<CashFlowRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);
        CashFlow? cashFlow = (root?.CashFlow) ?? throw new InvalidOperationException("Failed to retrieve cash flow report");

        this.cacheGeneration.Set(cacheKey, cashFlow, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(30));
        
        return cashFlow;
    }
}

// <copyright file="BalanceSheetReports.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for retrieving balance sheet reports from the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent balance sheet reports, which show the financial position
/// of the company at a specific point in time. The balance sheet displays assets, liabilities, and equity,
/// providing a snapshot of what the company owns and owes.
/// </para>
/// <para>
/// Balance sheet data is cached for 30 minutes to improve performance, as financial reports are relatively
/// stable for historical dates and computation-intensive to generate.
/// </para>
/// </remarks>
/// <seealso cref="BalanceSheet"/>
/// <seealso cref="BalanceSheetAccount"/>
public class BalanceSheetReports
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="BalanceSheetReports"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing balance sheet data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public BalanceSheetReports(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<BalanceSheetReports>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Retrieves a balance sheet report for a specific date or period from FreeAgent.
    /// </summary>
    /// <param name="asAtDate">
    /// When specified, returns values for the annual accounting period containing that date, up to the specified date.
    /// If null, returns current date values from the ongoing period start.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="BalanceSheet"/> object with assets, liabilities, and equity data.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/accounting/balance_sheet?as_at_date={date} and caches the result for 30 minutes.
    /// </para>
    /// <para>
    /// The balance sheet provides a complete view of the company's financial position at the specified date,
    /// including capital assets, current assets, current liabilities, and owners' equity.
    /// </para>
    /// <para>
    /// All monetary values are returned as integers rounded to the nearest whole number.
    /// </para>
    /// </remarks>
    public async Task<BalanceSheet> GetAsync(DateOnly? asAtDate = null, CancellationToken cancellationToken = default)
    {
        string url = "/v2/accounting/balance_sheet";
        if (asAtDate.HasValue)
        {
            url += $"?as_at_date={QueryValue.Date(asAtDate.Value)}";
        }

        string cacheKey = $"balance_sheet_{(asAtDate.HasValue ? QueryValue.Date(asAtDate.Value) : "current")}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out BalanceSheet? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, url), cancellationToken).ConfigureAwait(false);

        BalanceSheetRoot? root = await response.Content.ReadFromJsonAsync<BalanceSheetRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);
        BalanceSheet? balanceSheet = (root?.BalanceSheet) ?? throw new InvalidOperationException("Failed to retrieve balance sheet");

        this.cacheGeneration.Set(cacheKey, balanceSheet, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(30));

        return balanceSheet;
    }

    /// <summary>
    /// Retrieves the opening balances for the balance sheet from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="BalanceSheet"/> object with opening balance data.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/accounting/balance_sheet/opening_balances and caches the result for 30 minutes.
    /// </para>
    /// <para>
    /// Opening balances represent the starting financial position and lack the
    /// <c>accounting_period_start_date</c> and <c>as_at_date</c> fields that are present in regular balance sheets.
    /// </para>
    /// </remarks>
    public async Task<BalanceSheet> GetOpeningBalancesAsync(CancellationToken cancellationToken = default)
    {
        string url = "/v2/accounting/balance_sheet/opening_balances";
        string cacheKey = "balance_sheet_opening_balances";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out BalanceSheet? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, url), cancellationToken).ConfigureAwait(false);

        BalanceSheetRoot? root = await response.Content.ReadFromJsonAsync<BalanceSheetRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);
        BalanceSheet? balanceSheet = (root?.BalanceSheet) ?? throw new InvalidOperationException("Failed to retrieve opening balances");

        this.cacheGeneration.Set(cacheKey, balanceSheet, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(30));

        return balanceSheet;
    }
}

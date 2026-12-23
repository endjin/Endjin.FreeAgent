// <copyright file="FinalAccountsReports.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing Final Accounts reports via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent Final Accounts reports, which are statutory accounts
/// that UK limited companies must file with Companies House. Final Accounts summarize the company's
/// financial position at the end of the accounting period and must be filed within 9 months of the
/// period end date for private companies. This service allows retrieval of report data and marking
/// reports as filed with Companies House.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// </remarks>
/// <seealso cref="FinalAccountsReport"/>
/// <seealso cref="Company"/>
public class FinalAccountsReports
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="FinalAccountsReports"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing Final Accounts report data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public FinalAccountsReports(FreeAgentClient client, IMemoryCache cache)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(cache);

        this.client = client;
        this.cacheGeneration = this.client.GetCacheGeneration<FinalAccountsReports>(cache);
    }

    /// <summary>
    /// Retrieves all Final Accounts reports from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="FinalAccountsReport"/> objects for all accounting periods.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <remarks>
    /// This method calls GET /v2/final_accounts_reports and caches the result for 5 minutes.
    /// Returns include both filed and unfiled Final Accounts periods.
    /// </remarks>
    public async Task<IEnumerable<FinalAccountsReport>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = "final_accounts_reports_all";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out IEnumerable<FinalAccountsReport>? cached))
        {
            return cached!;
        }

        List<FinalAccountsReportsRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<FinalAccountsReportsRoot>(
            new Uri(this.client.ApiBaseUrl, "/v2/final_accounts_reports"),
            cancellationToken).ConfigureAwait(false);

        IEnumerable<FinalAccountsReport> reports = [.. pages.SelectMany(page => page.FinalAccountsReports ?? [])];

        this.cacheGeneration.Set(cacheKey, reports, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return reports;
    }

    /// <summary>
    /// Retrieves a specific Final Accounts report by its period end date from FreeAgent.
    /// </summary>
    /// <param name="periodEndsOn">The period end date of the Final Accounts report.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="FinalAccountsReport"/> object with all report details.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the report is not found or cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/final_accounts_reports/{period_ends_on} where period_ends_on is formatted as yyyy-MM-dd.
    /// The result is cached for 5 minutes.
    /// </remarks>
    public async Task<FinalAccountsReport> GetByPeriodEndDateAsync(DateOnly periodEndsOn, CancellationToken cancellationToken = default)
    {
        string periodEndsOnFormatted = QueryValue.Date(periodEndsOn);
        string cacheKey = $"final_accounts_report_{periodEndsOnFormatted}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out FinalAccountsReport? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, $"/v2/final_accounts_reports/{periodEndsOnFormatted}"), cancellationToken).ConfigureAwait(false);

        FinalAccountsReportRoot? root = await response.Content.ReadFromJsonAsync<FinalAccountsReportRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);
        FinalAccountsReport? report = (root?.FinalAccountsReport) ?? throw new InvalidOperationException($"Final Accounts report for period ending {periodEndsOnFormatted} not found");

        this.cacheGeneration.Set(cacheKey, report, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return report;
    }

    /// <summary>
    /// Marks a Final Accounts report as filed with Companies House.
    /// </summary>
    /// <param name="periodEndsOn">The period end date of the Final Accounts report to mark as filed.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="FinalAccountsReport"/> object reflecting the filed status.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/final_accounts_reports/{period_ends_on}/mark_as_filed where
    /// period_ends_on is formatted as yyyy-MM-dd. The filing_status is updated to "marked_as_filed"
    /// automatically.
    /// </remarks>
    public async Task<FinalAccountsReport> MarkAsFiledAsync(DateOnly periodEndsOn, CancellationToken cancellationToken = default)
    {
        string periodEndsOnFormatted = QueryValue.Date(periodEndsOn);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.client.ApiBaseUrl, $"/v2/final_accounts_reports/{periodEndsOnFormatted}/mark_as_filed"),
            null, cancellationToken)).ConfigureAwait(false);

        FinalAccountsReportRoot? root = await response.Content.ReadOptionalJsonAsync<FinalAccountsReportRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByPeriodEndDateAsync(periodEndsOn, cancellationToken).ConfigureAwait(false);
        }

        return root?.FinalAccountsReport ?? throw new InvalidOperationException("Failed to mark Final Accounts report as filed");
    }

    /// <summary>
    /// Marks a Final Accounts report as unfiled with Companies House.
    /// </summary>
    /// <param name="periodEndsOn">The period end date of the Final Accounts report to mark as unfiled.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="FinalAccountsReport"/> object reflecting the unfiled status.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/final_accounts_reports/{period_ends_on}/mark_as_unfiled where
    /// period_ends_on is formatted as yyyy-MM-dd. The filing_status is updated to "unfiled"
    /// automatically.
    /// </remarks>
    public async Task<FinalAccountsReport> MarkAsUnfiledAsync(DateOnly periodEndsOn, CancellationToken cancellationToken = default)
    {
        string periodEndsOnFormatted = QueryValue.Date(periodEndsOn);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.client.ApiBaseUrl, $"/v2/final_accounts_reports/{periodEndsOnFormatted}/mark_as_unfiled"),
            null, cancellationToken)).ConfigureAwait(false);

        FinalAccountsReportRoot? root = await response.Content.ReadOptionalJsonAsync<FinalAccountsReportRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetByPeriodEndDateAsync(periodEndsOn, cancellationToken).ConfigureAwait(false);
        }

        return root?.FinalAccountsReport ?? throw new InvalidOperationException("Failed to mark Final Accounts report as unfiled");
    }
}

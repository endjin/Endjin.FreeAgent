// <copyright file="Payroll.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for accessing UK RTI (Real Time Information) payroll data via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides read-only access to FreeAgent payroll data for UK companies. It retrieves
/// payroll periods, HMRC payments, and employee payslips for RTI reporting purposes.
/// </para>
/// <para>
/// The payroll API uses UK tax years (April to March). When specifying a year parameter, use the
/// tax year end (e.g., 2026 for the tax year April 2025 - March 2026).
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance.
/// Every write through this class, whether it succeeds or fails, invalidates everything cached by the
/// resource classes whose data writes can change, this one included.
/// </para>
/// <para>
/// Minimum Access Level: Tax and Limited Accounting. Only available for UK companies.
/// </para>
/// </remarks>
/// <seealso cref="PayrollPeriod"/>
/// <seealso cref="PayrollPayment"/>
/// <seealso cref="Payslip"/>
public class Payroll
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Payroll"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing payroll data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public Payroll(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<Payroll>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Retrieves all payroll periods and payments for a tax year.
    /// </summary>
    /// <param name="year">The tax year end (e.g., 2026 for April 2025 - March 2026).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a
    /// <see cref="PayrollYearRoot"/> with periods and payments for the tax year.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/payroll/:year and caches the result for 5 minutes.
    /// </remarks>
    public async Task<PayrollYearRoot> GetPayrollYearAsync(int year, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"payroll_year_{year}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out PayrollYearRoot? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(
            new Uri(this.client.ApiBaseUrl, $"/v2/payroll/{year}"), cancellationToken).ConfigureAwait(false);

        PayrollYearRoot? root = await response.Content.ReadFromJsonAsync<PayrollYearRoot>(
            SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        if (root == null)
        {
            throw new InvalidOperationException($"Failed to retrieve payroll data for year {year}");
        }

        this.cacheGeneration.Set(cacheKey, root, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return root;
    }

    /// <summary>
    /// Retrieves a specific payroll period including all payslips for that period.
    /// </summary>
    /// <param name="year">The tax year end (e.g., 2026 for April 2025 - March 2026).</param>
    /// <param name="period">The period number (0-11, where 0 is April and 11 is March).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="PayrollPeriod"/> with embedded payslips.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="period"/> is not between 0 and 11.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/payroll/:year/:period and caches the result for 5 minutes.
    /// </remarks>
    public async Task<PayrollPeriod> GetPayrollPeriodAsync(int year, int period, CancellationToken cancellationToken = default)
    {
        if (period < 0 || period > 11)
        {
            throw new ArgumentOutOfRangeException(nameof(period), "Period must be between 0 and 11.");
        }

        string cacheKey = $"payroll_period_{year}_{period}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (this.cacheGeneration.TryGet(cacheKey, out PayrollPeriod? cached))
        {
            return cached!;
        }

        using HttpResponseMessage response = await this.client.GetAsync(
            new Uri(this.client.ApiBaseUrl, $"/v2/payroll/{year}/{period}"), cancellationToken).ConfigureAwait(false);

        PayrollPeriodRoot? root = await response.Content.ReadFromJsonAsync<PayrollPeriodRoot>(
            SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        if (root?.Period == null)
        {
            throw new InvalidOperationException($"Failed to retrieve payroll period {period} for year {year}");
        }

        this.cacheGeneration.Set(cacheKey, root.Period, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));

        return root.Period;
    }

    /// <summary>
    /// Marks a payroll payment to HMRC as paid.
    /// </summary>
    /// <param name="year">The tax year end (e.g., 2026 for April 2025 - March 2026).</param>
    /// <param name="paymentDate">The payment due date in YYYY-MM-DD format.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="PayrollYearRoot"/> with the payment status changed to "marked_as_paid".
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="paymentDate"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/payroll/:year/payments/:payment_date/mark_as_paid.
    /// </remarks>
    public async Task<PayrollYearRoot> MarkPaymentAsPaidAsync(int year, string paymentDate, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentDate);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.client.ApiBaseUrl, $"/v2/payroll/{year}/payments/{Uri.EscapeDataString(paymentDate)}/mark_as_paid"),
            null, cancellationToken)).ConfigureAwait(false);

        PayrollYearRoot? root = await response.Content.ReadOptionalJsonAsync<PayrollYearRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetPayrollYearAsync(year, cancellationToken).ConfigureAwait(false);
        }

        if (root == null)
        {
            throw new InvalidOperationException($"Failed to mark payment as paid for {paymentDate}");
        }

        return root;
    }

    /// <summary>
    /// Marks a payroll payment to HMRC as unpaid.
    /// </summary>
    /// <param name="year">The tax year end (e.g., 2026 for April 2025 - March 2026).</param>
    /// <param name="paymentDate">The payment due date in YYYY-MM-DD format.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="PayrollYearRoot"/> with the payment status changed to "unpaid".
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="paymentDate"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API request fails.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls GET /v2/payroll/:year/payments/:payment_date/mark_as_unpaid.
    /// </remarks>
    public async Task<PayrollYearRoot> MarkPaymentAsUnpaidAsync(int year, string paymentDate, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentDate);

        // Note: The FreeAgent API documentation specifies GET for this endpoint
        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.SendActionAsync(
            HttpMethod.Get,
            new Uri(this.client.ApiBaseUrl, $"/v2/payroll/{year}/payments/{Uri.EscapeDataString(paymentDate)}/mark_as_unpaid"), contentFactory: null, cancellationToken)).ConfigureAwait(false);

        PayrollYearRoot? root = await response.Content.ReadOptionalJsonAsync<PayrollYearRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetPayrollYearAsync(year, cancellationToken).ConfigureAwait(false);
        }

        if (root == null)
        {
            throw new InvalidOperationException($"Failed to mark payment as unpaid for {paymentDate}");
        }

        return root;
    }
}

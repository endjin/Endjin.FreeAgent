// <copyright file="IncomeTaxReturns.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for the income tax returns of a user, including those under Making Tax Digital (MTD).
/// </summary>
/// <remarks>
/// <para>
/// For the details of a tax year under Self Assessment, use <see cref="SelfAssessmentReturns"/>. The marking methods change only
/// the records in FreeAgent and send nothing to HMRC. Results are not cached.
/// </para>
/// <para>
/// API endpoint: /v2/users/:user_id/income_tax. Minimum access level: Tax, Accounting &amp; Users. UK companies only.
/// </para>
/// </remarks>
public class IncomeTaxReturns
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="IncomeTaxReturns"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent client that sends the requests.</param>
    /// <param name="cache">The cache of the resource classes whose data the writes of this class can change.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public IncomeTaxReturns(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<IncomeTaxReturns>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Gets a summary of every income tax return of a user, under Self Assessment or Making Tax Digital.
    /// </summary>
    /// <param name="userId">The identifier of the user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The returns, oldest first.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IEnumerable<IncomeTaxReturn>> GetAllAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        List<IncomeTaxReturnsRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<IncomeTaxReturnsRoot>(new Uri(this.client.ApiBaseUrl, $"v2/users/{Uri.EscapeDataString(userId)}/income_tax"), cancellationToken).ConfigureAwait(false);

        return [.. pages.SelectMany(page => page.IncomeTaxReturns ?? [])];
    }

    /// <summary>
    /// Gets the returns of a user for the tax years under Making Tax Digital.
    /// </summary>
    /// <param name="userId">The identifier of the user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The returns, oldest first.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IEnumerable<IncomeTaxReturn>> GetAllMtdAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        List<IncomeTaxReturnsRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<IncomeTaxReturnsRoot>(new Uri(this.client.ApiBaseUrl, $"v2/users/{Uri.EscapeDataString(userId)}/income_tax/mtd"), cancellationToken).ConfigureAwait(false);

        return [.. pages.SelectMany(page => page.IncomeTaxReturns ?? [])];
    }

    /// <summary>
    /// Gets the details of one return under Making Tax Digital.
    /// </summary>
    /// <param name="userId">The identifier of the user.</param>
    /// <param name="periodEndsOn">The last day of the tax year, such as 5 April 2027.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The return.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IncomeTaxReturn> GetMtdByPeriodEndAsync(string userId, DateOnly periodEndsOn, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, MtdReturn(userId, periodEndsOn)), cancellationToken).ConfigureAwait(false);
        IncomeTaxReturnRoot? root = await response.Content.ReadFromJsonAsync<IncomeTaxReturnRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.IncomeTaxReturn ?? throw new InvalidOperationException("The response does not contain an income tax return.");
    }

    /// <summary>
    /// Records that a payment has been made.
    /// </summary>
    /// <param name="userId">The identifier of the user.</param>
    /// <param name="periodEndsOn">The last day of the tax year, such as 5 April 2027.</param>
    /// <param name="paymentDate">The date when the payment is due.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated return.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IncomeTaxReturn> MarkMtdPaymentAsPaidAsync(string userId, DateOnly periodEndsOn, DateOnly paymentDate, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.client.ApiBaseUrl, $"{MtdReturn(userId, periodEndsOn)}/payments/{QueryValue.Date(paymentDate)}/mark_as_paid"),
            null,
            cancellationToken)).ConfigureAwait(false);

        IncomeTaxReturnRoot? root = await response.Content.ReadOptionalJsonAsync<IncomeTaxReturnRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetMtdByPeriodEndAsync(userId, periodEndsOn, cancellationToken).ConfigureAwait(false);
        }

        return root.IncomeTaxReturn ?? throw new InvalidOperationException("The response does not contain an income tax return.");
    }

    /// <summary>
    /// Records that a payment has not been made.
    /// </summary>
    /// <param name="userId">The identifier of the user.</param>
    /// <param name="periodEndsOn">The last day of the tax year, such as 5 April 2027.</param>
    /// <param name="paymentDate">The date when the payment is due.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated return.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IncomeTaxReturn> MarkMtdPaymentAsUnpaidAsync(string userId, DateOnly periodEndsOn, DateOnly paymentDate, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.client.ApiBaseUrl, $"{MtdReturn(userId, periodEndsOn)}/payments/{QueryValue.Date(paymentDate)}/mark_as_unpaid"),
            null,
            cancellationToken)).ConfigureAwait(false);

        IncomeTaxReturnRoot? root = await response.Content.ReadOptionalJsonAsync<IncomeTaxReturnRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetMtdByPeriodEndAsync(userId, periodEndsOn, cancellationToken).ConfigureAwait(false);
        }

        return root.IncomeTaxReturn ?? throw new InvalidOperationException("The response does not contain an income tax return.");
    }

    /// <summary>
    /// Records that quarterly updates were filed outside FreeAgent.
    /// </summary>
    /// <param name="userId">The identifier of the user.</param>
    /// <param name="periodEndsOn">The last day of the tax year, such as 5 April 2027.</param>
    /// <param name="updateToDate">The last day of the last quarterly update to mark. Every unfiled update up to this one is marked.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated return.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IncomeTaxReturn> MarkMtdUpdatesAsFiledAsync(string userId, DateOnly periodEndsOn, DateOnly updateToDate, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.client.ApiBaseUrl, $"{MtdReturn(userId, periodEndsOn)}/submissions/update/{QueryValue.Date(updateToDate)}/mark_as_filed"),
            null,
            cancellationToken)).ConfigureAwait(false);

        IncomeTaxReturnRoot? root = await response.Content.ReadOptionalJsonAsync<IncomeTaxReturnRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetMtdByPeriodEndAsync(userId, periodEndsOn, cancellationToken).ConfigureAwait(false);
        }

        return root.IncomeTaxReturn ?? throw new InvalidOperationException("The response does not contain an income tax return.");
    }

    /// <summary>
    /// Reverses <see cref="MarkMtdUpdatesAsFiledAsync"/>.
    /// </summary>
    /// <param name="userId">The identifier of the user.</param>
    /// <param name="periodEndsOn">The last day of the tax year, such as 5 April 2027.</param>
    /// <param name="updateFromDate">The last day of the first quarterly update to mark. Every later update that was marked by hand is also marked as unfiled.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated return.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IncomeTaxReturn> MarkMtdUpdatesAsUnfiledAsync(string userId, DateOnly periodEndsOn, DateOnly updateFromDate, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.SendActionAsync(
            HttpMethod.Put,
            new Uri(this.client.ApiBaseUrl, $"{MtdReturn(userId, periodEndsOn)}/submissions/update/{QueryValue.Date(updateFromDate)}/mark_as_unfiled"),
            null,
            cancellationToken)).ConfigureAwait(false);

        IncomeTaxReturnRoot? root = await response.Content.ReadOptionalJsonAsync<IncomeTaxReturnRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetMtdByPeriodEndAsync(userId, periodEndsOn, cancellationToken).ConfigureAwait(false);
        }

        return root.IncomeTaxReturn ?? throw new InvalidOperationException("The response does not contain an income tax return.");
    }

    private static string MtdReturn(string userId, DateOnly periodEndsOn) =>
        $"v2/users/{Uri.EscapeDataString(userId)}/income_tax/mtd/{QueryValue.Date(periodEndsOn)}";
}

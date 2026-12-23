// <copyright file="AccountancyPractices.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for the Accountancy Practice API, which only account managers of a practice can use.
/// </summary>
/// <remarks>
/// <para>
/// To use the rest of the API for one client of the practice, use <see cref="FreeAgentClient.ForClientCompany"/>. Results are
/// not cached.
/// </para>
/// <para>
/// API endpoints: /v2/practice, /v2/clients and /v2/account_managers.
/// </para>
/// </remarks>
public class AccountancyPractices
{
    private readonly FreeAgentClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountancyPractices"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent client that sends the requests.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is null.</exception>
    public AccountancyPractices(FreeAgentClient client)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <summary>
    /// Gets the practice of the account manager.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The practice.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<AccountancyPractice> GetPracticeAsync(CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, "v2/practice"), cancellationToken).ConfigureAwait(false);
        AccountancyPractice? root = await response.Content.ReadFromJsonAsync<AccountancyPractice>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root ?? throw new InvalidOperationException("The response does not contain a practice.");
    }

    /// <summary>
    /// Gets the clients that the account manager can access.
    /// </summary>
    /// <param name="view">The clients to get: <c>all</c> (the default), <c>active</c>, <c>inactive</c>, <c>closed</c>, <c>practice</c>, <c>linked</c>, <c>copilot</c> or <c>demo</c>.</param>
    /// <param name="sort">The sort order: <c>created_at</c> (the default) or <c>updated_at</c>. Start it with a hyphen for descending order.</param>
    /// <param name="fromDate">The start of the date range.</param>
    /// <param name="toDate">The end of the date range.</param>
    /// <param name="updatedSince">The time after which the clients were updated.</param>
    /// <param name="minimalData"><see langword="true"/> to get only the identifier, name and subdomain of each client, with 500 clients per request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The clients.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IEnumerable<PracticeClient>> GetClientsAsync(string? view = null, string? sort = null, DateOnly? fromDate = null, DateOnly? toDate = null, DateTimeOffset? updatedSince = null, bool minimalData = false, CancellationToken cancellationToken = default)
    {
        List<string> query = [];

        if (!string.IsNullOrWhiteSpace(view))
        {
            query.Add($"view={Uri.EscapeDataString(view)}");
        }

        if (!string.IsNullOrWhiteSpace(sort))
        {
            query.Add($"sort={Uri.EscapeDataString(sort)}");
        }

        if (fromDate is not null)
        {
            query.Add($"from_date={QueryValue.Date(fromDate.Value)}");
        }

        if (toDate is not null)
        {
            query.Add($"to_date={QueryValue.Date(toDate.Value)}");
        }

        if (updatedSince is not null)
        {
            query.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        if (minimalData)
        {
            // FreeAgent allows this page size only with minimal data.
            query.Add("minimal_data=true&per_page=500");
        }

        string url = query.Count == 0 ? "v2/clients" : $"v2/clients?{string.Join('&', query)}";
        List<PracticeClientsRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<PracticeClientsRoot>(new Uri(this.client.ApiBaseUrl, url), cancellationToken).ConfigureAwait(false);

        return [.. pages.SelectMany(page => page.Clients ?? [])];
    }

    /// <summary>
    /// Gets the account managers of the practice.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The account managers.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IEnumerable<AccountManager>> GetAccountManagersAsync(CancellationToken cancellationToken = default)
    {
        List<AccountManagersRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<AccountManagersRoot>(new Uri(this.client.ApiBaseUrl, "v2/account_managers"), cancellationToken).ConfigureAwait(false);

        return [.. pages.SelectMany(page => page.AccountManagers ?? [])];
    }

    /// <summary>
    /// Gets an account manager.
    /// </summary>
    /// <param name="id">The identifier of the account manager.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The account manager.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<AccountManager> GetAccountManagerByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, $"v2/account_managers/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);
        AccountManagerRoot? root = await response.Content.ReadFromJsonAsync<AccountManagerRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.AccountManager ?? throw new InvalidOperationException("The response does not contain an account manager.");
    }

    /// <summary>
    /// Gets the account manager who authorized this client.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The account manager.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<AccountManager> GetCurrentAccountManagerAsync(CancellationToken cancellationToken = default)
    {
        return await this.GetAccountManagerByIdAsync("me", cancellationToken).ConfigureAwait(false);
    }
}

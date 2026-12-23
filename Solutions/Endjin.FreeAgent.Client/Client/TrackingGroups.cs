// <copyright file="TrackingGroups.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for tracking groups, whose labels can be applied to bank transaction explanations and expenses.
/// </summary>
/// <remarks>
/// <para>
/// Results are not cached. To set labels, use <see cref="BankTransactionExplanation.TrackingGroupLabels"/> or
/// <see cref="Expense.TrackingGroupLabels"/>.
/// </para>
/// <para>
/// API endpoint: /v2/tracking_groups. Minimum access level: My Money.
/// </para>
/// </remarks>
public class TrackingGroups
{
    private const string EndPoint = "v2/tracking_groups";

    private readonly FreeAgentClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrackingGroups"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent client that sends the requests.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is null.</exception>
    public TrackingGroups(FreeAgentClient client)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <summary>
    /// Gets all tracking groups.
    /// </summary>
    /// <param name="includeHidden"><see langword="true"/> to include hidden groups and labels.</param>
    /// <param name="orderBy">The sort order: <c>name</c> (the default), <c>status</c> or <c>labels_count</c>.</param>
    /// <param name="reverse"><see langword="true"/> to sort in descending order.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The tracking groups.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<IEnumerable<TrackingGroup>> GetAllAsync(bool includeHidden = false, string? orderBy = null, bool reverse = false, CancellationToken cancellationToken = default)
    {
        List<string> query = [];

        if (includeHidden)
        {
            query.Add("include_hidden=true");
        }

        if (!string.IsNullOrWhiteSpace(orderBy))
        {
            query.Add($"order_by={Uri.EscapeDataString(orderBy)}");
        }

        if (reverse)
        {
            query.Add("reverse=true");
        }

        string url = query.Count == 0 ? EndPoint : $"{EndPoint}?{string.Join('&', query)}";
        List<TrackingGroupsRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<TrackingGroupsRoot>(new Uri(this.client.ApiBaseUrl, url), cancellationToken).ConfigureAwait(false);

        return [.. pages.SelectMany(page => page.TrackingGroups ?? [])];
    }

    /// <summary>
    /// Gets a tracking group with all its labels, including the hidden ones.
    /// </summary>
    /// <param name="id">The identifier of the tracking group.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The tracking group.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<TrackingGroup> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, $"{EndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);
        TrackingGroupRoot? root = await response.Content.ReadFromJsonAsync<TrackingGroupRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.TrackingGroup ?? throw new InvalidOperationException("The response does not contain a tracking group.");
    }
}

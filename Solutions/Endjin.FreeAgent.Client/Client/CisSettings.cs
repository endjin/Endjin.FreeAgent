// <copyright file="CisSettings.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for the Construction Industry Scheme (CIS) registrations of a company.
/// </summary>
/// <remarks>
/// <para>
/// A company can be registered as a contractor, as a subcontractor, as both or as neither. Results are not cached.
/// </para>
/// <para>
/// API endpoint: /v2/cis_settings. Minimum access level: Full Access. UK limited companies and sole traders only.
/// </para>
/// </remarks>
public class CisSettings
{
    private const string EndPoint = "v2/cis_settings";

    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="CisSettings"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent client that sends the requests.</param>
    /// <param name="cache">The cache of the resource classes whose data the writes of this class can change.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public CisSettings(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<CisSettings>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Gets the CIS settings.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<Domain.CisSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await this.client.GetAsync(new Uri(this.client.ApiBaseUrl, EndPoint), cancellationToken).ConfigureAwait(false);
        CisSettingsRoot? root = await response.Content.ReadFromJsonAsync<CisSettingsRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return root?.CisSettings ?? throw new InvalidOperationException("The response does not contain CIS settings.");
    }

    /// <summary>
    /// Registers the company or changes its registrations.
    /// </summary>
    /// <param name="settings">The settings to change. FreeAgent does not change a section that is <see langword="null"/>: to remove one, use a <c>Remove</c> method.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new settings.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="settings"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<Domain.CisSettings> UpdateAsync(Domain.CisSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return await this.PutAsync(new CisSettingsRoot { CisSettings = settings }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deregisters the company as a contractor.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new settings.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<Domain.CisSettings> RemoveContractorDetailsAsync(CancellationToken cancellationToken = default)
    {
        return await this.PutAsync(Remove("contractor_details"), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deregisters the company as a subcontractor.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new settings.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<Domain.CisSettings> RemoveSubcontractorDetailsAsync(CancellationToken cancellationToken = default)
    {
        return await this.PutAsync(Remove("subcontractor_details"), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes the recorded deductions from before the company used FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new settings.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when FreeAgent returns an error.</exception>
    public async Task<Domain.CisSettings> RemovePriorDeductionsAsync(CancellationToken cancellationToken = default)
    {
        return await this.PutAsync(new JsonObject { ["cis_settings"] = new JsonObject { ["subcontractor_details"] = new JsonObject { ["prior_deductions"] = null } } }, cancellationToken).ConfigureAwait(false);
    }

    // FreeAgent removes a section only if its key is present with a null value.
    private static JsonObject Remove(string section) => new() { ["cis_settings"] = new JsonObject { [section] = null } };

    private async Task<Domain.CisSettings> PutAsync<TBody>(TBody body, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PutJsonAsync(new Uri(this.client.ApiBaseUrl, EndPoint), body, cancellationToken)).ConfigureAwait(false);

        CisSettingsRoot? root = await response.Content.ReadOptionalJsonAsync<CisSettingsRoot>(cancellationToken).ConfigureAwait(false);

        if (root is null)
        {
            return await this.GetAsync(cancellationToken).ConfigureAwait(false);
        }

        return root.CisSettings ?? throw new InvalidOperationException("The response does not contain CIS settings.");
    }
}

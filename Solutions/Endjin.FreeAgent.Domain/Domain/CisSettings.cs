// <copyright file="CisSettings.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the Construction Industry Scheme (CIS) registrations of a company.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/cis_settings">the FreeAgent API documentation</see>.
/// </remarks>
public record CisSettings
{
    /// <summary>
    /// Gets the registration as a contractor. <see langword="null"/> if the company is not registered as a contractor.
    /// </summary>
    [JsonPropertyName("contractor_details")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CisContractorDetails? ContractorDetails { get; init; }

    /// <summary>
    /// Gets the registration as a subcontractor. <see langword="null"/> if the company is not registered as a subcontractor.
    /// </summary>
    [JsonPropertyName("subcontractor_details")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CisSubcontractorDetails? SubcontractorDetails { get; init; }
}

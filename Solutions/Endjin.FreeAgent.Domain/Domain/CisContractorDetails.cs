// <copyright file="CisContractorDetails.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the registration of a company as a contractor in the Construction Industry Scheme.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/cis_settings">the FreeAgent API documentation</see>.
/// </remarks>
public record CisContractorDetails
{
    /// <summary>
    /// Gets the date when the company started reporting as a contractor. Required to register. It cannot be before 6 April 2016.
    /// </summary>
    [JsonPropertyName("reporting_starts_on")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? ReportingStartsOn { get; init; }

    /// <summary>
    /// Gets how often the company pays HMRC: <c>Monthly</c> or <c>Quarterly</c>. Payroll uses the same setting.
    /// </summary>
    [JsonPropertyName("paye_ni_period")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PayeNiPeriod { get; init; }
}

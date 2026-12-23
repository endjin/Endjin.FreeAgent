// <copyright file="CisSubcontractorDetails.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the registration of a company as a subcontractor in the Construction Industry Scheme.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/cis_settings">the FreeAgent API documentation</see>.
/// </remarks>
public record CisSubcontractorDetails
{
    /// <summary>
    /// Gets the names of the deduction rates that apply to the company, such as <c>cis_standard</c>.
    /// </summary>
    [JsonPropertyName("cis_deduction_rates")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<string>? CisDeductionRates { get; init; }

    /// <summary>
    /// Gets the deductions from before the company used FreeAgent, or <see langword="null"/> if there are none.
    /// </summary>
    [JsonPropertyName("prior_deductions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CisPriorDeductions? PriorDeductions { get; init; }
}

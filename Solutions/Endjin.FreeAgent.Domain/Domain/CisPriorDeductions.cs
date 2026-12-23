// <copyright file="CisPriorDeductions.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the CIS deductions that a company suffered before it started to use FreeAgent.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/cis_settings">the FreeAgent API documentation</see>.
/// </remarks>
public record CisPriorDeductions
{
    /// <summary>
    /// Gets the start of the tax year to which the opening balance relates.
    /// </summary>
    [JsonPropertyName("start_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? StartDate { get; init; }

    /// <summary>
    /// Gets the opening balance.
    /// </summary>
    [JsonPropertyName("initial_balance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? InitialBalance { get; init; }
}

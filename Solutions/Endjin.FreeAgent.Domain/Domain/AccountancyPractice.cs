// <copyright file="AccountancyPractice.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents an accountancy practice.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/accountancy_practice_api">the FreeAgent API documentation</see>.
/// </remarks>
public record AccountancyPractice
{
    /// <summary>
    /// Gets the name of the practice.
    /// </summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the subdomain of the practice.
    /// </summary>
    [JsonPropertyName("subdomain")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subdomain { get; init; }
}

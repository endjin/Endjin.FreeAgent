// <copyright file="CisSettingsRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root of a CIS settings request or response.
/// </summary>
public record CisSettingsRoot
{
    /// <summary>
    /// Gets the settings.
    /// </summary>
    [JsonPropertyName("cis_settings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CisSettings? CisSettings { get; init; }
}

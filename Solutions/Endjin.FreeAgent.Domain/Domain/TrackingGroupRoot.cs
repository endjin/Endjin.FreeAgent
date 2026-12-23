// <copyright file="TrackingGroupRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root of a response with one tracking group.
/// </summary>
public record TrackingGroupRoot
{
    /// <summary>
    /// Gets the tracking group.
    /// </summary>
    [JsonPropertyName("tracking_group")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TrackingGroup? TrackingGroup { get; init; }
}

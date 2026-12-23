// <copyright file="TrackingGroupsRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root of a response with tracking groups.
/// </summary>
public record TrackingGroupsRoot
{
    /// <summary>
    /// Gets the tracking groups.
    /// </summary>
    [JsonPropertyName("tracking_groups")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<TrackingGroup>? TrackingGroups { get; init; }
}

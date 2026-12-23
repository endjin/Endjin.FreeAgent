// <copyright file="TrackingGroupLabel.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents a label in a tracking group.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/tracking_groups">the FreeAgent API documentation</see>.
/// </remarks>
public record TrackingGroupLabel
{
    /// <summary>
    /// Gets the URI of the label.
    /// </summary>
    [JsonPropertyName("url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the name of the label.
    /// </summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the status: <c>active</c> or <c>hidden</c>. A label is hidden if its tracking group is hidden.
    /// </summary>
    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; init; }
}

// <copyright file="TrackingGroup.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents a tracking group: a set of labels for bank transaction explanations and expenses.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/tracking_groups">the FreeAgent API documentation</see>.
/// </remarks>
public record TrackingGroup
{
    /// <summary>
    /// Gets the URI of the tracking group.
    /// </summary>
    [JsonPropertyName("url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the name of the tracking group.
    /// </summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the status: <c>active</c> or <c>hidden</c>.
    /// </summary>
    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; init; }

    /// <summary>
    /// Gets the labels, in the order in which they were created. On an explanation or expense, only the label that applies to it.
    /// </summary>
    [JsonPropertyName("labels")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<TrackingGroupLabel>? Labels { get; init; }

    /// <summary>
    /// Gets when the tracking group was created. <see langword="null"/> on an explanation or expense.
    /// </summary>
    [JsonPropertyName("created_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>
    /// Gets when the tracking group was last updated. <see langword="null"/> on an explanation or expense.
    /// </summary>
    [JsonPropertyName("updated_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? UpdatedAt { get; init; }
}

// <copyright file="IncomeTaxApproval.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents a request for a client to approve a submission before it is sent to HMRC.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/mtd_income_tax_returns">the FreeAgent API documentation</see>.
/// </remarks>
public record IncomeTaxApproval
{
    /// <summary>
    /// Gets when the submission was sent for approval.
    /// </summary>
    [JsonPropertyName("prepared_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? PreparedAt { get; init; }

    /// <summary>
    /// Gets the name of the person who sent the submission for approval.
    /// </summary>
    [JsonPropertyName("prepared_by_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreparedByName { get; init; }

    /// <summary>
    /// Gets the URI of the person who sent the submission for approval.
    /// </summary>
    [JsonPropertyName("prepared_by_url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? PreparedByUrl { get; init; }

    /// <summary>
    /// Gets when the submission was approved.
    /// </summary>
    [JsonPropertyName("approved_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? ApprovedAt { get; init; }

    /// <summary>
    /// Gets the name of the person who approved the submission.
    /// </summary>
    [JsonPropertyName("approved_by_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ApprovedByName { get; init; }

    /// <summary>
    /// Gets the URI of the person who approved the submission.
    /// </summary>
    [JsonPropertyName("approved_by_url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? ApprovedByUrl { get; init; }
}

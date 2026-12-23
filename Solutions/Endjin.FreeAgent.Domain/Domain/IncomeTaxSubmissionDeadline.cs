// <copyright file="IncomeTaxSubmissionDeadline.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents a submission that HMRC expects for a tax year under Making Tax Digital.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/mtd_income_tax_returns">the FreeAgent API documentation</see>.
/// </remarks>
public record IncomeTaxSubmissionDeadline
{
    /// <summary>
    /// Gets the submission: <c>q1_update</c>, <c>q2_update</c>, <c>q3_update</c>, <c>q4_update</c>, <c>end_of_year</c>, <c>final_declaration</c> or <c>amended_final_declaration</c>.
    /// </summary>
    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the name of the submission.
    /// </summary>
    [JsonPropertyName("label")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }

    /// <summary>
    /// Gets the first day that the submission covers.
    /// </summary>
    [JsonPropertyName("accounting_period_starts_on")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? AccountingPeriodStartsOn { get; init; }

    /// <summary>
    /// Gets the last day that the submission covers.
    /// </summary>
    [JsonPropertyName("accounting_period_ends_on")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? AccountingPeriodEndsOn { get; init; }

    /// <summary>
    /// Gets the first day when the submission can be filed.
    /// </summary>
    [JsonPropertyName("filing_starts_on")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? FilingStartsOn { get; init; }

    /// <summary>
    /// Gets the day by which HMRC expects the submission.
    /// </summary>
    [JsonPropertyName("filing_due_on")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? FilingDueOn { get; init; }

    /// <summary>
    /// Gets when the submission was sent for approval.
    /// </summary>
    [JsonPropertyName("prepared_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? PreparedAt { get; init; }

    /// <summary>
    /// Gets when the submission was approved.
    /// </summary>
    [JsonPropertyName("approved_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? ApprovedAt { get; init; }

    /// <summary>
    /// Gets the status: <c>pre_freeagent</c>, <c>unfiled</c>, <c>prepared</c>, <c>approved</c>, <c>pending</c>, <c>provisionally_filed</c>, <c>filed</c> or <c>marked_as_filed</c>.
    /// </summary>
    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; init; }

    /// <summary>
    /// Gets the status as text for people to read.
    /// </summary>
    [JsonPropertyName("status_label")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StatusLabel { get; init; }
}

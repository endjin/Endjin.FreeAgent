// <copyright file="IncomeTaxReturn.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the income tax return of a user for one tax year, under Self Assessment or Making Tax Digital (MTD).
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/mtd_income_tax_returns">the FreeAgent API documentation</see>.
/// </remarks>
public record IncomeTaxReturn
{
    /// <summary>
    /// Gets the URI of the return. It contains <c>/mtd/</c> for a tax year under Making Tax Digital, and <c>/self_assessment/</c> for other years.
    /// </summary>
    [JsonPropertyName("url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the first day of the tax year.
    /// </summary>
    [JsonPropertyName("period_starts_on")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? PeriodStartsOn { get; init; }

    /// <summary>
    /// Gets the last day of the tax year.
    /// </summary>
    [JsonPropertyName("period_ends_on")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? PeriodEndsOn { get; init; }

    /// <summary>
    /// Gets the total tax due, once it is final. It can be negative if HMRC owes a refund.
    /// </summary>
    [JsonPropertyName("total_tax_due")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TotalTaxDue { get; init; }

    /// <summary>
    /// Gets an estimate of the total tax due, until it is final. <see langword="null"/> if there is no estimate or the user cannot see it.
    /// </summary>
    [JsonPropertyName("estimated_total_tax_due")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? EstimatedTotalTaxDue { get; init; }

    /// <summary>
    /// Gets the payments for the tax year, in date order. Only in MTD returns.
    /// </summary>
    [JsonPropertyName("payments")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<SelfAssessmentPayment>? Payments { get; init; }

    /// <summary>
    /// Gets the quarters that the user reports: <c>standard</c> or <c>calendar</c>. Only in MTD returns.
    /// </summary>
    [JsonPropertyName("quarterly_period_type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? QuarterlyPeriodType { get; init; }

    /// <summary>
    /// Gets what HMRC expects for the tax year, in the order in which it is due. Only in MTD returns.
    /// </summary>
    [JsonPropertyName("submission_deadlines")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<IncomeTaxSubmissionDeadline>? SubmissionDeadlines { get; init; }

    /// <summary>
    /// Gets the submission in progress. Only when one MTD return is fetched.
    /// </summary>
    [JsonPropertyName("current_submission")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IncomeTaxSubmission? CurrentSubmission { get; init; }

    /// <summary>
    /// Gets the approval that the return awaits. Only when one MTD return is fetched.
    /// </summary>
    [JsonPropertyName("current_approval")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IncomeTaxApproval? CurrentApproval { get; init; }

    /// <summary>
    /// Gets the latest calculation from HMRC. Only when one MTD return is fetched.
    /// </summary>
    [JsonPropertyName("current_calculation")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IncomeTaxCalculation? CurrentCalculation { get; init; }
}

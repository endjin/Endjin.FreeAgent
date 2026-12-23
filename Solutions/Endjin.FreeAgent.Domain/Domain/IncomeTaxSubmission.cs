// <copyright file="IncomeTaxSubmission.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents a submission to HMRC for a tax year under Making Tax Digital.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/mtd_income_tax_returns">the FreeAgent API documentation</see>.
/// </remarks>
public record IncomeTaxSubmission
{
    /// <summary>
    /// Gets the status: <c>draft</c>, <c>pending</c>, <c>succeeded</c>, <c>failed</c>, <c>cancelled</c> or <c>archived</c>.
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

    /// <summary>
    /// Gets the URI of the user or account manager who sent the submission.
    /// </summary>
    [JsonPropertyName("submitted_by_url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? SubmittedByUrl { get; init; }

    /// <summary>
    /// Gets what the submission does, such as <c>update</c> or <c>final_declaration</c>.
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
    /// Gets the last day of the income and expenses in the submission.
    /// </summary>
    [JsonPropertyName("accounts_dated_to")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? AccountsDatedTo { get; init; }

    /// <summary>
    /// Gets why the submission failed. FreeAgent adds new values, so treat an unknown value as a general failure.
    /// </summary>
    [JsonPropertyName("error_type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorType { get; init; }

    /// <summary>
    /// Gets how prominently to show the error: <c>warning</c> or <c>negative</c>.
    /// </summary>
    [JsonPropertyName("error_notice_type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorNoticeType { get; init; }

    /// <summary>
    /// Gets a short explanation of the failure, as HTML.
    /// </summary>
    [JsonPropertyName("error_title_html")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorTitleHtml { get; init; }

    /// <summary>
    /// Gets a longer explanation of the failure, as HTML.
    /// </summary>
    [JsonPropertyName("error_message_html")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorMessageHtml { get; init; }
}

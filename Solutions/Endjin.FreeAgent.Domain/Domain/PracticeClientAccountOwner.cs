// <copyright file="PracticeClientAccountOwner.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the owner of the account of a client company.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/accountancy_practice_api">the FreeAgent API documentation</see>.
/// </remarks>
public record PracticeClientAccountOwner
{
    /// <summary>
    /// Gets the first name of the owner.
    /// </summary>
    [JsonPropertyName("first_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FirstName { get; init; }

    /// <summary>
    /// Gets the last name of the owner.
    /// </summary>
    [JsonPropertyName("last_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastName { get; init; }

    /// <summary>
    /// Gets when the owner last logged in.
    /// </summary>
    [JsonPropertyName("last_logged_in_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? LastLoggedInAt { get; init; }
}

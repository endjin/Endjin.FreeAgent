// <copyright file="AccountLock.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents a lock that prevents changes to accounts up to a date.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/account_locks">the FreeAgent API documentation</see>.
/// </remarks>
public record AccountLock
{
    /// <summary>
    /// Gets the date up to which the accounts are locked.
    /// </summary>
    [JsonPropertyName("locked_to_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? LockedToDate { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is the user account lock, the only one that can be changed or deleted. <see langword="null"/> for other locks.
    /// </summary>
    [JsonPropertyName("user_lock")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? UserLock { get; init; }

    /// <summary>
    /// Gets a description of what locked the accounts. For the user lock, this is the user or account manager who set it.
    /// </summary>
    [JsonPropertyName("locked_by_description")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LockedByDescription { get; init; }

    /// <summary>
    /// Gets the URI of what locked the accounts, if there is one.
    /// </summary>
    [JsonPropertyName("locked_by_url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? LockedByUrl { get; init; }
}

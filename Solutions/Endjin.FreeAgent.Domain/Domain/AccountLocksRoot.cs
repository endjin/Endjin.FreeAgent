// <copyright file="AccountLocksRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the locks on the accounts of a company, and the dates to which the user lock can be set.
/// </summary>
/// <remarks>
/// See <see href="https://dev.freeagent.com/docs/account_locks">the FreeAgent API documentation</see>.
/// </remarks>
public record AccountLocksRoot
{
    /// <summary>
    /// Gets the locks.
    /// </summary>
    [JsonPropertyName("account_locks")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<AccountLock>? AccountLocks { get; init; }

    /// <summary>
    /// Gets the earliest date to which the user lock can be set. <see langword="null"/> if a user lock cannot be set.
    /// </summary>
    [JsonPropertyName("earliest_lock_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? EarliestLockDate { get; init; }

    /// <summary>
    /// Gets the latest date to which the user lock can be set.
    /// </summary>
    [JsonPropertyName("latest_lock_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? LatestLockDate { get; init; }
}

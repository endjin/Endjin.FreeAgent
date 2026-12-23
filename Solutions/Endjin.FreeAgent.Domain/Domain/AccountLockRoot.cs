// <copyright file="AccountLockRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root of a request that sets the user account lock.
/// </summary>
public record AccountLockRoot
{
    /// <summary>
    /// Gets the lock.
    /// </summary>
    [JsonPropertyName("account_lock")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AccountLock? AccountLock { get; init; }
}

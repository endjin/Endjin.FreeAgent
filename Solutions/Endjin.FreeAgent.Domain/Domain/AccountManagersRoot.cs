// <copyright file="AccountManagersRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root of a response with account managers.
/// </summary>
public record AccountManagersRoot
{
    /// <summary>
    /// Gets the account managers.
    /// </summary>
    [JsonPropertyName("account_managers")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<AccountManager>? AccountManagers { get; init; }
}

// <copyright file="AccountManagerRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root of a response with one account manager.
/// </summary>
public record AccountManagerRoot
{
    /// <summary>
    /// Gets the account manager.
    /// </summary>
    [JsonPropertyName("account_manager")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AccountManager? AccountManager { get; init; }
}

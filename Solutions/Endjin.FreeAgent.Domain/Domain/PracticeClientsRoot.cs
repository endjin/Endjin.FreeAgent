// <copyright file="PracticeClientsRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root of a response with client companies.
/// </summary>
public record PracticeClientsRoot
{
    /// <summary>
    /// Gets the clients.
    /// </summary>
    [JsonPropertyName("clients")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<PracticeClient>? Clients { get; init; }
}

// <copyright file="AttachmentsRoot.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the root-level JSON wrapper for a collection of <see cref="Attachment"/> resources.
/// </summary>
/// <remarks>
/// The bank transaction explanation attachment endpoints use this wrapper for both requests and responses.
/// </remarks>
/// <seealso cref="Attachment"/>
public record AttachmentsRoot
{
    /// <summary>
    /// Gets the attachments.
    /// </summary>
    /// <value>
    /// The attachments sent to or returned by the API, or an empty list if there are none.
    /// </value>
    [JsonPropertyName("attachments")]
    public ImmutableList<Attachment> Attachments { get; init => field = value ?? []; } = [];
}

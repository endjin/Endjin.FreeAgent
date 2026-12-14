// <copyright file="RetryMode.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Says whether a request may be retried by the rules for its HTTP method, or only when the
/// server certainly did not act on it.
/// </summary>
/// <seealso cref="FreeAgentRetryPolicy"/>
internal enum RetryMode
{
    /// <summary>
    /// The request is retried by the rules for its HTTP method. Use this for reads, and for PUT and
    /// DELETE requests on a resource, which have the same effect however many times they are sent.
    /// </summary>
    Default,

    /// <summary>
    /// The request is retried only after a 429 (Too Many Requests), which means the server did not
    /// process it, whatever its HTTP method. Use this for action endpoints, such as
    /// <c>/transitions/...</c>, <c>mark_as_...</c>, <c>send_email</c> and <c>convert_...</c>: each changes
    /// state, so after a 5xx or a transport failure the server may already have acted, and a retry
    /// could fail (for example "already converted") or act twice.
    /// </summary>
    NonIdempotent,
}

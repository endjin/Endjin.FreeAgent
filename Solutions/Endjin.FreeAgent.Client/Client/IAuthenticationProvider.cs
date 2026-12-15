// <copyright file="IAuthenticationProvider.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Threading;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Defines a contract for providing authentication tokens for API requests.
/// </summary>
/// <remarks>
/// An implementation must not call the <see cref="FreeAgentClient"/> that it provides tokens for. The client
/// awaits <see cref="GetAccessTokenAsync"/> while it holds its initialization or token-refresh lock, so such a
/// call could never complete. The client detects the call and throws <see cref="InvalidOperationException"/>.
/// </remarks>
public interface IAuthenticationProvider
{
    /// <summary>
    /// Gets a valid access token for API authorization.
    /// </summary>
    /// <param name="forceRefresh">Whether to force a token refresh regardless of cache state.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the access token.</returns>
    /// <remarks>
    /// <para>
    /// Implementations should handle token caching and refreshing automatically.
    /// </para>
    /// <para>
    /// Do not call the <see cref="FreeAgentClient"/> that asked for the token, directly or through one of its
    /// resources: that call throws <see cref="InvalidOperationException"/>.
    /// </para>
    /// </remarks>
    Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default);
}

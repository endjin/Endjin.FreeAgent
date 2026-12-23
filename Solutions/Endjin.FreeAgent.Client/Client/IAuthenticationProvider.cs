// <copyright file="IAuthenticationProvider.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Threading;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Defines a contract for providing authentication tokens for API requests.
/// </summary>
/// <remarks>
/// An implementation should avoid calling the <see cref="FreeAgentClient"/> that it provides tokens for. The client awaits
/// <see cref="GetAccessTokenAsync"/> while it holds its initialization or token-refresh lock. A call that needs that lock,
/// or whose own token request calls the client again, throws <see cref="InvalidOperationException"/>, because it could
/// never complete. Any other call works.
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
    /// Avoid calling the <see cref="FreeAgentClient"/> that asked for the token, directly or through one of its
    /// resources. See the remarks of <see cref="IAuthenticationProvider"/> for the calls that throw.
    /// </para>
    /// </remarks>
    Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default);
}

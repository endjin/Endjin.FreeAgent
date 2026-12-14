// <copyright file="InteractiveAuthenticationProvider.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Runtime.CompilerServices;
using System.Threading;

using Endjin.FreeAgent.Client.OAuth2;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Authentication provider that supports interactive login and token refresh.
/// </summary>
public class InteractiveAuthenticationProvider : IAuthenticationProvider
{
    private readonly InteractiveLoginHelper loginHelper;
    private readonly IOAuth2Service oauth2Service;
    private readonly ILogger logger;

    // Exceptions thrown by the caller's refresh token callback. They must reach the caller, and must not
    // be treated as a failed refresh that falls back to interactive login.
    private readonly ConditionalWeakTable<Exception, object> callbackFailures = new();
    private volatile string? refreshToken;
    private string? accessToken;

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractiveAuthenticationProvider"/> class.
    /// </summary>
    /// <param name="loginHelper">The interactive login helper.</param>
    /// <param name="oauth2Service">The OAuth2 service for token operations.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="initialRefreshToken">The initial refresh token, if available.</param>
    public InteractiveAuthenticationProvider(
        InteractiveLoginHelper loginHelper,
        IOAuth2Service oauth2Service,
        ILogger<InteractiveAuthenticationProvider> logger,
        string? initialRefreshToken = null)
    {
        this.loginHelper = loginHelper ?? throw new ArgumentNullException(nameof(loginHelper));
        this.oauth2Service = oauth2Service ?? throw new ArgumentNullException(nameof(oauth2Service));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this.refreshToken = initialRefreshToken;
    }

    /// <summary>
    /// Gets a callback that receives each new refresh token: one issued by a token refresh (passed in
    /// through <see cref="HandleRefreshTokenRotatedAsync"/>), and one obtained by an interactive login.
    /// </summary>
    internal Func<string, CancellationToken, Task>? OnRefreshTokenChanged { get; init; }

    /// <summary>
    /// Gets the interactive login helper, so that tests can replace its browser launcher.
    /// </summary>
    internal InteractiveLoginHelper LoginHelper => this.loginHelper;

    /// <inheritdoc/>
    public async Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        // If we have a valid access token and not forcing refresh, return it
        // Note: We don't check expiration here as we don't track it closely, relying on 401s to trigger refresh
        // But if we just logged in, we have a fresh token.
        if (!forceRefresh && !string.IsNullOrEmpty(this.accessToken))
        {
            return this.accessToken;
        }

        // Try to refresh using existing refresh token
        string? currentRefreshToken = this.refreshToken;
        if (!string.IsNullOrEmpty(currentRefreshToken))
        {
            try
            {
                this.logger.LogDebug("Attempting to refresh token using existing refresh token.");
                string newAccessToken = await this.oauth2Service.RefreshAccessTokenAsync(currentRefreshToken, cancellationToken).ConfigureAwait(false);
                this.accessToken = newAccessToken;
                return newAccessToken;
            }
            catch (Exception ex) when (!this.callbackFailures.TryGetValue(ex, out _))
            {
                this.logger.LogWarning(ex, "Failed to refresh token using existing refresh token. Falling back to interactive login.");
            }
        }

        // Interactive login
        this.logger.LogInformation("Starting interactive login...");
        InteractiveLoginResult result = await this.loginHelper.LoginAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        this.refreshToken = result.RefreshToken;
        this.accessToken = result.AccessToken;

        this.logger.LogInformation("Interactive login successful.");

        await this.NotifyRefreshTokenChangedAsync(result.RefreshToken, cancellationToken).ConfigureAwait(false);

        return result.AccessToken;
    }

    /// <summary>
    /// Replaces the refresh token used for later refreshes.
    /// </summary>
    /// <param name="refreshToken">The new refresh token.</param>
    internal void UpdateRefreshToken(string refreshToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);
        this.refreshToken = refreshToken;
    }

    /// <summary>
    /// Handles a refresh token rotated by the OAuth2 service: stores it for later refreshes, then passes
    /// it to <see cref="OnRefreshTokenChanged"/>.
    /// </summary>
    /// <param name="refreshToken">The new refresh token.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task that completes when the callback has completed.</returns>
    internal async Task HandleRefreshTokenRotatedAsync(string refreshToken, CancellationToken cancellationToken)
    {
        this.UpdateRefreshToken(refreshToken);
        await this.NotifyRefreshTokenChangedAsync(refreshToken, cancellationToken).ConfigureAwait(false);
    }

    private async Task NotifyRefreshTokenChangedAsync(string refreshToken, CancellationToken cancellationToken)
    {
        Func<string, CancellationToken, Task>? callback = this.OnRefreshTokenChanged;
        if (callback == null)
        {
            return;
        }

        try
        {
            await callback(refreshToken, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.callbackFailures.AddOrUpdate(ex, ex);
            throw;
        }
    }
}

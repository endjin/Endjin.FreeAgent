// <copyright file="InteractiveAuthenticationProvider.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Threading;

using Endjin.FreeAgent.Client.OAuth2;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Authentication provider that supports interactive login and token refresh.
/// </summary>
/// <remarks>
/// Refreshes and interactive logins are serialised. A caller that waited while another caller obtained a new
/// access token uses that token instead of refreshing again, so a refresh token that has just been rotated is
/// never sent again, and each new refresh token is reported in the order it was issued.
/// </remarks>
public class InteractiveAuthenticationProvider : IAuthenticationProvider
{
    private readonly InteractiveLoginHelper loginHelper;
    private readonly IOAuth2Service oauth2Service;
    private readonly ILogger logger;

    // Serialises refreshes and logins, and the reports of the refresh tokens they produce.
    private readonly SemaphoreSlim refreshLock = new(1, 1);

    // True in the execution flow of OnRefreshTokenChanged, which runs while refreshLock is held.
    private readonly AsyncLocal<bool> inRefreshTokenCallback = new();

    private volatile string? refreshToken;
    private volatile string? accessToken;

    // Incremented, under refreshLock, each time a new access token is obtained.
    private int accessTokenGeneration;

    // The refresh token most recently rotated by the OAuth2 service, set during a refresh under refreshLock.
    private string? rotatedRefreshToken;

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
    /// Gets a callback that receives each new refresh token: one rotated by a token refresh (reported
    /// through <see cref="HandleRefreshTokenRotatedAsync"/>), and one obtained by an interactive login.
    /// </summary>
    /// <remarks>
    /// The callback runs while the provider holds its refresh lock, so that new refresh tokens are reported
    /// in the order they were issued. If the callback asks this provider for an access token, it gets the
    /// access token obtained with the refresh token it is reporting, without waiting for the lock.
    /// </remarks>
    internal Func<string, CancellationToken, Task>? OnRefreshTokenChanged { get; init; }

    /// <summary>
    /// Gets the interactive login helper, so that tests can replace its browser launcher.
    /// </summary>
    internal InteractiveLoginHelper LoginHelper => this.loginHelper;

    /// <summary>
    /// Gets or sets the local port that an interactive login listens on. Defaults to 5000.
    /// </summary>
    internal int RedirectPort { get; set; } = 5000;

    /// <inheritdoc/>
    public async Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        // If we have a valid access token and not forcing refresh, return it
        // Note: We don't check expiration here as we don't track it closely, relying on 401s to trigger refresh
        // But if we just logged in, we have a fresh token.
        string? currentAccessToken = this.accessToken;
        if (!forceRefresh && !string.IsNullOrEmpty(currentAccessToken))
        {
            return currentAccessToken;
        }

        // The refresh token callback runs while this provider holds its refresh lock, and the access token
        // has just been obtained. Return it rather than wait for the lock, which would deadlock.
        if (this.inRefreshTokenCallback.Value && !string.IsNullOrEmpty(currentAccessToken))
        {
            return currentAccessToken;
        }

        int generationOnEntry = Volatile.Read(ref this.accessTokenGeneration);

        await this.refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // If another caller obtained a new access token while this one waited, use it. Refreshing again
            // would at best waste a request, and the refresh token may have been rotated meanwhile.
            currentAccessToken = this.accessToken;
            if (Volatile.Read(ref this.accessTokenGeneration) != generationOnEntry && !string.IsNullOrEmpty(currentAccessToken))
            {
                return currentAccessToken;
            }

            return await this.RefreshOrLoginAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.refreshLock.Release();
        }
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
    /// Handles a refresh token rotated by the OAuth2 service: stores it for later refreshes. The provider
    /// passes it to <see cref="OnRefreshTokenChanged"/> once the refresh that rotated it has completed.
    /// </summary>
    /// <param name="refreshToken">The new refresh token.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A completed task.</returns>
    internal Task HandleRefreshTokenRotatedAsync(string refreshToken, CancellationToken cancellationToken)
    {
        this.UpdateRefreshToken(refreshToken);
        this.rotatedRefreshToken = refreshToken;
        return Task.CompletedTask;
    }

    // Must be called with refreshLock held.
    private async Task<string> RefreshOrLoginAsync(CancellationToken cancellationToken)
    {
        string? newRefreshToken = null;
        string? newAccessToken = null;

        // Try to refresh using existing refresh token
        string? currentRefreshToken = this.refreshToken;
        if (!string.IsNullOrEmpty(currentRefreshToken))
        {
            try
            {
                this.logger.LogDebug("Attempting to refresh token using existing refresh token.");
                this.rotatedRefreshToken = null;
                newAccessToken = await this.oauth2Service.RefreshAccessTokenAsync(currentRefreshToken, cancellationToken).ConfigureAwait(false);
                newRefreshToken = this.rotatedRefreshToken;
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Failed to refresh token using existing refresh token. Falling back to interactive login.");
            }
            finally
            {
                this.rotatedRefreshToken = null;
            }
        }

        if (newAccessToken == null)
        {
            // Interactive login
            this.logger.LogInformation("Starting interactive login...");
            InteractiveLoginResult result = await this.loginHelper.LoginAsync(this.RedirectPort, cancellationToken).ConfigureAwait(false);

            this.refreshToken = result.RefreshToken;
            newAccessToken = result.AccessToken;
            newRefreshToken = result.RefreshToken;

            this.logger.LogInformation("Interactive login successful.");
        }

        this.accessToken = newAccessToken;
        Interlocked.Increment(ref this.accessTokenGeneration);

        if (newRefreshToken != null)
        {
            await this.NotifyRefreshTokenChangedAsync(newRefreshToken, cancellationToken).ConfigureAwait(false);
        }

        return newAccessToken;
    }

    private async Task NotifyRefreshTokenChangedAsync(string refreshToken, CancellationToken cancellationToken)
    {
        Func<string, CancellationToken, Task>? callback = this.OnRefreshTokenChanged;
        if (callback == null)
        {
            return;
        }

        // Set only for the flow of this call: an async method restores the caller's value when it returns.
        this.inRefreshTokenCallback.Value = true;
        await callback(refreshToken, cancellationToken).ConfigureAwait(false);
    }
}

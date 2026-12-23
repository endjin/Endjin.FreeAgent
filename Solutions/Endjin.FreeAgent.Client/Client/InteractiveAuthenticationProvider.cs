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
/// <para>
/// An interactive login starts only when there is no refresh token, or when the authorization server rejects
/// the refresh token (see <see cref="FreeAgentTokenRefreshException.IsRefreshTokenRejected"/>). Any other
/// failure to refresh, such as a network error, a timeout or a server error, propagates to the caller.
/// </para>
/// </remarks>
public class InteractiveAuthenticationProvider : IAuthenticationProvider
{
    private readonly InteractiveLoginHelper loginHelper;
    private readonly IOAuth2Service oauth2Service;
    private readonly ILogger logger;

    // Serialises refreshes and logins, and the reports of the refresh tokens they produce.
    private readonly SemaphoreSlim refreshLock = new(1, 1);

    // The scope of the OnRefreshTokenChanged call whose execution flow this is, if any. A token request bypasses
    // refreshLock only when this matches activeCallbackScope, that is, while that call is still running.
    private readonly AsyncLocal<object?> callbackScopeInFlow = new();

    // The scope of the OnRefreshTokenChanged call that is running now, which holds refreshLock; otherwise null.
    private volatile object? activeCallbackScope;

    private volatile string? refreshToken;
    private volatile string? accessToken;

    // Incremented, under refreshLock, each time a new access token is obtained.
    private int accessTokenGeneration;

    // The refresh token most recently rotated by the OAuth2 service, set during a refresh under refreshLock.
    private string? rotatedRefreshToken;

    // The refresh token that OnRefreshTokenChanged has not handled yet, if any. Used only with refreshLock held.
    private string? unreportedRefreshToken;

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
    /// in the order they were issued. While the callback is running, a request to this provider for an access
    /// token from the callback, even a forced one, gets the access token obtained with the refresh token it is
    /// reporting, straight away and without refreshing. Work the callback starts that asks for a token after
    /// the callback has returned is treated like any other caller.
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
        // has just been obtained. A request from that callback, while it is still running, gets that token
        // rather than wait for the lock, which would deadlock. Work that outlives the callback takes the lock.
        object? scopeInFlow = this.callbackScopeInFlow.Value;
        if (scopeInFlow != null && ReferenceEquals(scopeInFlow, this.activeCallbackScope) && !string.IsNullOrEmpty(currentAccessToken))
        {
            return currentAccessToken;
        }

        int generationOnEntry = Volatile.Read(ref this.accessTokenGeneration);

        await this.refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        // The caller can stop waiting, but a refresh that has started must finish and report its new refresh token.
        return await RefreshTokenCallback.WaitForAsync(this.RefreshAndReleaseLockAsync(generationOnEntry, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    // Must be called with refreshLock held, which it releases.
    private async Task<string> RefreshAndReleaseLockAsync(int generationOnEntry, CancellationToken cancellationToken)
    {
        try
        {
            // If another caller obtained a new access token while this one waited, use it. Refreshing again
            // would at best waste a request, and the refresh token may have been rotated meanwhile.
            string? currentAccessToken = this.accessToken;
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

    // Must be called with refreshLock held. Only an interactive login observes the cancellation token.
    private async Task<string> RefreshOrLoginAsync(CancellationToken cancellationToken)
    {
        string? newAccessToken = null;

        // Try to refresh using existing refresh token
        string? currentRefreshToken = this.refreshToken;
        if (!string.IsNullOrEmpty(currentRefreshToken))
        {
            try
            {
                this.logger.LogDebug("Attempting to refresh token using existing refresh token.");
                this.rotatedRefreshToken = null;
                newAccessToken = await this.oauth2Service.RefreshAccessTokenAsync(currentRefreshToken, CancellationToken.None).ConfigureAwait(false);
                this.unreportedRefreshToken = this.rotatedRefreshToken ?? this.unreportedRefreshToken;
            }
            catch (FreeAgentTokenRefreshException ex) when (ex.IsRefreshTokenRejected)
            {
                // Only a refresh token that the authorization server rejected needs a new login. Any other
                // failure, such as a network error, a timeout, a server error or a cancellation, propagates to
                // the caller, so that a transient problem never opens a browser.
                this.logger.LogWarning(
                    ex,
                    "The authorization server rejected the refresh token (status {StatusCode}, error {Error}). Falling back to interactive login.",
                    (int?)ex.StatusCode,
                    ex.Error);
            }
            finally
            {
                this.rotatedRefreshToken = null;
            }
        }

        if (newAccessToken == null)
        {
            // Do not open a browser for a caller that is no longer waiting.
            cancellationToken.ThrowIfCancellationRequested();

            this.logger.LogInformation("Starting interactive login...");
            InteractiveLoginResult result = await this.loginHelper.LoginAsync(this.RedirectPort, cancellationToken).ConfigureAwait(false);

            this.refreshToken = result.RefreshToken;
            newAccessToken = result.AccessToken;
            this.unreportedRefreshToken = result.RefreshToken;

            this.logger.LogInformation("Interactive login successful.");
        }

        this.accessToken = newAccessToken;
        Interlocked.Increment(ref this.accessTokenGeneration);

        if (this.unreportedRefreshToken != null)
        {
            await this.NotifyRefreshTokenChangedAsync(this.unreportedRefreshToken).ConfigureAwait(false);
            this.unreportedRefreshToken = null;
        }

        return newAccessToken;
    }

    private async Task NotifyRefreshTokenChangedAsync(string refreshToken)
    {
        Func<string, CancellationToken, Task>? callback = this.OnRefreshTokenChanged;
        if (callback == null)
        {
            return;
        }

        // The AsyncLocal value flows into the callback and anything it starts, and is restored for the caller
        // when this async method returns. The field identifies the callback that is running now, so a flow
        // that outlives the callback no longer matches it.
        object scope = new();
        this.callbackScopeInFlow.Value = scope;
        this.activeCallbackScope = scope;
        try
        {
            await RefreshTokenCallback.InvokeAsync(callback, refreshToken, RefreshTokenCallback.DefaultTimeout).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The caller may no longer be waiting for this exception.
            this.logger.LogError(ex, "The callback for a new refresh token failed. The token will be reported again after the next refresh");
            throw;
        }
        finally
        {
            this.activeCallbackScope = null;
        }
    }
}

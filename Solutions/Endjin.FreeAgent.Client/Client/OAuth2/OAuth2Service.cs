// <copyright file="OAuth2Service.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Duende.IdentityModel.Client;

using Microsoft.Extensions.Logging;

using System.Net;
using System.Text.Json;
using System.Threading;

namespace Endjin.FreeAgent.Client.OAuth2;

/// <summary>
/// Service for handling OAuth2 authentication using Duende.IdentityModel.
/// </summary>
/// <remarks>
/// <para>
/// This service provides thread-safe OAuth2 token management with automatic token refresh
/// and caching capabilities. It uses a semaphore to ensure thread-safe token refresh operations
/// and prevents multiple concurrent refresh requests.
/// </para>
/// <para>
/// Token caching is implemented using <see cref="IMemoryCache"/> to minimize unnecessary
/// token refresh requests. Tokens are cached until they expire, with a configurable buffer
/// period (see <see cref="OAuth2Options.TokenRefreshBufferSeconds"/>) to refresh tokens
/// before they actually expire.
/// </para>
/// <para>
/// The service automatically refreshes access tokens when they are close to expiration,
/// and updates the refresh token if a new one is provided by the authorization server.
/// </para>
/// </remarks>
public class OAuth2Service : IOAuth2Service
{
    private volatile OAuth2Options options;
    private readonly HttpClient httpClient;
    private readonly IMemoryCache cache;
    private readonly ILogger<OAuth2Service> logger;
    private readonly SemaphoreSlim tokenRefreshSemaphore = new(1, 1);
    private const string TokenCacheKey = "FreeAgent:OAuth2:Token";

    // The refresh whose OnRefreshTokenRotated callback this execution flow is part of, if any. That refresh holds the
    // refresh lock until the callback returns. While the callback is running, a token request from it that does not
    // pass its own refresh token gets the access token that the refresh obtained, without refreshing again, and one
    // that does refreshes under the lock the callback's refresh already holds. Work that outlives the callback waits
    // for the lock as usual.
    private readonly AsyncLocal<RotationCallbackScope?> rotationCallbackInFlow = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="OAuth2Service"/> class.
    /// </summary>
    /// <param name="options">The OAuth2 configuration options.</param>
    /// <param name="httpClient">The HTTP client for making token requests.</param>
    /// <param name="cache">The memory cache for storing tokens.</param>
    /// <param name="logger">The logger for diagnostic information.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="options"/>, <paramref name="httpClient"/>, or <paramref name="cache"/> is null.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the provided <paramref name="options"/> fail validation (see <see cref="OAuth2Options.Validate"/>).
    /// </exception>
    public OAuth2Service(
        OAuth2Options options,
        HttpClient httpClient,
        IMemoryCache cache,
        ILogger<OAuth2Service> logger)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        this.cache = cache ?? throw new ArgumentNullException(nameof(cache));
        this.logger = logger;

        options.Validate();
    }

    /// <summary>
    /// Gets a valid access token, refreshing if necessary.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains a valid access token.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when token refresh fails or when RefreshToken is not configured.
    /// </exception>
    /// <remarks>
    /// This method first checks the cache for a valid token. If the cached token is still valid
    /// (considering the <see cref="OAuth2Options.TokenRefreshBufferSeconds"/> buffer), it returns
    /// the cached token. Otherwise, it refreshes the token using <see cref="RefreshAccessTokenAsync"/>.
    /// </remarks>
    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        // Try to get token from cache
        if (cache.TryGetValue<TokenInfo>(TokenCacheKey, out TokenInfo? cachedToken) && cachedToken != null)
        {
            // Check if token is still valid (with buffer)
            if (cachedToken.ExpiresAt > DateTime.UtcNow.AddSeconds(options.TokenRefreshBufferSeconds))
            {
                logger.LogDebug("Using cached access token");

                return cachedToken.AccessToken;
            }
        }

        // Token needs refresh
        return await RefreshAccessTokenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// When the response contains a refresh token that differs from the one sent, the new refresh token
    /// is used for later refreshes and <see cref="OAuth2Options.OnRefreshTokenRotated"/> is invoked with it,
    /// after the new tokens have been cached. Exceptions thrown by the callback propagate to the caller.
    /// <para>
    /// The callback runs while the refresh lock is held, so no other refresh starts until it has returned, and
    /// the callbacks report rotated refresh tokens one at a time, in the order they were issued. A callback that
    /// stores the token therefore never overwrites a newer one with an older one.
    /// </para>
    /// <para>
    /// While the callback is running, a token request made from it, even a forced one, returns the access token
    /// that the refresh obtained, without refreshing again. A call from it that passes its own
    /// <paramref name="refreshToken"/> refreshes, under the lock that the callback's refresh already holds. Work
    /// that the callback starts and that asks for a token after the callback has returned waits for the lock like
    /// any other caller. A callback must not wait for work in another execution flow that needs a token refresh
    /// from this service, because that refresh cannot start until the callback returns.
    /// </para>
    /// </remarks>
    /// <exception cref="FreeAgentTokenRefreshException">
    /// Thrown when the token endpoint returns an error, cannot be reached, or does not answer before the
    /// <see cref="HttpClient.Timeout"/> expires. Its
    /// <see cref="FreeAgentTokenRefreshException.IsRefreshTokenRejected"/> property tells whether the token
    /// endpoint rejected the refresh token; it is <see langword="false"/> for a network failure or a timeout,
    /// which have no <see cref="FreeAgentTokenRefreshException.StatusCode"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Thrown when <paramref name="cancellationToken"/> is cancelled.
    /// </exception>
    public Task<string> RefreshAccessTokenAsync(string? refreshToken = null, CancellationToken cancellationToken = default)
    {
        // Without an explicit refresh token, a token that another caller cached while this one waited for the
        // lock is reused, so that concurrent callers make one refresh.
        return this.RefreshCoreAsync(refreshToken, reuseCachedToken: refreshToken == null, rejectedAccessToken: null, cancellationToken);
    }

    /// <summary>
    /// Gets the access token currently in the cache, whether or not it has expired.
    /// </summary>
    /// <returns>The cached access token, or <see langword="null"/> if there is none.</returns>
    internal string? PeekCachedAccessToken()
    {
        return cache.TryGetValue<TokenInfo>(TokenCacheKey, out TokenInfo? cachedToken) ? cachedToken?.AccessToken : null;
    }

    /// <summary>
    /// Refreshes the access token because the server rejected <paramref name="rejectedAccessToken"/>, even if
    /// that token has not expired.
    /// </summary>
    /// <param name="rejectedAccessToken">
    /// The access token that the server rejected, or <see langword="null"/> if no token was cached.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A new access token.</returns>
    /// <remarks>
    /// If another caller has cached a different, unexpired access token by the time this one holds the refresh
    /// lock, that token is returned without another refresh, so that concurrent forced refreshes for the same
    /// rejected token make one request.
    /// </remarks>
    internal Task<string> ForceRefreshAccessTokenAsync(string? rejectedAccessToken, CancellationToken cancellationToken = default)
    {
        return this.RefreshCoreAsync(null, reuseCachedToken: true, rejectedAccessToken, cancellationToken);
    }

    private async Task<string> RefreshCoreAsync(
        string? refreshToken,
        bool reuseCachedToken,
        string? rejectedAccessToken,
        CancellationToken cancellationToken)
    {
        string accessToken;
        string? rotatedRefreshToken = null;
        Func<string, CancellationToken, Task>? onRefreshTokenRotated = null;

        RotationCallbackScope? runningCallback = this.rotationCallbackInFlow.Value is { IsRunning: true } scopeInFlow ? scopeInFlow : null;

        // A request from inside a running OnRefreshTokenRotated callback, even a forced one, gets the access token
        // that the callback is reporting. Refreshing again would rotate the refresh token being reported, and a
        // forced request would otherwise always refresh, because it rejects the token just cached.
        if (refreshToken == null && runningCallback != null)
        {
            return runningCallback.AccessToken;
        }

        // The refresh that invoked a running callback holds the lock until the callback returns, so a refresh from
        // inside the callback, with its own refresh token, runs under that lock rather than wait for it for ever.
        bool takeLock = runningCallback == null;
        if (takeLock)
        {
            await tokenRefreshSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            // Double-check after acquiring lock. A token the server rejected is never reused, even if it has not expired.
            if (reuseCachedToken && cache.TryGetValue<TokenInfo>(TokenCacheKey, out TokenInfo? cachedToken) && cachedToken != null)
            {
                if (cachedToken.ExpiresAt > DateTime.UtcNow.AddSeconds(options.TokenRefreshBufferSeconds)
                    && !string.Equals(cachedToken.AccessToken, rejectedAccessToken, StringComparison.Ordinal))
                {
                    return cachedToken.AccessToken;
                }
            }

            logger.LogInformation("Refreshing access token");

            // Use Duende.IdentityModel's TokenClient for the refresh
            TokenClient tokenClient = new(httpClient, new TokenClientOptions
            {
                Address = options.TokenEndpoint.ToString(),
                ClientId = options.ClientId,
                ClientSecret = options.ClientSecret,
            });

            string tokenToUse = refreshToken ?? options.RefreshToken ?? throw new InvalidOperationException("RefreshToken is required for token refresh");

            TokenResponse tokenResponse;
            try
            {
                tokenResponse = await tokenClient.RequestRefreshTokenAsync(
                    tokenToUse,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Duende rethrows cancellations, so the HttpClient's own timeout arrives here. The caller did not
                // cancel, so report it as a failed refresh that did not get a response, not as a cancellation.
                this.logger.LogError(ex, "Token refresh failed: the request to the token endpoint timed out or was cancelled");
                throw new FreeAgentTokenRefreshException(
                    $"Failed to refresh token: {ex.Message}",
                    ex.Message,
                    null,
                    null,
                    ex);
            }

            // Duende reads the error and the tokens from a JSON object, and its getters throw for any other JSON
            // value. Report such a body as a failed refresh that did not get a usable response.
            if (tokenResponse.Json is JsonElement json && json.ValueKind != JsonValueKind.Object)
            {
                string description = $"The token endpoint returned a JSON {json.ValueKind} instead of an object";
                this.logger.LogError("Token refresh failed: {Error}", description);
                throw new FreeAgentTokenRefreshException($"Failed to refresh token: {description}", description, null, null);
            }

            if (tokenResponse.IsError)
            {
                this.logger.LogError("Token refresh failed: {Error} - {ErrorDescription}", tokenResponse.Error, tokenResponse.ErrorDescription);
                throw CreateRefreshException(tokenResponse);
            }

            // A response without an access token is unusable. Check it before adopting anything from it, so that
            // its refresh token is neither used for later refreshes nor reported.
            string newAccessToken = tokenResponse.AccessToken ?? throw new InvalidOperationException("No access token in response");

            // Update the refresh token if a new one was provided
            // Create a new options instance with the updated token to maintain immutability
            if (!string.IsNullOrEmpty(tokenResponse.RefreshToken))
            {
                options = options with { RefreshToken = tokenResponse.RefreshToken };

                if (!string.Equals(tokenResponse.RefreshToken, tokenToUse, StringComparison.Ordinal))
                {
                    rotatedRefreshToken = tokenResponse.RefreshToken;
                    onRefreshTokenRotated = options.OnRefreshTokenRotated;
                }
            }

            // Calculate expiration time
            DateTime expiresAt = DateTime.UtcNow.AddSeconds(tokenResponse.ExpiresIn > 0 ? tokenResponse.ExpiresIn : 3600);

            // Cache the new token
            TokenInfo tokenInfo = new()
            {
                AccessToken = newAccessToken,
                RefreshToken = tokenResponse.RefreshToken ?? options.RefreshToken,
                ExpiresAt = expiresAt,
                TokenType = tokenResponse.TokenType ?? "Bearer"
            };

            MemoryCacheEntryOptions cacheOptions = new()
            {
                AbsoluteExpiration = expiresAt
            };

            cache.Set(TokenCacheKey, tokenInfo, cacheOptions);

            this.logger.LogInformation("Access token refreshed successfully, expires at {ExpiresAt}", expiresAt);

            accessToken = tokenInfo.AccessToken;

            // Notify under the lock, so that no other refresh can rotate the refresh token again, and report its
            // token, until this callback has returned. Otherwise a slow callback could store its token after a
            // later one, leaving storage with a refresh token the server no longer accepts. A token request from
            // the callback does not wait for the lock: see rotationCallbackInFlow.
            if (rotatedRefreshToken != null)
            {
                this.logger.LogInformation("The authorization server issued a new refresh token");

                if (onRefreshTokenRotated != null)
                {
                    // The AsyncLocal value flows into the callback and anything it starts, and is restored for the
                    // caller when this method returns. The scope stops matching once the callback has returned.
                    RotationCallbackScope scope = new(accessToken);
                    this.rotationCallbackInFlow.Value = scope;
                    try
                    {
                        await onRefreshTokenRotated(rotatedRefreshToken, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        scope.End();
                    }
                }
            }
        }
        finally
        {
            if (takeLock)
            {
                tokenRefreshSemaphore.Release();
            }
        }

        return accessToken;
    }

    private static FreeAgentTokenRefreshException CreateRefreshException(TokenResponse tokenResponse)
    {
        // A response that failed before the token endpoint answered (ErrorType.Exception) has no status code.
        HttpStatusCode? statusCode = tokenResponse.ErrorType != ResponseErrorType.Exception && tokenResponse.HttpResponse != null
            ? tokenResponse.HttpStatusCode
            : null;

        // For a status other than 200 or 400, Duende reports the HTTP reason phrase as the error, even when the
        // body is an OAuth error. Prefer the OAuth error code from the body, so that it can be inspected.
        string? error = tokenResponse.TryGet("error") ?? tokenResponse.Error;

        return new FreeAgentTokenRefreshException(
            $"Failed to refresh token: {tokenResponse.Error} - {tokenResponse.ErrorDescription}",
            error,
            tokenResponse.ErrorDescription,
            statusCode,
            tokenResponse.Exception);
    }

    /// <summary>
    /// Exchanges an authorization code for access and refresh tokens.
    /// </summary>
    /// <param name="code">The authorization code received from the authorization endpoint.</param>
    /// <param name="codeVerifier">
    /// The PKCE code verifier that corresponds to the code challenge sent during authorization.
    /// Required when PKCE is enabled in <see cref="OAuth2Options.UsePkce"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the
    /// <see cref="TokenResponse"/> with access token, refresh token, and other token information.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the authorization code exchange fails or when the response does not contain an access token.
    /// </exception>
    /// <remarks>
    /// <para>
    /// This method is typically called after the user completes the authorization flow and
    /// is redirected back to your application with an authorization code.
    /// </para>
    /// <para>
    /// The method automatically caches the received tokens and updates the internal refresh token
    /// for subsequent token refresh operations.
    /// </para>
    /// </remarks>
    public async Task<TokenResponse> ExchangeAuthorizationCodeAsync(
        string code,
        string? codeVerifier = null,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation("Exchanging authorization code for tokens");

        TokenClient tokenClient = new(httpClient, new TokenClientOptions
        {
            Address = options.TokenEndpoint.ToString(),
            ClientId = options.ClientId,
            ClientSecret = options.ClientSecret,
        });

        Dictionary<string, string> parameters = [];

        if (!string.IsNullOrEmpty(codeVerifier))
        {
            parameters["code_verifier"] = codeVerifier;
        }

        if (!string.IsNullOrEmpty(options.RedirectUri))
        {
            parameters["redirect_uri"] = options.RedirectUri;
        }

        TokenResponse tokenResponse = await tokenClient.RequestAuthorizationCodeTokenAsync(
            code,
            options.RedirectUri ?? string.Empty,
            codeVerifier: codeVerifier,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (tokenResponse.IsError)
        {
            this.logger.LogError("Authorization code exchange failed: {Error} - {ErrorDescription}", tokenResponse.Error, tokenResponse.ErrorDescription);
            throw new InvalidOperationException($"Failed to exchange authorization code: {tokenResponse.Error} - {tokenResponse.ErrorDescription}");
        }

        // A response without an access token is unusable. Check it before adopting anything from it, so that
        // its refresh token is not used for later refreshes.
        string newAccessToken = tokenResponse.AccessToken ?? throw new InvalidOperationException("No access token in response");

        // Store the refresh token
        // Create a new options instance with the updated token to maintain immutability
        if (!string.IsNullOrEmpty(tokenResponse.RefreshToken))
        {
            options = options with { RefreshToken = tokenResponse.RefreshToken };
        }

        // Cache the token
        DateTime expiresAt = DateTime.UtcNow.AddSeconds(tokenResponse.ExpiresIn > 0 ? tokenResponse.ExpiresIn : 3600);

        TokenInfo tokenInfo = new()
        {
            AccessToken = newAccessToken,
            RefreshToken = tokenResponse.RefreshToken ?? string.Empty,
            ExpiresAt = expiresAt,
            TokenType = tokenResponse.TokenType ?? "Bearer"
        };

        MemoryCacheEntryOptions cacheOptions = new()
        {
            AbsoluteExpiration = expiresAt
        };
        cache.Set(TokenCacheKey, tokenInfo, cacheOptions);

        logger.LogInformation("Authorization code exchanged successfully");

        return tokenResponse;
    }

    /// <summary>
    /// Clears the cached token.
    /// </summary>
    /// <remarks>
    /// Use this method to force a token refresh on the next request, or when switching
    /// between different user contexts. The next call to <see cref="GetAccessTokenAsync"/>
    /// will refresh the token from the authorization server.
    /// </remarks>
    public void ClearTokenCache()
    {
        cache.Remove(TokenCacheKey);
        logger.LogDebug("Token cache cleared");
    }

    /// <summary>
    /// Identifies one call of <see cref="OAuth2Options.OnRefreshTokenRotated"/>, and the access token obtained by
    /// the refresh that it reports.
    /// </summary>
    private sealed class RotationCallbackScope(string accessToken)
    {
        private volatile bool isRunning = true;

        public string AccessToken { get; } = accessToken;

        public bool IsRunning => this.isRunning;

        public void End() => this.isRunning = false;
    }

    /// <summary>
    /// Internal class for caching token information.
    /// </summary>
    private class TokenInfo
    {
        public required string AccessToken { get; init; }
        public required string? RefreshToken { get; init; }
        public required DateTime ExpiresAt { get; init; }
        public required string TokenType { get; init; }
    }
}
// <copyright file="OAuth2Options.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Threading;

namespace Endjin.FreeAgent.Client.OAuth2;

/// <summary>
/// Configuration options for OAuth2 authentication with the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This class contains all settings required for OAuth2 authentication flow with FreeAgent.
/// It supports both authorization code flow (for web applications) and refresh token flow
/// (for server-to-server integrations).
/// </para>
/// <para>
/// PKCE (Proof Key for Code Exchange) is enabled by default for enhanced security, following
/// OAuth2 best practices for public clients.
/// </para>
/// </remarks>
/// <seealso cref="OAuth2Service"/>
/// <seealso cref="IOAuth2Service"/>
public record OAuth2Options
{
    /// <summary>
    /// Gets or sets the OAuth2 token endpoint URL.
    /// </summary>
    /// <value>
    /// The FreeAgent token endpoint URL. Defaults to "https://api.freeagent.com/v2/token_endpoint".
    /// </value>
    public Uri TokenEndpoint { get; init; } = new("https://api.freeagent.com/v2/token_endpoint");

    /// <summary>
    /// Gets or sets the OAuth2 authorization endpoint URL.
    /// </summary>
    /// <value>
    /// The FreeAgent authorization endpoint URL. Defaults to "https://api.freeagent.com/v2/approve_app".
    /// </value>
    public Uri AuthorizationEndpoint { get; init; } = new("https://api.freeagent.com/v2/approve_app");

    /// <summary>
    /// Gets or sets the client ID for OAuth2 authentication.
    /// </summary>
    /// <value>
    /// The OAuth2 client identifier obtained from FreeAgent when registering your application.
    /// This is a required property.
    /// </value>
    public required string ClientId { get; init; }

    /// <summary>
    /// Gets or sets the client secret for OAuth2 authentication.
    /// </summary>
    /// <value>
    /// The OAuth2 client secret obtained from FreeAgent when registering your application.
    /// This is a required property and should be stored securely.
    /// </value>
    public required string ClientSecret { get; init; }

    /// <summary>
    /// Gets or sets the refresh token for OAuth2 authentication.
    /// </summary>
    /// <value>
    /// The refresh token used to obtain new access tokens without re-authorization.
    /// This is optional and typically obtained after the initial authorization code exchange.
    /// </value>
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets or sets the redirect URI for OAuth2 authentication flow.
    /// </summary>
    /// <value>
    /// The URI where users will be redirected after authorization.
    /// Must match the redirect URI registered with your FreeAgent application.
    /// This is optional but required for authorization code flow.
    /// </value>
    public string? RedirectUri { get; init; }

    /// <summary>
    /// Gets or sets the scope for OAuth2 authentication.
    /// </summary>
    /// <value>
    /// The OAuth2 scope specifying the permissions requested for the access token.
    /// Defaults to an empty string. Consult FreeAgent API documentation for available scopes.
    /// </value>
    public string Scope { get; init; } = string.Empty;

    /// <summary>
    /// Gets or sets whether to use PKCE (Proof Key for Code Exchange) for enhanced security.
    /// </summary>
    /// <value>
    /// <c>true</c> to use PKCE for authorization code flow; otherwise, <c>false</c>.
    /// Defaults to <c>true</c>. PKCE is recommended for all OAuth2 clients, especially public clients.
    /// </value>
    public bool UsePkce { get; init; } = true;

    /// <summary>
    /// Gets or sets the number of seconds before token expiry to trigger a refresh.
    /// </summary>
    /// <value>
    /// The buffer time in seconds before token expiration to proactively refresh the token.
    /// Defaults to 60 seconds. This helps prevent token expiration during API operations.
    /// </value>
    public int TokenRefreshBufferSeconds { get; init; } = 60;

    /// <summary>
    /// Gets or sets a callback that is invoked when the authorization server issues a new refresh token.
    /// </summary>
    /// <value>
    /// A callback that receives the new refresh token and a cancellation token, or <see langword="null"/>
    /// (the default) to not be notified.
    /// </value>
    /// <remarks>
    /// <para>
    /// FreeAgent can rotate the refresh token when an access token is refreshed. After a rotation the
    /// old refresh token may stop working, so an application that stores the refresh token between
    /// runs should store the new value it receives here.
    /// </para>
    /// <para>
    /// The callback is invoked by <see cref="OAuth2Service.RefreshAccessTokenAsync"/> after the new
    /// tokens have been cached, and only when the refresh token in the response differs from the one
    /// that was sent. It is invoked while the service holds its internal refresh lock, so no other
    /// refresh starts until it returns, and callbacks report rotated refresh tokens one at a time, in the
    /// order they were issued: a callback that stores the token never overwrites a newer one with an older
    /// one. It can still request another token: a request from inside the callback, even a forced one,
    /// returns the access token that has just been cached, even if it supplies the reported refresh token.
    /// Supplying a different refresh token inside the callback throws <see cref="InvalidOperationException"/>.
    /// </para>
    /// <para>
    /// The refresh does not complete until the callback does, and no other refresh can start, so a slow or
    /// hanging callback delays every caller that needs a new token. A callback must not wait for work in
    /// another execution flow that needs a refresh, because that refresh cannot start until the callback
    /// returns. Keep the callback quick, and apply your own timeout to any work it does.
    /// </para>
    /// <para>
    /// The cancellation token that the callback receives is cancelled after one minute. It is not the token of the
    /// caller that needed the refresh: if that caller cancels, the callback still runs to completion, so that the new
    /// refresh token is not lost.
    /// </para>
    /// <para>
    /// Exceptions thrown by the callback propagate to the caller of the refresh. The callback is then invoked again
    /// after the next refresh, with the newest refresh token.
    /// </para>
    /// </remarks>
    public Func<string, CancellationToken, Task>? OnRefreshTokenRotated { get; init; }

    /// <summary>
    /// Validates the OAuth2 options.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when required configuration values are missing or invalid:
    /// <list type="bullet">
    /// <item><description>ClientId is null or whitespace</description></item>
    /// <item><description>ClientSecret is null or whitespace</description></item>
    /// <item><description>TokenEndpoint is null</description></item>
    /// </list>
    /// </exception>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ClientId))
        {
            throw new InvalidOperationException("ClientId is required for OAuth2 authentication");
        }

        if (string.IsNullOrWhiteSpace(ClientSecret))
        {
            throw new InvalidOperationException("ClientSecret is required for OAuth2 authentication");
        }

        if (TokenEndpoint == null)
        {
            throw new InvalidOperationException("TokenEndpoint is required for OAuth2 authentication");
        }
    }
}

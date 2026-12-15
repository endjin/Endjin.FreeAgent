// <copyright file="InteractiveLoginHelper.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Specialized;

using Duende.IdentityModel;
using Duende.IdentityModel.Client;

using Microsoft.Extensions.Logging;

using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web;

namespace Endjin.FreeAgent.Client.OAuth2;

/// <summary>
/// Helper class for performing interactive OAuth2 login to retrieve access and refresh tokens.
/// </summary>
public partial class InteractiveLoginHelper
{
    private const string RedactedState = "REDACTED";
    private const string CallbackPath = "/callback";

    // How long the listener stays open after the last callback response. Closing an HttpListener closes its
    // http.sys request queue, which resets any connection whose response has not yet been sent, so the browser
    // would show a connection error instead of the result page.
    private static readonly TimeSpan ResponseSendGracePeriod = TimeSpan.FromMilliseconds(500);

    private readonly OAuth2Options options;
    private readonly HttpClient httpClient;
    private readonly ILogger<InteractiveLoginHelper> logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractiveLoginHelper"/> class.
    /// </summary>
    /// <param name="options">OAuth2 configuration options.</param>
    /// <param name="httpClient">HTTP client for token exchange.</param>
    /// <param name="logger">Logger instance.</param>
    public InteractiveLoginHelper(
        OAuth2Options options,
        HttpClient httpClient,
        ILogger<InteractiveLoginHelper> logger)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));

        // Validate required options
        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            throw new ArgumentException("ClientId is required", nameof(options));
        }

        if (string.IsNullOrWhiteSpace(options.ClientSecret))
        {
            throw new ArgumentException("ClientSecret is required", nameof(options));
        }
    }

    /// <summary>
    /// Gets or sets a callback that receives messages for the user during <see cref="LoginAsync"/>.
    /// </summary>
    /// <value>
    /// A callback that receives each message, or <see langword="null"/> (the default) to only log the messages.
    /// </value>
    /// <remarks>
    /// <para>
    /// The messages tell the user what is happening during the login, and include the authorization URL
    /// to open if the browser does not open by itself. A console application can set this to a method
    /// that writes each message to standard output.
    /// </para>
    /// <para>
    /// This helper never writes to the console itself, so it is safe to use in hosts that use standard
    /// output for other purposes, such as MCP servers that communicate over stdio.
    /// </para>
    /// </remarks>
    public Action<string>? UserMessage { get; set; }

    /// <summary>
    /// Gets or sets the action that opens the authorization URL in a browser. Tests replace it so that no
    /// browser is opened.
    /// </summary>
    internal Action<string> BrowserLauncher { get; set; } = OpenBrowser;

    /// <summary>
    /// Performs an interactive login flow to retrieve access and refresh tokens.
    /// This method will:
    /// 1. Start a local HTTP listener on the specified port
    /// 2. Open the browser to the FreeAgent authorization page
    /// 3. Wait for the callback with the authorization code, and check that it returns the same
    ///    <c>state</c> value that was sent in the authorization URL. Requests for other paths, such as
    ///    <c>/favicon.ico</c>, get a 404 response, other methods on the callback path get a 405 response, and
    ///    the wait continues
    /// 4. Exchange the code for access and refresh tokens
    /// </summary>
    /// <remarks>
    /// This method does not write to the console. Set <see cref="UserMessage"/> to show progress
    /// messages and the authorization URL to the user.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the listener cannot start, when the callback has a missing or wrong <c>state</c> value
    /// or reports an error, or when the token exchange fails.
    /// </exception>
    /// <param name="redirectPort">The local port to listen on for the OAuth callback. Default is 5000.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A <see cref="InteractiveLoginResult"/> containing the access token, refresh token, and expiration information.</returns>
    public async Task<InteractiveLoginResult> LoginAsync(
        int redirectPort = 5000,
        CancellationToken cancellationToken = default)
    {
        string redirectUri = $"http://localhost:{redirectPort}{CallbackPath}";
        
        // Generate PKCE parameters if enabled
        string? codeVerifier = null;
        string? codeChallenge = null;

        if (this.options.UsePkce)
        {
            codeVerifier = CryptoRandom.CreateUniqueId(32);
            codeChallenge = GenerateCodeChallenge(codeVerifier);
            this.logger.LogDebug("Generated PKCE code verifier and challenge");
        }

        // Generate the state value that ties the callback to this login attempt (CSRF protection)
        string state = CryptoRandom.CreateUniqueId(32);

        // Build the authorization URL
        string authorizationUrl = this.BuildAuthorizationUrl(redirectUri, codeChallenge, state);

        // Logs get the URL without the state value; only the user is shown the full URL
        string loggableAuthorizationUrl = this.BuildAuthorizationUrl(redirectUri, codeChallenge, RedactedState);

        this.LogStartingLogin(redirectPort);
        this.LogAuthorizationUrl(loggableAuthorizationUrl);

        // Do not start a listener or open a browser for a login that has already been cancelled
        cancellationToken.ThrowIfCancellationRequested();

        // Start local HTTP listener to receive the callback
        using HttpListener listener = new() { Prefixes = { $"http://localhost:{redirectPort}/" } };

        // Declared after the listener, so it is disposed first: it keeps the listener open until the browser has
        // had time to receive the last response.
        ListenerCloseDelay closeDelay = new();
        await using ConfiguredAsyncDisposable configuredCloseDelay = closeDelay.ConfigureAwait(false);
        
        try
        {
            listener.Start();
            this.LogHttpListenerStarted(redirectPort);
        }
        catch (HttpListenerException ex)
        {
            this.LogHttpListenerFailed(ex, redirectPort);
            throw new InvalidOperationException(
                $"Failed to start HTTP listener on port {redirectPort}. " +
                $"Make sure the port is not already in use and you have permission to listen on it.", ex);
        }

        // Open the browser to the authorization URL
        bool browserOpened;
        try
        {
            this.BrowserLauncher(authorizationUrl);
            this.logger.LogInformation("Browser opened to authorization URL");
            browserOpened = true;
        }
        catch (Exception ex)
        {
            this.LogBrowserOpenFailed(ex, loggableAuthorizationUrl);
            browserOpened = false;
        }

        this.UserMessage?.Invoke(browserOpened
            ? $"If your browser does not open, navigate to: {authorizationUrl}"
            : $"Please open your browser and navigate to: {authorizationUrl}");

        // Wait for the callback
        this.logger.LogInformation("Waiting for authorization callback...");
        this.UserMessage?.Invoke("Waiting for authorization callback from FreeAgent...");

        HttpListenerContext context = await this.WaitForCallbackAsync(listener, cancellationToken).ConfigureAwait(false);

        // Extract the authorization code from the callback
        string? code = null;
        string? error = null;
        string? returnedState = null;

        try
        {
            string? query = context.Request.Url?.Query;
            if (!string.IsNullOrEmpty(query))
            {
                NameValueCollection queryParams = HttpUtility.ParseQueryString(query);
                code = queryParams["code"];
                error = queryParams["error"];
                returnedState = queryParams["state"];
            }
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Failed to parse callback URL");
        }

        // Check the state before anything else, so that a callback this login did not start is never exchanged
        if (!IsExpectedState(state, returnedState))
        {
            await SendCallbackResponseAsync(context.Response, null, "invalid_state").ConfigureAwait(false);
            closeDelay.ResponseSent();

            this.logger.LogError("The authorization callback did not include the expected state value");
            throw new InvalidOperationException(
                "Authorization failed: the callback did not include the expected state value. " +
                "The callback may not have come from the login that this application started.");
        }

        // Send response to browser
        await SendCallbackResponseAsync(context.Response, code, error).ConfigureAwait(false);
        closeDelay.ResponseSent();

        // Check for errors
        if (!string.IsNullOrEmpty(error))
        {
            this.LogAuthorizationFailed(error);
            throw new InvalidOperationException($"Authorization failed: {error}");
        }

        if (string.IsNullOrEmpty(code))
        {
            this.logger.LogError("No authorization code received in callback");
            throw new InvalidOperationException("No authorization code received from FreeAgent");
        }

        this.logger.LogInformation("Received authorization code, exchanging for tokens");
        this.UserMessage?.Invoke("Authorization successful! Exchanging code for tokens...");

        // Exchange the authorization code for tokens
        TokenResponse tokenResponse = await this.ExchangeCodeForTokensAsync(code, redirectUri, codeVerifier, cancellationToken).ConfigureAwait(false);

        if (tokenResponse.IsError)
        {
            this.LogTokenExchangeFailed(tokenResponse.Error, tokenResponse.ErrorDescription);
            throw new InvalidOperationException(
                $"Failed to exchange authorization code for tokens: {tokenResponse.Error} - {tokenResponse.ErrorDescription}");
        }

        this.logger.LogInformation("Token exchange successful");
        this.UserMessage?.Invoke("Login successful! Tokens retrieved.");

        // Calculate expiration time
        DateTime expiresAt = DateTime.UtcNow.AddSeconds(tokenResponse.ExpiresIn > 0 ? tokenResponse.ExpiresIn : 3600);

        return new InteractiveLoginResult
        {
            AccessToken = tokenResponse.AccessToken ?? throw new InvalidOperationException("No access token in response"),
            RefreshToken = tokenResponse.RefreshToken ?? throw new InvalidOperationException("No refresh token in response"),
            ExpiresAt = expiresAt,
            ExpiresInSeconds = tokenResponse.ExpiresIn,
            TokenType = tokenResponse.TokenType ?? "Bearer"
        };
    }

    // Returns the first GET request for the callback path. A browser may request other paths first, such as
    // /favicon.ico; each of those gets a 404, and any other method on the callback path gets a 405. Neither
    // ends the login.
    private async Task<HttpListenerContext> WaitForCallbackAsync(HttpListener listener, CancellationToken cancellationToken)
    {
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                this.logger.LogWarning("Authorization callback wait was cancelled");
                throw;
            }

            string? path = context.Request.Url?.AbsolutePath;
            bool isCallbackPath = string.Equals(path, CallbackPath, StringComparison.Ordinal);
            bool isGet = string.Equals(context.Request.HttpMethod, "GET", StringComparison.Ordinal);
            if (isCallbackPath && isGet)
            {
                return context;
            }

            // Log only the method and path: the query string of a request is not ours to record.
            this.LogIgnoredRequest(context.Request.HttpMethod, path);

            try
            {
                if (isCallbackPath)
                {
                    // The redirect from the authorization server is always a GET. Answer anything else, such as
                    // a HEAD from a link preview, without a body, and keep waiting for the GET.
                    context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
                    context.Response.AddHeader("Allow", "GET");
                }
                else
                {
                    context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                }

                context.Response.Close();
            }
            catch (HttpListenerException ex)
            {
                // The browser may have dropped the request; that must not end the login.
                this.logger.LogDebug(ex, "Could not send the response for an ignored request");
            }
        }
    }

    private string BuildAuthorizationUrl(string redirectUri, string? codeChallenge, string state)
    {
        Dictionary<string, string> queryParams = new()
        {
            { "response_type", "code" },
            { "client_id", this.options.ClientId },
            { "redirect_uri", redirectUri },
            { "state", state }
        };

        if (!string.IsNullOrEmpty(this.options.Scope))
        {
            queryParams["scope"] = this.options.Scope;
        }

        if (!string.IsNullOrEmpty(codeChallenge))
        {
            queryParams["code_challenge"] = codeChallenge;
            queryParams["code_challenge_method"] = "S256";
        }

        string queryString = string.Join('&', queryParams.Select(kvp => 
            $"{Uri.EscapeDataString(kvp.Key)}={Uri.EscapeDataString(kvp.Value)}"));

        return $"{this.options.AuthorizationEndpoint}?{queryString}";
    }

    private async Task<TokenResponse> ExchangeCodeForTokensAsync(
        string code,
        string redirectUri,
        string? codeVerifier,
        CancellationToken cancellationToken)
    {
        TokenClient tokenClient = new(this.httpClient, new TokenClientOptions
        {
            Address = this.options.TokenEndpoint.ToString(),
            ClientId = this.options.ClientId,
            ClientSecret = this.options.ClientSecret,
        });

        return await tokenClient.RequestAuthorizationCodeTokenAsync(
            code,
            redirectUri,
            codeVerifier: codeVerifier,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static bool IsExpectedState(string expectedState, string? returnedState)
    {
        if (returnedState is null)
        {
            return false;
        }

        // Compare in constant time, so that the comparison does not reveal how much of the value matched
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expectedState),
            Encoding.UTF8.GetBytes(returnedState));
    }

    private static string GenerateCodeChallenge(string codeVerifier)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(codeVerifier));
        return Convert.ToBase64String(hash)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    private static void OpenBrowser(string url)
    {
        try
        {
            // Try to open the browser using the default application
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // If the above fails, try platform-specific approaches
            if (OperatingSystem.IsWindows())
            {
                url = url.Replace("&", "^&");
                Process.Start(new ProcessStartInfo("cmd", $"/c start {url}") { CreateNoWindow = true });
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start("xdg-open", url);
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", url);
            }
            else
            {
                throw;
            }
        }
    }

    private static async Task SendCallbackResponseAsync(HttpListenerResponse response, string? code, string? error)
    {
        response.ContentType = "text/html";
        response.StatusCode = 200;

        string htmlResponse = !string.IsNullOrEmpty(error)
            ? $@"
<!DOCTYPE html>
<html>
<head>
    <title>FreeAgent Authorization Failed</title>
    <style>
        body {{ font-family: Arial, sans-serif; margin: 40px; background-color: #f5f5f5; }}
        .container {{ max-width: 600px; margin: 0 auto; background-color: white; padding: 30px; border-radius: 8px; box-shadow: 0 2px 4px rgba(0,0,0,0.1); }}
        .error {{ color: #d32f2f; }}
        h1 {{ color: #333; }}
    </style>
</head>
<body>
    <div class='container'>
        <h1 class='error'>❌ Authorization Failed</h1>
        <p>An error occurred during authorization: <strong>{HttpUtility.HtmlEncode(error)}</strong></p>
        <p>Please check the console for more details and try again.</p>
        <p>You can close this window.</p>
    </div>
</body>
</html>"
            : !string.IsNullOrEmpty(code)
                ? @"
<!DOCTYPE html>
<html>
<head>
    <title>FreeAgent Authorization Successful</title>
    <style>
        body { font-family: Arial, sans-serif; margin: 40px; background-color: #f5f5f5; }
        .container { max-width: 600px; margin: 0 auto; background-color: white; padding: 30px; border-radius: 8px; box-shadow: 0 2px 4px rgba(0,0,0,0.1); }
        .success { color: #2e7d32; }
        h1 { color: #333; }
    </style>
</head>
<body>
    <div class='container'>
        <h1 class='success'>✅ Authorization Successful!</h1>
        <p>You have successfully authorized the FreeAgent application.</p>
        <p>Your access and refresh tokens are being retrieved...</p>
        <p>You can close this window and return to the application.</p>
    </div>
</body>
</html>"
                : @"
<!DOCTYPE html>
<html>
<head>
    <title>FreeAgent Authorization</title>
    <style>
        body { font-family: Arial, sans-serif; margin: 40px; background-color: #f5f5f5; }
        .container { max-width: 600px; margin: 0 auto; background-color: white; padding: 30px; border-radius: 8px; box-shadow: 0 2px 4px rgba(0,0,0,0.1); }
        .warning { color: #f57c00; }
        h1 { color: #333; }
    </style>
</head>
<body>
    <div class='container'>
        <h1 class='warning'>⚠️ Unexpected Response</h1>
        <p>No authorization code was received in the callback.</p>
        <p>Please check the console for more details and try again.</p>
        <p>You can close this window.</p>
    </div>
</body>
</html>";

        byte[] buffer = Encoding.UTF8.GetBytes(htmlResponse);
        response.ContentLength64 = buffer.Length;
        await response.OutputStream.WriteAsync(buffer).ConfigureAwait(false);

        // Close the response, not only its stream, so that it is complete before the listener is disposed.
        // Disposing the listener aborts any response that has not been closed, and the browser sees a reset.
        response.Close();
    }

    /// <summary>
    /// Delays the disposal of the listener until <see cref="ResponseSendGracePeriod"/> has passed since the last
    /// callback response. When the token exchange takes longer than that, as it usually does, there is no delay.
    /// </summary>
    private sealed class ListenerCloseDelay : IAsyncDisposable
    {
        private long? responseSentTimestamp;

        public void ResponseSent() => this.responseSentTimestamp = Stopwatch.GetTimestamp();

        public async ValueTask DisposeAsync()
        {
            if (this.responseSentTimestamp is long sent)
            {
                TimeSpan remaining = ResponseSendGracePeriod - Stopwatch.GetElapsedTime(sent);
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining).ConfigureAwait(false);
                }
            }
        }
    }

    [LoggerMessage(1, LogLevel.Information, "Starting interactive login flow on port {Port}")]
    private partial void LogStartingLogin(int port);

    [LoggerMessage(2, LogLevel.Information, "Authorization URL, with the state value removed: {Url}")]
    private partial void LogAuthorizationUrl(string url);

    [LoggerMessage(3, LogLevel.Debug, "HTTP listener started on port {Port}")]
    private partial void LogHttpListenerStarted(int port);

    [LoggerMessage(4, LogLevel.Error, "Failed to start HTTP listener on port {Port}")]
    private partial void LogHttpListenerFailed(Exception ex, int port);

    [LoggerMessage(5, LogLevel.Warning, "Failed to open browser automatically. Authorization URL, with the state value removed: {Url}")]
    private partial void LogBrowserOpenFailed(Exception ex, string url);

    [LoggerMessage(6, LogLevel.Error, "Authorization failed with error: {Error}")]
    private partial void LogAuthorizationFailed(string error);

    [LoggerMessage(7, LogLevel.Error, "Token exchange failed: {Error} - {ErrorDescription}")]
    private partial void LogTokenExchangeFailed(string? error, string? errorDescription);

    [LoggerMessage(8, LogLevel.Debug, "Ignored a {Method} request for {Path} while waiting for the authorization callback")]
    private partial void LogIgnoredRequest(string method, string? path);
}

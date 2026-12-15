// <copyright file="LoopbackLogin.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Specialized;
using System.Net;
using System.Net.Sockets;
using System.Web;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests.TestHelpers;

/// <summary>
/// The state value that <see cref="LoopbackBrowser"/> sends back in the callback.
/// </summary>
public enum CallbackState
{
    Matching,
    Wrong,
    Missing,
    Empty,
}

/// <summary>
/// Helpers for tests that run an interactive login against its loopback listener.
/// </summary>
internal static class LoopbackLogin
{
    private const int MaxAttempts = 5;

    /// <summary>
    /// Runs a login on a free loopback port. If the listener cannot start, because another process took the
    /// port between finding it and listening on it, tries again with another port. The listener starts before
    /// the browser launcher is called, so a retry does not repeat any browser request.
    /// </summary>
    public static async Task<T> RunOnFreePortAsync<T>(Func<int, Task<T>> login)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await login(GetFreeLoopbackPort());
            }
            catch (InvalidOperationException ex) when (ex.InnerException is HttpListenerException && attempt < MaxAttempts)
            {
                // The port was taken; try another.
            }
        }
    }

    public static NameValueCollection ParseQuery(string url) => HttpUtility.ParseQueryString(new Uri(url).Query);

    private static int GetFreeLoopbackPort()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }
}

/// <summary>
/// Stands in for the browser: instead of opening the authorization URL, it requests the callback URL on the
/// loopback listener, as FreeAgent would redirect the browser to after the user approved the app.
/// </summary>
internal sealed class LoopbackBrowser(CallbackState callbackState) : IDisposable
{
    private readonly HttpClient httpClient = new(new SocketsHttpHandler { UseProxy = false });
    private Task<HttpResponseMessage>? callback;

    public List<string> AuthorizationUrls { get; } = [];

    public bool FailAfterLaunch { get; init; }

    public void Launch(string authorizationUrl)
    {
        this.AuthorizationUrls.Add(authorizationUrl);

        NameValueCollection query = LoopbackLogin.ParseQuery(authorizationUrl);
        string redirectUri = query["redirect_uri"].ShouldNotBeNull();
        string state = query["state"] ?? string.Empty;

        string callbackUrl = callbackState switch
        {
            CallbackState.Matching => $"{redirectUri}?code=test-code&state={Uri.EscapeDataString(state)}",
            CallbackState.Wrong => $"{redirectUri}?code=test-code&state={Uri.EscapeDataString(state + "x")}",
            CallbackState.Missing => $"{redirectUri}?code=test-code",
            CallbackState.Empty => $"{redirectUri}?code=test-code&state=",
            _ => throw new ArgumentOutOfRangeException(nameof(callbackState)),
        };

        this.callback = Task.Run(() => this.httpClient.GetAsync(callbackUrl));

        if (this.FailAfterLaunch)
        {
            throw new InvalidOperationException("Simulated failure to open a browser");
        }
    }

    public async Task<HttpResponseMessage> WaitForCallbackAsync()
    {
        Task<HttpResponseMessage> request = this.callback ?? throw new InvalidOperationException("The browser launcher was not called");
        return await request.WaitAsync(TimeSpan.FromSeconds(30));
    }

    public void Dispose() => this.httpClient.Dispose();
}

/// <summary>
/// A logger that records each formatted message, for tests that check what is logged.
/// </summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly List<string> messages = [];

    public IReadOnlyList<string> Messages
    {
        get
        {
            lock (this.messages)
            {
                return [.. this.messages];
            }
        }
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (this.messages)
        {
            this.messages.Add(formatter(state, exception));
        }
    }
}
